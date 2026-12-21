using System.Collections.Generic;
using System.Text;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Color = Xanadu.Core.Maths.Color;
using Rect2 = Xanadu.Core.Maths.Rect2;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>A question over the code that has to be answered before going on.</summary>
internal sealed record EditorQuestion(string Title, string Message, string Yes, Action OnYes);

/// <summary>
/// The strip of open texts over the code, and the box that asks before something lasting happens (editing the
/// library, dropping unsaved changes). Each tab is its button in the strip (<see cref="EditorTab"/>): its
/// <see cref="Subject"/> is the text it shows, the UI's <see cref="Picked"/> is on the one shown, and its close cross
/// follows it. The strip is a row at the top of the code's column, laid out with it, so it never trails the code; one
/// that can't be edited says so at the strip's end. The question sits on the values column's layer, over the code.
/// </summary>
internal sealed class EditorTabs : IDisposable
{
    private enum TabCommand { Show, Close, Yes, No, Split, CloseGroup }

    public const float Height = 28;
    private const float Cross = 20;

    private readonly UiNode _layer;
    private readonly bool _alone, _closes, _gpu;
    private readonly List<Entity> _tabs = [];
    private readonly UiNode _strip;
    private readonly UiNode _scrim;
    private readonly UiNode _dialog;
    private readonly Entity _title, _message, _yes, _note, _split;
    private readonly IDisposable? _presses;

    /// <summary>The last tab pressed and whether on its cross, SPLIT or CLOSE, and the last answer, until taken.</summary>
    private (Entity Tab, bool Close)? _tabPressed;
    private bool _splitPressed, _closePressed;
    private bool? _choice;
    private string _shown = "";
    private Rect2 _code;
    private EditorQuestion? _question;

    /// <param name="column">The code's column: the strip is its first row.</param>
    /// <param name="alone">Whether the strip shows while it holds only one tab; it then ends with SPLIT.</param>
    /// <param name="closes">Whether it ends with CLOSE, taking its view away.</param>
    /// <param name="gpu">Whether the IDE's frame-list world draws the strip (<c>ide.code_tabs</c>); the CPU keeps only a spacer and the dialog.</param>
    public EditorTabs(EntityStore entities, UiNode column, bool alone, bool closes = false, bool gpu = false)
    {
        (_alone, _closes, _gpu) = (alone, closes, gpu);
        _layer = UiNode.Layer(entities, default, UiLayers.ShaderEditorValues, null, UiStage.Full).Theme(UiThemes.Tools);
        _strip = gpu
            ? column.Row().Height(IdeCodeChromeLink.StripHeight)
            : column.Row().Height(Height).Gap(0).Cross(StackCrossAlignment.Stretch).Fill(UiRole.Inset);
        if (!gpu)
        {
            _note = _strip.Text("", UiType.Small, align: TextAlign.Right).DimText().Grow().Fit().Entity;
            _split = _strip.Button("SPLIT", UiType.Small).Quiet().Height(Height).Tooltip("Another view of the code beside this one (Ctrl+\\)")
                .With(Command(TabCommand.Split)).Entity;
            UiLayout.SetHidden(_split, !alone);
            if (closes)
                _strip.Button("CLOSE", UiType.Small).Quiet().Height(Height).Tooltip("Close this view").With(Command(TabCommand.CloseGroup));
        }

        _scrim = _layer.Rect(new Color(0, 0, 0, 0.35f)).Hidden();
        _dialog = _layer.Panel().Gap(UiMetrics.Space.Md).Cross(StackCrossAlignment.Start).Hidden();
        _title = _dialog.Text("", UiType.Label).Entity;
        _message = _dialog.Text("", UiType.Small).DimText().Entity;
        UiNode buttons = _dialog.Row().Gap(UiMetrics.Space.Sm);
        _yes = buttons.Button("YES", UiType.Small).Primary().With(Command(TabCommand.Yes)).Entity;
        buttons.Button("CANCEL", UiType.Small).Secondary().With(Command(TabCommand.No));
        _presses = UiCommandEvents.OnPressed<TabCommand>(entities, (command, press, _) =>
        {
            if (press.Owner != _strip.Entity)
                return;
            switch (command)
            {
                case TabCommand.Yes or TabCommand.No: _choice = command == TabCommand.Yes; break;
                case TabCommand.Split: _splitPressed = true; break;
                case TabCommand.CloseGroup: _closePressed = true; break;
                default: _tabPressed = (entities.GetEntityById(press.Arg), command == TabCommand.Close); break;
            }
        });
    }

    private UiCommand Command(TabCommand command, int tab = 0) => UiCommand.Of(command, tab, owner: _strip.Entity);

    /// <summary>The tabs, in the strip's order.</summary>
    public List<Entity> Tabs
    {
        get
        {
            if (_gpu)
                return [.. _tabs];
            var tabs = new List<Entity>();
            foreach (Entity child in _strip.Entity.ChildEntities)
            {
                if (child.Tags.Has<EditorTab>())
                    tabs.Add(child);
            }

            return tabs;
        }
    }

    /// <summary>The strip's laid-out box, for forwarding clicks to the GPU world.</summary>
    public Rect2 Box => UiLayout.Box(_strip.Entity);

    /// <summary>Applies a click reported by the IDE's frame-list world (<see cref="IdeCodeRequest"/>).</summary>
    public void Request(IdeCodeRequestKind kind, int tab)
    {
        List<Entity> tabs = Tabs;
        switch (kind)
        {
            case IdeCodeRequestKind.ShowTab when tab >= 0 && tab < tabs.Count: _tabPressed = (tabs[tab], false); break;
            case IdeCodeRequestKind.CloseTab when tab >= 0 && tab < tabs.Count: _tabPressed = (tabs[tab], true); break;
            case IdeCodeRequestKind.Split: _splitPressed = true; break;
            case IdeCodeRequestKind.CloseView: _closePressed = true; break;
        }
    }

    /// <summary>What a tab says: its file's name, without the folders it is in (<c>hud.xs</c>, not <c>game/swarm/hud.xs</c>).</summary>
    private static string NameOf(Entity text) => Texts.Label(text)[(Texts.Label(text).LastIndexOf('/') + 1)..];

    /// <summary>A tab on <paramref name="text"/> at <paramref name="index"/> among the tabs (the end for -1), with its cross.</summary>
    public Entity Add(Entity text, int index = -1)
    {
        if (_gpu)
        {
            Entity entity = _strip.Entity.Store.CreateEntity(new Subject(text), new FirstRow(), Tags.Get<EditorTab>());
            int place = index < 0 || index > _tabs.Count ? _tabs.Count : index;
            _tabs.Insert(place, entity);
            _shown = "";
            return entity;
        }
        int count = Tabs.Count;
        UiNode tab = _strip.Button(NameOf(text), UiType.Small).Height(Height).Quiet()
            .With(new Subject(text)).With(new FirstRow()).Tag<EditorTab>();
        tab.With(Command(TabCommand.Show, tab.Entity.Id));
        UiNode cross = _strip.Button("×", UiType.Small).Quiet().Size(Cross, Height).Tooltip("Close this tab")
            .With(Command(TabCommand.Close, tab.Entity.Id));
        int at = (index < 0 || index > count ? count : index) * 2;
        UiLayout.MoveChild(_strip.Entity, tab.Entity, at);
        UiLayout.MoveChild(_strip.Entity, cross.Entity, at + 1);
        _shown = "";
        return tab.Entity;
    }

    /// <summary>Takes a tab and its cross out of the strip.</summary>
    public void Remove(Entity tab)
    {
        if (_gpu)
        {
            _tabs.Remove(tab);
            tab.DeleteEntity();
            _shown = "";
            return;
        }
        Entity parent = _strip.Entity;
        int at = parent.GetChildIndex(tab);
        Entity cross = parent.ChildEntities[at + 1];
        UiLayout.DeleteSubtree(cross);
        UiLayout.DeleteSubtree(tab);
        _shown = "";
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

    /// <summary>
    /// The tabs' labels (a dot on unsaved ones), the shown one picked, crosses while there are two or more, the note on
    /// the shown text, SPLIT while <paramref name="splits"/>; restyled only when one of those changed.
    /// </summary>
    public void Draw(bool splits)
    {
        if (_gpu)
        {
            UiLayout.SetHidden(_strip.Entity, !_alone && _tabs.Count == 1);
            return;
        }
        List<Entity> tabs = Tabs;
        var look = new StringBuilder().Append(splits).Append('|').Append(tabs.Count);
        foreach (Entity tab in tabs)
        {
            Entity text = tab.GetComponent<Subject>().Target;
            look.Append('|').Append(Texts.Label(text)).Append(Texts.Dirty(text)).Append(Texts.IsReadOnly(text)).Append(tab.Tags.Has<Picked>());
        }

        string shown = look.ToString();
        if (shown == _shown)
            return;
        _shown = shown;
        UiLayout.SetHidden(_strip.Entity, !_alone && tabs.Count == 1);
        Entity on = default;
        foreach (Entity tab in tabs)
        {
            Entity text = tab.GetComponent<Subject>().Target;
            bool picked = tab.Tags.Has<Picked>();
            if (picked)
                on = text;
            UiText.Set(tab, Texts.Dirty(text) ? NameOf(text) + " •" : NameOf(text));
            UiNode button = UiNode.Wrap(tab);
            if (picked)
                button.Fill(UiCodeRole.Background).TextColor(UiRole.TextBright);
            else
                button.Quiet();
            UiLayout.SetHidden(_strip.Entity.ChildEntities[_strip.Entity.GetChildIndex(tab) + 1], tabs.Count == 1);
        }

        UiText.Set(_note, Note(on));
        UiLayout.SetHidden(_split, !(_alone && splits));
    }

    /// <summary>The strip as the IDE's frame-list world takes it (<see cref="IdeCodeChromeLink"/>): what <see cref="Draw"/> shows on the CPU.</summary>
    public IdeCodeStrip Row(bool splits)
    {
        var tabs = new List<IdeCodeTab>();
        Entity on = default;
        foreach (Entity tab in Tabs)
        {
            Entity text = tab.GetComponent<Subject>().Target;
            if (tab.Tags.Has<Picked>())
                on = text;
            tabs.Add(new IdeCodeTab(NameOf(text), tab.Tags.Has<Picked>(), Texts.Dirty(text)));
        }

        return new IdeCodeStrip(_alone, splits, _closes, Note(on), tabs);
    }

    /// <summary>What the strip says of the shown text: read-only, and why.</summary>
    private static string Note(Entity on) => on.IsNull ? "" : Texts.IsGenerated(on) ? "read-only · from the last good compile"
        : Texts.IsReadOnly(on) ? "read-only library · type to unlock" : "";

    /// <summary>The tab pressed since the last call, and whether on its cross; null for none.</summary>
    public (Entity Tab, bool Close)? TakeTab()
    {
        (Entity Tab, bool Close)? pressed = _tabPressed;
        _tabPressed = null;
        return pressed is { Tab.IsNull: false } ? pressed : null;
    }

    /// <summary>Whether SPLIT, or the view's CLOSE, was pressed since the last call.</summary>
    public (bool Split, bool Close) TakeView()
    {
        (bool, bool) pressed = (_splitPressed, _closePressed);
        (_splitPressed, _closePressed) = (false, false);
        return pressed;
    }

    /// <summary>
    /// Answers the open question from YES or CANCEL, or Enter / Esc: yes runs it, no gives the code its
    /// focus back (<paramref name="focus"/>). True while one is open (the pointer is its).
    /// </summary>
    public bool PollDialog(MoonWorks.Input.Inputs? inputs, Action focus)
    {
        bool? choice = _choice;
        _choice = null;
        if (Question is not { } question)
            return false;
        if (inputs is not null)
        {
            if (inputs.Keyboard.IsPressed(MoonWorks.Input.KeyCode.Return) || inputs.Keyboard.IsPressed(MoonWorks.Input.KeyCode.KeypadEnter))
                choice = true;
            else if (inputs.Keyboard.IsPressed(MoonWorks.Input.KeyCode.Escape))
                choice = false;
        }

        if (choice is { } yes)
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
        _presses?.Dispose();
        foreach (Entity tab in _tabs)
            tab.DeleteEntity();
        _tabs.Clear();
        UiLayout.DeleteSubtree(_strip.Entity);
        UiLayout.DeleteSubtree(_layer.Entity);
    }
}
