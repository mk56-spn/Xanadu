using System.Collections.Generic;
using System.Globalization;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using static Xanadu.Ui.Ecs.Ui.Tree.UiSpecs;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>What the editor's surroundings show this frame.</summary>
internal readonly record struct EditorState(
    int Line, int Column, string Status, Color StatusColour, bool PreviewStale, string PreviewNote,
    IReadOnlyList<SlangProblem> Problems, IReadOnlyList<IReadOnlyList<SlangFix>> Fixes);

/// <summary>
/// Everything round the code, as UI nodes in the editor's slots: the status bar under it (compile
/// result, caret place), a badge on the preview while it shows an older version (on a layer of its
/// own over the preview), the line in the divider, the problem list under the preview (a click
/// jumps to the line, a button under one puts its fix in) and a short key guide at the bottom of that column. Built once; each frame
/// only what changed is set, so a still frame costs nothing.
/// </summary>
internal sealed class EditorChrome
{
    private const float Pad = UiMetrics.Space.Md;
    /// <summary>Round the status bar's text and the key guide: smaller, as the bar is one line tall.</summary>
    private const float Inset = UiMetrics.Space.Sm;
    private const float Row = UiMetrics.Control.Xs;
    private const float LineWidth = 48;

    /// <summary>Rows of problems shown at most, a long one wrapping over several; the rest of the column is for tuning values.</summary>
    private const int ProblemRows = 6;

    private static readonly float ProblemCharWidth = UiTextMetrics.MonoCharWidth(UiType.Caption);

    private static readonly Color Bar = UiRole.Inset;
    /// <summary>The column under the preview: filled by its node, the problems and guide on it.</summary>
    public static readonly Color ColumnColour = UiRole.Surface;
    private static readonly Color Badge = new(0.04f, 0.06f, 0.13f, 0.85f);

    /// <summary>How tall the problems' box is: its heading and the rows it shows.</summary>
    public const float ProblemsHeight = Pad + Row + UiMetrics.Space.Xs + ProblemRows * Row + Pad;

    /// <summary>Rows the values always get before the key guide gives way: the header and a few values.</summary>
    public const int MinTuningRows = 5;

    /// <summary>The height of a row of the guide or the problems.</summary>
    public const float RowHeight = Row;

    private readonly UiNode? _status, _place;
    private readonly UiNode _badgeLayer, _badgeFrame, _badge, _badgeNote, _dividerLine, _problemList, _none, _guide;
    private readonly List<(UiNode Row, SlangProblem Problem)> _problemRows = [];

    private enum ProblemCommand { Fix, Jump }

    /// <summary>Each fix button's problem and the fix's title, by the button's argument.</summary>
    private readonly List<(SlangProblem Problem, string Title)> _fixButtons = [];

    private readonly IDisposable _fixPresses;
    private IReadOnlyList<SlangProblem>? _listed;
    private float _listedWidth;
    private (int Line, int Column) _caret = (-1, -1);
    private Rect2 _framed;
    private bool _lit = true;
    private string[] _help = [];

    public EditorChrome(EntityStore entities, UiNode? bar, UiNode divider, UiNode problems, UiNode guide)
    {
        if (bar is { } barNode)
        {
            UiNode barRow = barNode.Fill(Bar).Cross(StackCrossAlignment.Stretch).Row().Grow().Pad(Inset).Gap(Pad).Cross(StackCrossAlignment.Center);
            _status = barRow.Text("", UiType.Caption).Fit().Grow();
            // Sized once for the longest place it shows: its text changes, its box doesn't.
            _place = barRow.Text("", UiType.Caption, UiRole.TextDim, TextAlign.Right)
                .Width(UiTextMetrics.Width("line 99999, col 9999", UiType.Caption));
        }

        _badgeLayer = UiNode.Layer(entities, default, UiLayers.ShaderPreviewNote, null, UiStage.Full).Theme(UiThemes.Tools);
        _badgeFrame = _badgeLayer.Column().IgnoreLayout();
        _badge = _badgeFrame.Row().Fill(Badge).Height(UiMetrics.Control.Sm).Main(StackMainAlignment.Center)
            .Cross(StackCrossAlignment.Center).Anchor(UiEdge.Top, Pad).Hidden();
        _badgeNote = _badge.Text("", UiType.Small, UiRole.Warn, TextAlign.Center).Fit().Grow();

        _dividerLine = divider.Cross(StackCrossAlignment.Center).Rect(UiRole.Primary, size: new Vector2(UiMetrics.Border.Medium, 0)).Grow();
        DividerLit = false;

        problems.Pad(UiMetrics.Space.Sm).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        UiNode probHead = problems.Row().Height(Row).Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center);
        probHead.Text("Problems", UiType.Small, UiRole.TextDim);
        _none = probHead.Text("none", UiType.Small, UiRole.TextMuted);
        _problemList = problems.Column().Cross(StackCrossAlignment.Stretch).Hidden();
        _guide = guide.Pad(Inset).Cross(StackCrossAlignment.Stretch);
        _fixPresses = UiCommandEvents.OnPressed<ProblemCommand>(entities, (command, press, _) =>
        {
            if (press.Owner != _problemList.Entity)
                return;
            if (command == ProblemCommand.Jump && press.Arg < _problemRows.Count)
                _jumped = _problemRows[press.Arg].Problem;
            else if (command == ProblemCommand.Fix && press.Arg < _fixButtons.Count)
                FixPicked?.Invoke(_fixButtons[press.Arg].Problem, _fixButtons[press.Arg].Title);
        });
    }

    /// <summary>A problem's fix button was pressed: the problem and the fix's title.</summary>
    public Action<SlangProblem, string>? FixPicked { get; set; }

    /// <summary>The lines under the values: the editor's own keys; the stage puts its preview's lines before them.</summary>
    public string[] Help
    {
        get => _help;
        set
        {
            _help = value;
            UiLayout.DeleteChildren(_guide.Entity);
            foreach (string line in value)
                _guide.Text(line, UiType.Caption, UiRole.TextMuted).Fit().Height(Row);
        }
    }

    /// <summary>How tall the key guide's box is with <paramref name="lines"/> of it shown.</summary>
    public static float HelpHeight(int lines) => lines * Row + Inset * 2;

    /// <summary>The key guide's lines that fit in a box that tall.</summary>
    public int HelpFitting(float height) => Math.Clamp((int)((height - Inset * 2) / Row), 0, Help.Length);

    /// <summary>The guide shows its first <paramref name="lines"/> lines, the rest hidden.</summary>
    public void ShowHelp(int lines)
    {
        int i = 0;
        foreach (Entity line in _guide.Entity.ChildEntities)
            UiLayout.SetHidden(line, i++ >= lines);
    }

    /// <summary>Lit while the divider is dragged or hovered: wider and brighter.</summary>
    public bool DividerLit
    {
        set
        {
            if (value == _lit)
                return;
            _lit = value;
            _dividerLine.Width(value ? UiMetrics.Border.Medium * 2 : UiMetrics.Border.Medium).Fill(value ? UiPaint.Mix(UiRole.Primary, UiRole.TextBright, 0.16f) : UiRole.Primary);
        }
    }

    /// <summary>The badge follows the preview's laid-out box.</summary>
    public void Place(Rect2 preview)
    {
        if (preview == _framed || preview.Size.X <= 0)
            return;
        _framed = preview;
        _badgeFrame.Box(preview);
        _badge.Width(preview.Size.X - Pad * 2);
    }

    /// <summary>Sets what changed since the last frame.</summary>
    public void Show(in EditorState state)
    {
        if (_status is { } statusNode)
        {
            statusNode.SetText(state.Status);
            UiText.SetColor(statusNode.Entity, state.StatusColour);
        }
        if (_place is { } placeNode && _caret != (state.Line, state.Column))
        {
            _caret = (state.Line, state.Column);
            placeNode.SetText(string.Create(CultureInfo.InvariantCulture, $"line {state.Line + 1}, col {state.Column + 1}"));
        }

        UiLayout.SetHidden(_badge.Entity, !state.PreviewStale);
        _badgeNote.SetText(state.PreviewNote);

        float width = UiLayout.Box(_problemList.Entity).Size.X;
        if (!ReferenceEquals(state.Problems, _listed) || width != _listedWidth)
            List(state.Problems, state.Fixes, width);
    }

    /// <summary>The problems again, a row each, wrapped to the list's width; as many rows as fit.</summary>
    private void List(IReadOnlyList<SlangProblem> problems, IReadOnlyList<IReadOnlyList<SlangFix>> fixes, float width)
    {
        (_listed, _listedWidth) = (problems, width);
        UiLayout.DeleteChildren(_problemList.Entity);
        _problemRows.Clear();
        _fixButtons.Clear();
        UiLayout.SetHidden(_none.Entity, problems.Count > 0);
        UiLayout.SetHidden(_problemList.Entity, problems.Count == 0);
        int fits = Math.Max(8, (int)((width - LineWidth - Pad) / ProblemCharWidth));
        int left = ProblemRows;
        for (int i = 0; i < problems.Count; i++)
        {
            SlangProblem problem = problems[i];
            if (left == 0)
                break;
            List<string> rows = UiTextFit.WrapColumns(problem.Message, fits);
            int shown = Math.Min(rows.Count, left);
            if (shown < rows.Count)
                rows[shown - 1] = Clip(rows[shown - 1], fits);
            left -= shown;

            UiNode row = _problemList.Row().Cross(StackCrossAlignment.Start);
            if (problem.Line > 0)
                row.Input().With(UiCommand.Of(ProblemCommand.Jump, _problemRows.Count, owner: _problemList.Entity));
            row.Text(problem.Line > 0 ? $"{problem.Line,4}" : "", UiType.Caption, UiRole.TextMuted).Mono().Size(LineWidth, Row);
            UiNode lines = row.Column().Grow().Cross(StackCrossAlignment.Stretch);
            Color ink = problem.Severity == SlangSeverity.Warning ? UiRole.Warn : UiRole.Bad;
            for (int r = 0; r < shown; r++)
                lines.Text(rows[r], UiType.Caption, ink).Mono().Fit().Height(Row);
            _problemRows.Add((row, problem));
            if (left > 0 && i < fixes.Count && fixes[i].Count > 0)
            {
                left--;
                AddFixes(problem, fixes[i]);
            }
        }
    }

    /// <summary>A row of the problem's fixes, under its message.</summary>
    private void AddFixes(SlangProblem problem, IReadOnlyList<SlangFix> fixes)
    {
        UiNode line = _problemList.Row().Height(Row);
        // Under the message, past the line numbers.
        line.Column().Width(LineWidth);
        var row = new Row(gap: UiMetrics.Space.Xs);
        var buttons = new List<Button>();
        foreach (SlangFix fix in fixes)
        {
            var button = new Button($"FIX · {fix.Title}", UiType.Caption, cmd: UiCommand.Of(ProblemCommand.Fix, _fixButtons.Count, owner: _problemList.Entity));
            buttons.Add(button);
            row.Add(button);
            _fixButtons.Add((problem, fix.Title));
        }

        line.Add(row);
        foreach (Button button in buttons)
            button.Node.Height(Row);
    }

    /// <summary>The problem whose row was pressed since the last call (one with a place in the code); null for none.</summary>
    public SlangProblem? TakeJump()
    {
        SlangProblem? jumped = _jumped;
        _jumped = null;
        return jumped;
    }

    private SlangProblem? _jumped;

    public void Delete()
    {
        _fixPresses.Dispose();
        UiLayout.DeleteSubtree(_badgeLayer.Entity);
    }

    /// <summary>The last row that fits, marked as going on.</summary>
    private static string Clip(string text, int length) => text.Length >= length ? text[..(length - 1)] + "…" : text + "…";
}
