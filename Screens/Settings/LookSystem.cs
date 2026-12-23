using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems;
using static Xanadu.Ui.Ecs.Ui.Tree.UiSpecs;
using Slot = Xanadu.Ui.Ecs.Ui.UiPaint.Slot;

namespace Xanadu.Screens.Settings;

/// <summary>What the LOOK window's buttons ask; <see cref="Toggle"/> is the one a tool puts on its own button or menu entry.</summary>
public enum LookCommand { Toggle, Close, Pick, ResetOne, ResetAll }

/// <summary>
/// The tools' LOOK window, the same in every tool: the interface and code presets, then every colour of the look
/// in a list, the picked one in a colour field over it. Any button carrying <see cref="LookCommand.Toggle"/> opens
/// and closes it; changes show at once (the theme row restyles on the GPU) and are kept through <see cref="ToolLook"/>.
/// Built on first open, on its own layer (<see cref="UiLayers.Look"/>).
/// </summary>
public sealed class LookSystem : BaseSystem, IDisposable
{
    private const float WindowWidth = 420, WindowHeight = 1000, RowHeight = 24, Swatch = 16;

    private readonly EntityStore _store;
    private readonly IDisposable _presses;
    private readonly List<UiNode> _rows = [];
    private UiNode _layer, _field, _name;
    private int _picked;

    public LookSystem(EntityStore store)
    {
        _store = store;
        ToolLook.Load();
        _presses = UiCommandEvents.OnPressed<LookCommand>(store, (command, press, _) => Pressed(command, press.Arg));
        _startOpen = Environment.GetEnvironmentVariable("XANADU_LOOK_OPEN") is { Length: > 0 } open ? int.TryParse(open, out int row) ? row : 0 : -1;
    }

    /// <summary>XANADU_LOOK_OPEN=[row] opens the window on the first frame, that colour picked, for shots; -1 when not asked.</summary>
    private int _startOpen;

    /// <summary>Whether the window shows.</summary>
    public bool Open => !_layer.IsNull && !UiLayout.IsHidden(_layer);

    public void Dispose() => _presses.Dispose();

    /// <summary>Opens the window, or puts it away.</summary>
    public void Toggle()
    {
        if (_layer.IsNull)
            Build();
        else
            _layer.Hidden(Open);
    }

    private void Pressed(LookCommand command, int arg)
    {
        switch (command)
        {
            case LookCommand.Toggle:
                Toggle();
                break;
            case LookCommand.Close:
                _layer.Hidden();
                break;
            case LookCommand.Pick:
                Pick(arg);
                break;
            case LookCommand.ResetOne:
                ToolLook.Reset(PickedSlot);
                ShowMarks();
                break;
            case LookCommand.ResetAll:
                ToolLook.ResetAll();
                ShowMarks();
                break;
        }
    }

    private Slot PickedSlot => UiThemeSlots.All[_picked].Slot;

    protected override void OnUpdateGroup()
    {
        if (_startOpen >= 0)
        {
            _picked = _startOpen;
            _startOpen = -1;
            Build();
        }

        if (!Open)
            return;

        // A picker drag shows live without saving; a typed, dropped or let-go colour is kept.
        Entity field = _field.Entity;
        if (UiColorField.TakeLive(field, out Color live))
            ToolLook.Set(PickedSlot, live, keep: false);
        if (UiColorField.TakeCommit(field, out Color colour))
        {
            ToolLook.Set(PickedSlot, colour);
            ShowMarks();
        }

        if (!UiColorField.IsEditing(field))
            UiColorField.Show(field, ToolLook.Colour(PickedSlot));
    }

    private void Build()
    {
        float inner = WindowWidth - UiMetrics.Space.Md * 2;
        _layer = UiNode.Layer(_store, default, UiLayers.Look, HostPlatform.Visuals, UiStage.Full).Theme(UiThemes.Tools);
        UiNode list = default;
        // Under the tools' shared header, so the button that opened it stays in reach.
        UiNode page = _layer.Page().Main(StackMainAlignment.Start).Cross(StackCrossAlignment.End).Pad(UiMetrics.Space.Sm);
        page.Add(new Box(height: EditorShellMetrics.HeaderHeight));
        page.Add(
            new Column(width: WindowWidth, height: WindowHeight, pad: UiMetrics.Space.Md, gap: UiMetrics.Space.Sm,
                cross: StackCrossAlignment.Stretch, tone: Tone.Solid, style: n => n.Outlined().Input())
            {
                new Row(gap: UiMetrics.Space.Sm, cross: StackCrossAlignment.Center)
                {
                    new Label("LOOK", UiType.Heading, ink: Ink.Accent),
                    new Spacer(),
                    new Button("CLOSE", UiType.Small, tone: Tone.Secondary, cmd: Cmd(LookCommand.Close), tip: "Put the window away; the look stays"),
                },
                new Label("Shared by the shader IDE, the animator and the editor, and kept on this machine.", UiType.Small, ink: Ink.Dim, wrap: true),
                PresetRow("INTERFACE", Names(UiThemePresets.Interface), ToolLook.Interface, ToolLook.PickInterface, inner),
                PresetRow("CODE", Names(UiThemePresets.Code), ToolLook.Code, ToolLook.PickCode, inner),
                new Custom(p => _name = p.Text("", UiType.Label).AccentText()),
                new Custom(p => _field = p.ColorField("COLOUR", inner,
                    "This colour of the look, set by hand: drag in the picker, type a hex, or drop a swatch on it")),
                new Row(gap: UiMetrics.Space.Sm)
                {
                    new Button("RESET COLOUR", UiType.Small, tone: Tone.Secondary, cmd: Cmd(LookCommand.ResetOne),
                        tip: "Give this colour back to the presets"),
                    new Button("RESET ALL", UiType.Small, tone: Tone.Danger, cmd: Cmd(LookCommand.ResetAll),
                        tip: "Give every colour set by hand back to the presets"),
                },
                new Scroll(grow: 1, stretch: true)
                {
                    new Custom(p => list = p.Column().Gap(UiMetrics.Space.Xxs).Cross(StackCrossAlignment.Stretch)),
                },
            });

        UiThemeGroup? group = null;
        for (int i = 0; i < UiThemeSlots.All.Count; i++)
        {
            UiThemeSlot slot = UiThemeSlots.All[i];
            if (slot.Group != group)
            {
                group = slot.Group;
                list.Text(slot.Group.ToString().ToUpperInvariant(), UiType.Small).DimText();
            }

            UiNode row = list.Row().Height(RowHeight).Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center).Stretch();
            row.Rect(UiPaint.Role(slot.Slot), size: new Vector2(Swatch, Swatch)).Outlined();
            _rows.Add(row.Button("", UiType.Small).Align(TextAlign.Left).Height(RowHeight).Grow().Secondary()
                .With(UiCommand.Of(LookCommand.Pick, i)).Tooltip("Set this colour by hand"));
        }

        ShowMarks();
        Pick(_picked);
    }

    /// <summary>A preset's name and its dropdown, wearing the pick at once.</summary>
    private static Row PresetRow(string label, IReadOnlyList<string> names, int picked, Action<int> pick, float width) =>
        new(gap: UiMetrics.Space.Sm, cross: StackCrossAlignment.Center)
        {
            new Label(label, UiType.Small, ink: Ink.Dim, width: width * 0.3f),
            new Custom(p => Choice(p, names, picked, width * 0.7f - UiMetrics.Space.Sm, pick)),
        };

    private static UiNode Choice(UiNode parent, IReadOnlyList<string> names, int picked, float width, Action<int> pick)
    {
        UiNode choice = parent.Choice(names, picked, width);
        choice.Entity.OnPicked(pick);
        return choice;
    }

    private static string[] Names<T>(IReadOnlyList<UiPreset<T>> presets)
    {
        var names = new string[presets.Count];
        for (int i = 0; i < names.Length; i++)
            names[i] = presets[i].Name;
        return names;
    }

    private void Pick(int index)
    {
        _picked = Math.Clamp(index, 0, UiThemeSlots.All.Count - 1);
        for (int i = 0; i < _rows.Count; i++)
            _rows[i].Chosen(i == _picked);
        UiThemeSlot slot = UiThemeSlots.All[_picked];
        _name.SetText($"{slot.Group.ToString().ToUpperInvariant()} · {slot.Name}");
        UiColorField.Show(_field.Entity, ToolLook.Colour(slot.Slot));
    }

    /// <summary>Each row's name, with a dot when its colour is set by hand.</summary>
    private void ShowMarks()
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            UiThemeSlot slot = UiThemeSlots.All[i];
            _rows[i].SetText(ToolLook.IsCustom(slot.Slot) ? $"{slot.Name}  •" : slot.Name);
        }
    }
}
