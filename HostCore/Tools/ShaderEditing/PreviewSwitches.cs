using System.Collections.Generic;
using System.Linq;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Ecs.Ui.Tree;
using static Xanadu.Ui.Ecs.Ui.Tree.UiSpecs;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The selected shape's strip along the bottom of the preview, on its right: its counts as steppers
/// (<see cref="SlangShapeCounts"/>: SIDES, POINTS, REPEATED COUNT, from the library's count tags), then its switches
/// (<see cref="SlangShapeSwitches"/>: MIRROR X, MIRROR Y, from the flag tags) as buttons, bright while on. A press
/// writes into the code, one undo step. Hidden while no shape is selected.
/// </summary>
internal sealed class PreviewSwitches : IDisposable
{
    private enum SwitchCommand { Flip, Less, More }

    /// <summary>How wide a count's stepper is: its name, its number, - and +.</summary>
    private const float CountWidth = UiMetrics.Control.Xl * 5;

    private readonly UiNode _frame;
    private readonly Func<string, int, IReadOnlyList<string>> _parameterNames;
    private readonly IDisposable _presses;
    private readonly List<(string Method, IReadOnlyList<HandleTag> Flags, int Flag)> _switches = [];
    private readonly List<Button> _buttons = [];
    private readonly List<Stepper> _steppers = [];
    private List<ShapeCount> _counts = [];
    private SlangHandleTags _tags = SlangHandleTags.FromSources([]);
    private UiNode _row, _countRow;
    private ShapeChain? _selected;
    private TextBuffer? _buffer;
    private TextHistory? _history;
    private Action _done = () => { };

    /// <param name="parameterNames">The library's parameter names by call and argument.</param>
    public PreviewSwitches(UiNode frame, Func<string, int, IReadOnlyList<string>> parameterNames)
    {
        (_frame, _parameterNames) = (frame, parameterNames);
        _presses = UiCommandEvents.OnPressed<SwitchCommand>(frame.Entity.Store, (command, press, _) => Pressed(command, press.Arg));
    }

    /// <summary>Builds a button for every flag the library tags, in a row anchored to the preview's bottom right, the counts' row first.</summary>
    public void Use(SlangHandleTags tags)
    {
        _tags = tags;
        if (!_row.IsNull)
            UiLayout.DeleteSubtree(_row.Entity);
        _switches.Clear();
        _buttons.Clear();
        (_counts, _selected) = ([], null);
        _steppers.Clear();
        foreach ((string method, IReadOnlyList<HandleTag> flags) in tags.Switches())
        {
            for (int flag = 0; flag < flags.Count; flag++)
                _switches.Add((method, flags, flag));
        }

        var counts = new Row(gap: UiMetrics.Space.Sm);
        var row = new Row(gap: UiMetrics.Space.Xs) { counts };
        for (int i = 0; i < _switches.Count; i++)
        {
            (string method, IReadOnlyList<HandleTag> flags, int flag) = _switches[i];
            string label = flags[flag].Label.Length > 0 ? flags[flag].Label : $"{method} {flags[flag].Parameter}".ToUpperInvariant();
            var button = new Button(label, UiType.Small, cmd: Cmd(SwitchCommand.Flip, i), tip: $"{method}({flags[flag].Parameter}) on the selected shape");
            _buttons.Add(button);
            row.Add(button);
        }

        _row = _frame.Add(row).Node.Anchor(UiEdge.BottomRight, UiMetrics.Space.Sm).Hidden();
        _countRow = counts.Node;
    }

    /// <summary>Each frame: the selected shape (null hides the row), its counts and each switch's state on it.</summary>
    public void Show(ShapeChain? selected, TextBuffer? buffer, TextHistory history, Action done)
    {
        bool changed = !ReferenceEquals(selected, _selected);
        (_selected, _buffer, _history, _done) = (selected, buffer, history, done);
        if (_row.IsNull)
            return;
        UiLayout.SetHidden(_row.Entity, selected is null);
        if (selected is null)
            return;
        for (int i = 0; i < _switches.Count; i++)
        {
            (string method, IReadOnlyList<HandleTag> flags, int flag) = _switches[i];
            _buttons[i].Node.Chosen(SlangShapeSwitches.IsOn(selected, method, flags, flag));
        }

        if (changed)
            ShowCounts(SlangShapeCounts.Of(selected, _tags, _parameterNames));
    }

    /// <summary>The selected shape's counts: a stepper each, made again only when which counts there are changes.</summary>
    private void ShowCounts(List<ShapeCount> counts)
    {
        bool same = counts.Select(count => count.Label).SequenceEqual(_counts.Select(count => count.Label));
        _counts = counts;
        if (!same)
        {
            foreach (Stepper stepper in _steppers)
                UiLayout.DeleteSubtree(stepper.Node.Entity);
            _steppers.Clear();
            for (int i = 0; i < counts.Count; i++)
            {
                var stepper = new Stepper(counts[i].Label, "", CountWidth, UiType.Small,
                    less: Cmd(SwitchCommand.Less, i), more: Cmd(SwitchCommand.More, i),
                    lessTip: $"One less {counts[i].Parameter}", moreTip: $"One more {counts[i].Parameter}");
                _countRow.Add(stepper);
                _steppers.Add(stepper);
            }
        }

        for (int i = 0; i < counts.Count; i++)
            UiText.Set(_steppers[i].Value, counts[i].Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private void Pressed(SwitchCommand command, int index)
    {
        if (_selected is not { } chain || _buffer is not { } buffer)
            return;
        HandleEdit? edit = command switch
        {
            SwitchCommand.Flip when index < _switches.Count => SlangShapeSwitches.Flip(chain, _switches[index].Method, _switches[index].Flags, _switches[index].Flag),
            SwitchCommand.Less when index < _counts.Count => _counts[index].By(-1),
            SwitchCommand.More when index < _counts.Count => _counts[index].By(1),
            _ => null,
        };
        if (edit is not { } written)
            return;
        (int line, int from) = TextPlaces.Place(buffer.Lines, written.From);
        (int endLine, int to) = TextPlaces.Place(buffer.Lines, written.To);
        if (endLine != line)
            return;
        _history?.Hold();
        buffer.Edit(line, from, to, written.Text);
        _history?.LetGo();
        _done();
    }

    public void Dispose() => _presses.Dispose();
}

/// <summary>Offsets into lines joined by '\n', and back.</summary>
internal static class TextPlaces
{
    public static int Offset(IReadOnlyList<string> lines, int line, int column)
    {
        int offset = 0;
        for (int i = 0; i < line && i < lines.Count; i++)
            offset += lines[i].Length + 1;
        return offset + column;
    }

    public static (int Line, int Column) Place(IReadOnlyList<string> lines, int offset)
    {
        for (int line = 0; line < lines.Count; line++)
        {
            if (offset <= lines[line].Length)
                return (line, offset);
            offset -= lines[line].Length + 1;
        }

        return (lines.Count - 1, lines[^1].Length);
    }
}
