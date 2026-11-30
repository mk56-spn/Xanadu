using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Color = Xanadu.Core.Maths.Color;
using Rect2 = Xanadu.Core.Maths.Rect2;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>One tab as the strip shows it.</summary>
internal readonly record struct TabLook(string Label, bool Dirty, bool ReadOnly, bool Closes, bool Generated = false);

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
    private enum TabCommand { Show, Close, Yes, No, Split, CloseGroup }

    /// <summary>What <see cref="TakeTab"/> says for SPLIT, and for the group's CLOSE.</summary>
    public const int SplitTab = -1, CloseGroup = -2;


    public const float Height = 28;
    private const float Cross = 20;

    private readonly UiNode _layer;
    private readonly bool _alone, _closes;
    private readonly UiNode _strip;
    private readonly UiNode _scrim;
    private readonly UiNode _dialog;
    private readonly Entity _title, _message, _yes;
    private readonly IDisposable _presses;

    /// <summary>The last tab pressed and whether on its cross, and the last answer pressed, until taken.</summary>
    private (int Tab, bool Close)? _tabPressed;
    private bool? _answered;
    private string _shown = "";
    private Rect2 _code;
    private EditorQuestion? _question;

    /// <param name="column">The code's column: the strip is its first row.</param>
    /// <param name="alone">Whether the strip shows while it holds only the shader's own tab; it then ends with SPLIT.</param>
    /// <param name="closes">Whether it ends with CLOSE, taking its group away.</param>
    public EditorTabs(EntityStore entities, UiNode column, bool alone, bool closes = false)
    {
        (_alone, _closes) = (alone, closes);
        _layer = UiNode.Layer(entities, default, UiLayers.ShaderEditorValues, null, UiStage.Full).Theme(UiThemes.Tools);
        _strip = column.Row().Height(Height).Gap(1).Cross(StackCrossAlignment.Stretch).Fill(column.Roles.Inset);

        _scrim = _layer.Rect(new Color(0, 0, 0, 0.35f)).Hidden();
        _dialog = _layer.Panel().Gap(UiMetrics.Space.Md).Cross(StackCrossAlignment.Start).Hidden();
        _title = _dialog.Text("", UiType.Label).Entity;
        _message = _dialog.Text("", UiType.Small).DimText().Entity;
        UiNode answers = _dialog.Row().Gap(UiMetrics.Space.Sm);
        _yes = answers.Button("YES", UiType.Small).Primary().With(Command(TabCommand.Yes)).Entity;
        answers.Button("CANCEL", UiType.Small).Secondary().With(Command(TabCommand.No));
        _presses = UiCommandEvents.OnPressed<TabCommand>(entities, (command, press, _) =>
        {
            if (press.Owner != _strip.Entity)
                return;
            if (command is TabCommand.Yes or TabCommand.No)
                _answered = command == TabCommand.Yes;
            else if (command is TabCommand.Split or TabCommand.CloseGroup)
                _tabPressed = (command == TabCommand.Split ? SplitTab : CloseGroup, false);
            else
                _tabPressed = (press.Arg, command == TabCommand.Close);
        });
    }


    private UiCommand Command(TabCommand command, int tab = 0) => UiCommand.Of(command, tab, owner: _strip.Entity);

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

    /// <summary>Whether SPLIT is offered: there is room for another view.</summary>
    public bool Splits { get; set; } = true;

    public void Draw(IReadOnlyList<TabLook> tabs, int open)
    {
        string shown = $"{open}|{Splits}|" + string.Join("|", tabs.Select(tab => $"{tab.Label}:{tab.Dirty}:{tab.ReadOnly}:{tab.Closes}:{tab.Generated}"));
        if (shown == _shown)
            return;
        _shown = shown;
        UiLayout.SetHidden(_strip.Entity, !_alone && tabs.Count == 1);

        UiLayout.DeleteChildren(_strip.Entity);
        for (int i = 0; i < tabs.Count; i++)
        {
            TabLook tab = tabs[i];
            UiNode button = _strip.Button(tab.Dirty ? tab.Label + " •" : tab.Label, UiType.Small).Mono().Height(Height).Chosen(i == open)
                .With(Command(TabCommand.Show, i));
            if (i != open)
                button.Quiet();
            if (tab.Closes)
                _strip.Button("×", UiType.Small).Quiet().Size(Cross, Height).Tooltip("Close this tab").With(Command(TabCommand.Close, i));
        }

        TabLook? on = open >= 0 && open < tabs.Count ? tabs[open] : null;
        string note = on is { Generated: true } ? "read-only · from the last good compile"
            : on is { ReadOnly: true } ? "read-only library · type to unlock" : "";
        _strip.Text(note, UiType.Small, align: TextAlign.Right).DimText().Grow().Fit();
        if (_alone && Splits)
            _strip.Button("SPLIT", UiType.Small).Quiet().Height(Height).Tooltip("Another view of the code beside this one (Ctrl+\\)")
                .With(Command(TabCommand.Split));
        if (_closes)
            _strip.Button("CLOSE", UiType.Small).Quiet().Height(Height).Tooltip("Close this view").With(Command(TabCommand.CloseGroup));
    }

    /// <summary>The tab pressed since the last call, and whether on its cross; null for none.</summary>
    public (int Tab, bool Close)? TakeTab()
    {
        (int Tab, bool Close)? pressed = _tabPressed;
        _tabPressed = null;
        return pressed;
    }

    /// <summary>
    /// Answers the open question from YES or CANCEL, or Enter / Esc: yes runs it, no gives the code its
    /// focus back (<paramref name="focus"/>). True while one is open (the pointer is its).
    /// </summary>
    public bool Answer(MoonWorks.Input.Inputs? inputs, Action focus)
    {
        bool? answer = _answered;
        _answered = null;
        if (Question is not { } question)
            return false;
        if (inputs is not null)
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
        _presses.Dispose();
        UiLayout.DeleteSubtree(_strip.Entity);
        UiLayout.DeleteSubtree(_layer.Entity);
    }
}
