using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using KeyCode = MoonWorks.Input.KeyCode;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>One thing a <see cref="QuickPick"/> offers: what it is called, where it is or what it does, its kind, and what picking it does.</summary>
internal readonly record struct PickItem(string Name, string Detail, string Kind, Action Pick);

/// <summary>
/// The IDE's one popup for going somewhere by typing (IntelliJ's Search Everywhere): a field over a list, near the top
/// of the stage, over everything but the docs. Whoever opens it gives what to list for each query
/// (<see cref="Show"/>): files, names in the code, places a text is found, actions. Up and Down (and Page Up/Down) choose,
/// Enter or a click picks, Esc or a press outside closes it. The field keeps the keys while it is open.
/// </summary>
internal sealed class QuickPick : IDisposable
{
    private enum PickCommand { Row, Close }

    private const float Width = 860, RowHeight = UiMetrics.Control.Xs, Rows = 16, KindWidth = 96, DetailWidth = 300;

    private readonly UiNode _scrim, _title, _hint, _field, _empty;
    private readonly PooledList _list;
    private readonly List<PickRow> _rows = [];
    private readonly IDisposable _presses;
    private Func<string, IReadOnlyList<PickItem>> _source = _ => [];
    private IReadOnlyList<PickItem> _items = [];
    private string? _shownQuery;
    private int _selected;
    private bool _fieldHad;
    private (PickCommand Command, int Slot)? _pressed;

    public QuickPick(EntityStore entities)
    {
        UiNode layer = UiNode.Layer(entities, default, UiLayers.ShaderQuickPick, null, UiStage.Full).Theme(UiThemes.Tools);
        _scrim = layer.Column().Cover().Fill(new Color(0f, 0f, 0f, 0.35f)).Input().With(UiCommand.Of(PickCommand.Close, owner: layer.Entity))
            .Pad(UiMetrics.Space.Xxl * 3).Cross(StackCrossAlignment.Center).Main(StackMainAlignment.Start);
        Label title, hint, empty;
        Field field;
        _scrim.Add(new Panel(width: Width, cross: StackCrossAlignment.Stretch)
        {
            new Row(gap: UiMetrics.Space.Sm, cross: StackCrossAlignment.Center)
            {
                (title = new Label("", UiType.Small, ink: Ink.Accent, width: 260, fit: true)),
                (hint = new Label("", UiType.Caption, ink: Ink.Dim, grow: 1, align: TextAlign.Right, fit: true)),
            },
            (field = new Field("", UiType.Body, height: UiMetrics.Control.Sm)),
            (empty = new Label("nothing found", UiType.Small, ink: Ink.Dim) { Hidden = true }),
            (_list = new PooledList(RowHeight, UiMetrics.Space.Xxs, changed: Fill, height: Rows * (RowHeight + UiMetrics.Space.Xxs))
            {
                Row = slot => [Remember(new PickRow(slot, layer.Entity))],
            }),
        }).Node.Outlined();
        (_title, _hint, _field, _empty) = (title.Node, hint.Node, field.Node, empty.Node);
        _scrim.Hidden();
        _presses = UiCommandEvents.OnPressed<PickCommand>(entities, (command, press, _) =>
        {
            if (press.Owner == layer.Entity)
                _pressed = (command, press.Arg);
        });
    }

    private PickRow Remember(PickRow row)
    {
        _rows.Add(row);
        return row;
    }

    public bool Open => !UiLayout.IsHidden(_scrim.Entity);

    private string Query
    {
        get => _field.Entity.GetComponent<TextField>().Value;
        set => _field.Entity.GetComponent<TextField>().Value = value;
    }

    /// <summary>Opens on <paramref name="query"/>, listing what <paramref name="source"/> gives for each query typed.</summary>
    public void Show(string title, string hint, Func<string, IReadOnlyList<PickItem>> source, string query = "")
    {
        _source = source;
        _title.SetText(title);
        _hint.SetText(hint);
        Query = query;
        _shownQuery = null;
        _scrim.Hidden(false);
        FocusField();
    }

    /// <summary>Asks the source again for the query as it is (what it lists has grown: a library read off the frame).</summary>
    public void Refresh() => _shownQuery = null;

    public void Close()
    {
        _scrim.Hidden(true);
        _field.Entity.RemoveTag<TextFieldFocused>();
        _source = _ => [];
        _items = [];
    }

    /// <summary>After the UI's systems: the list follows the query, the keys choose and pick, presses pick or close; true while open.</summary>
    public bool Update(MoonWorks.Input.Inputs? inputs)
    {
        if (!Open)
            return false;
        if (_pressed is { } pressed)
        {
            _pressed = null;
            if (pressed.Command == PickCommand.Close)
            {
                Close();
                return false;
            }

            _selected = _list.Node.Entity.GetComponent<UiList>().First + pressed.Slot;
            Pick();
            return Open;
        }

        if (Query != _shownQuery)
        {
            _shownQuery = Query;
            _items = _source(Query);
            _selected = 0;
            UiLists.SetCount(_list.Node.Entity, _items.Count);
            _empty.Hidden(_items.Count > 0);
        }

        if (inputs?.Keyboard is { } keys)
            Keys(keys);
        _fieldHad = _field.Entity.Tags.Has<TextFieldFocused>();
        return Open;
    }

    private void Keys(MoonWorks.Input.Keyboard keys)
    {
        if (keys.IsPressed(KeyCode.Escape))
        {
            Close();
            return;
        }

        int by = keys.IsPressed(KeyCode.Down) ? 1 : keys.IsPressed(KeyCode.Up) ? -1
            : keys.IsPressed(KeyCode.PageDown) ? (int)Rows : keys.IsPressed(KeyCode.PageUp) ? -(int)Rows : 0;
        if (by != 0 && _items.Count > 0)
        {
            _selected = Math.Clamp(_selected + by, 0, _items.Count - 1);
            UiLists.Reveal(_list.Node.Entity, _selected);
            Fill();
        }

        // The field lets go of the keys on Enter: that is the pick.
        if ((keys.IsPressed(KeyCode.Return) || keys.IsPressed(KeyCode.KeypadEnter)) && _fieldHad)
            Pick();
        else if (Open && !_field.Entity.Tags.Has<TextFieldFocused>())
            FocusField();
    }

    private void Pick()
    {
        if (_selected < 0 || _selected >= _items.Count)
        {
            FocusField();
            return;
        }

        PickItem item = _items[_selected];
        Close();
        item.Pick();
    }

    private void FocusField()
    {
        foreach (Entity editor in _field.Entity.Store.Query().AllTags(Tags.Get<TextEditorFocused>()).ToEntityList())
            editor.RemoveTag<TextEditorFocused>();
        _field.Entity.AddTag<TextFieldFocused>();
    }

    /// <summary>The pooled rows show the items from the list's top, the chosen one lit.</summary>
    private void Fill()
    {
        UiList view = _list.Node.Entity.GetComponent<UiList>();
        for (int i = 0; i < view.Shown && i < _rows.Count; i++)
        {
            int index = view.First + i;
            if (index >= _items.Count)
                continue;
            PickItem item = _items[index];
            _rows[i].Show(item, index == _selected);
        }
    }

    public void Dispose() => _presses.Dispose();

    /// <summary>A row: the name, where it is, and its kind; a press picks it.</summary>
    private sealed class PickRow(int slot, Entity owner) : UiSpec(grow: 1, stretch: true)
    {
        private readonly Label _name = new("", UiType.Small, grow: 1, fit: true);
        private readonly Label _detail = new("", UiType.Caption, ink: Ink.Dim, width: DetailWidth, fit: true, align: TextAlign.Right);
        private readonly Label _kind = new("", UiType.Caption, ink: Ink.Dim, width: KindWidth, fit: true, align: TextAlign.Right);
        private Row _row = null!;

        protected override UiNode Create(UiNode parent) =>
            parent.Add(_row = new Row(gap: UiMetrics.Space.Sm, pad: UiMetrics.Space.Xs, cross: StackCrossAlignment.Center, tone: Tone.Quiet,
                cmd: UiCommand.Of(PickCommand.Row, slot, owner: owner))
            {
                _name, _detail, _kind,
            }).Node;

        public void Show(PickItem item, bool chosen)
        {
            _row.Node.QuietChosen(chosen);
            _name.Node.SetText(item.Name);
            _detail.Node.SetText(item.Detail);
            _kind.Node.SetText(item.Kind);
        }
    }
}
