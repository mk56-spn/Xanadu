using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Color = Xanadu.Core.Maths.Color;
using Rect2 = Xanadu.Core.Maths.Rect2;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>One tab as the strip shows it.</summary>
internal readonly record struct TabLook(string Label, bool Dirty, bool ReadOnly, bool Closes);

/// <summary>A question over the code that has to be answered before going on.</summary>
internal sealed record EditorQuestion(string Title, string Message, string Yes, Action OnYes);

/// <summary>
/// The strip of open texts over the code (the shader first, then library
/// modules gone to), each with its close cross, and the box that asks before
/// something lasting happens (editing the library, dropping unsaved changes).
/// The open tab is the chosen one; one that can't be edited says so at the
/// strip's end. Both are ECS UI made of the shared buttons and panel. The strip
/// is a row at the top of the code's column, laid out with it, so it never
/// trails the code; it is rebuilt only when its tabs change. The question sits
/// on the values column's layer, over the code.
/// </summary>
internal sealed class EditorTabs : IDisposable
{
    public const float Height = 28;
    private const float Cross = 20;

    private readonly UiNode _layer;
    private readonly bool _alone;
    private readonly UiNode _strip;
    private readonly UiNode _scrim;
    private readonly UiNode _dialog;
    private readonly Entity _title, _message, _yes, _no;
    private readonly List<(Entity Tab, Entity Cross)> _tabs = [];
    private string _shown = "";
    private Rect2 _code;
    private EditorQuestion? _question;

    /// <param name="column">The code's column: the strip is its first row.</param>
    /// <param name="alone">Whether the strip shows while it holds only the shader's own tab.</param>
    public EditorTabs(EntityStore entities, UiNode column, bool alone)
    {
        _alone = alone;
        _layer = UiNode.Layer(entities, default, UiLayers.ShaderEditorValues, null, UiStage.Full).Theme(UiThemes.Tools);
        _strip = column.Row().Height(Height).Gap(1).Cross(StackCrossAlignment.Stretch).Fill(column.Roles.Inset);

        _scrim = _layer.Rect(new Color(0, 0, 0, 0.35f)).Hidden();
        _dialog = _layer.Panel().Gap(UiMetrics.Space.Md).Cross(StackCrossAlignment.Start).Hidden();
        _title = _dialog.Text("", UiType.Label).Entity;
        _message = _dialog.Text("", UiType.Small).DimText().Entity;
        UiNode answers = _dialog.Row().Gap(UiMetrics.Space.Sm);
        _yes = answers.Button("YES", UiType.Small).Primary().Entity;
        _no = answers.Button("CANCEL", UiType.Small).Secondary().Entity;
    }

    /// <summary>The code's box: the question dims it and sits in its middle.</summary>
    public Rect2 Code
    {
        set
        {
            _code = value;
            _scrim.Box(value);
            _dialog.At(value.GetCenter());
        }
    }

    public EditorQuestion? Question
    {
        get => _question;
        set
        {
            _question = value;
            UiLayout.SetHidden(_scrim.Entity, value is null);
            UiLayout.SetHidden(_dialog.Entity, value is null);
            if (value is null)
                return;
            UiText.Set(_title, value.Title);
            UiText.Set(_message, value.Message);
            UiText.Set(_yes, value.Yes);
            _dialog.At(_code.GetCenter());
        }
    }

    public void Draw(IReadOnlyList<TabLook> tabs, int open, Vector2 pointer)
    {
        string shown = open + "|" + string.Join("|", tabs.Select(tab => $"{tab.Label}:{tab.Dirty}:{tab.ReadOnly}:{tab.Closes}"));
        if (shown == _shown)
            return;
        _shown = shown;
        UiLayout.SetHidden(_strip.Entity, !_alone && tabs.Count == 1);

        UiLayout.DeleteChildren(_strip.Entity);
        _tabs.Clear();
        for (int i = 0; i < tabs.Count; i++)
        {
            TabLook tab = tabs[i];
            UiNode button = _strip.Button(tab.Dirty ? tab.Label + " •" : tab.Label, UiType.Small).Mono().Height(Height).Chosen(i == open);
            if (i != open)
                button.Quiet();
            Entity cross = tab.Closes
                ? _strip.Button("×", UiType.Small).Quiet().Size(Cross, Height).Tooltip("Close this tab").Entity
                : default;
            _tabs.Add((button.Entity, cross));
        }

        if (open >= 0 && open < tabs.Count && tabs[open].ReadOnly)
            _strip.Text("read-only library · type to unlock", UiType.Small, align: TextAlign.Right).DimText().Grow().Fit();
    }

    /// <summary>The tab under a point, and whether it is on its cross; null off the tabs.</summary>
    public (int Tab, bool Close)? TabAt(Vector2 point)
    {
        for (int i = 0; i < _tabs.Count; i++)
        {
            if (PointerIn.IsOver(_tabs[i].Cross, point))
                return (i, true);
            if (PointerIn.IsOver(_tabs[i].Tab, point))
                return (i, false);
        }

        return null;
    }

    /// <summary>A press while asking: true on yes, false on cancel, null elsewhere.</summary>
    private bool? AnswerAt(Vector2 point) =>
        PointerIn.IsOver(_yes, point) ? true : PointerIn.IsOver(_no, point) ? false : null;

    /// <summary>
    /// Answers the open question from a press or Enter / Esc: yes runs it, no gives the code its
    /// focus back (<paramref name="focus"/>). True while one is open (the pointer is its).
    /// </summary>
    public bool Answer(in ToolFrame frame, bool pressed, Action focus)
    {
        if (Question is not { } question)
            return false;
        bool? answer = pressed ? AnswerAt(frame.Mouse) : null;
        if (frame.Inputs is { } inputs)
        {
            if (inputs.Keyboard.IsPressed(MoonWorks.Input.KeyCode.Return) || inputs.Keyboard.IsPressed(MoonWorks.Input.KeyCode.KeypadEnter))
                answer = true;
            else if (inputs.Keyboard.IsPressed(MoonWorks.Input.KeyCode.Escape))
                answer = false;
        }

        if (answer is { } yes)
        {
            Question = null;
            if (yes)
                question.OnYes();
            else
                focus();
        }

        return true;
    }

    public void Dispose()
    {
        UiLayout.DeleteSubtree(_strip.Entity);
        UiLayout.DeleteSubtree(_layer.Entity);
    }
}
