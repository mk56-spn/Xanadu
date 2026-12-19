using System.Collections.Generic;
using System.Numerics;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Screens.Settings;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;

namespace Xanadu.Tools.Shaders;

/// <summary>The three mutually-exclusive centre views in the shader IDE header.</summary>
internal enum ShaderViewMode { Code, Graph, Spirv }

/// <summary>
/// The shader tool's frame: the header (the stack's path, whether it is saved, the GPU's time, the view switches, REVERT
/// and SAVE) over a body that is the IDE's own Spine world's (<see cref="IdeArea"/>, <see cref="GameBarSystem"/>): its
/// dock lays every panel out as a tab (Assets/Shaders/Spine/ide/layout.xs) and says where the panels the host still
/// draws go. Each of those is a node on the layer outside the shell's layout, boxed where the world laid its slot out and
/// hidden while its tab isn't in front: the game's picture (<see cref="Preview"/>), the resources, the code
/// over its status bar, the inspector over the problems and values, and the DATA, PERF and OUTPUT docks.
/// </summary>
internal sealed class ShaderToolLayout
{
    private const float StatusHeight = 28;
    private const float HeaderButtonHeight = 28;

    private static readonly ModeSwitchOption[] ViewOptions =
    [
        new("CODE", UiRole.Chosen, "Edit the stack's Slang source code", UiCommand.Of(ToolCommand.Code)),
        new("GRAPH", Palette.Warning,
            "Show the stack's render graph where the code is: its passes in order, the data they share, and who reads and writes what",
            UiCommand.Of(ToolCommand.Graph)),
        new("SPIR-V", Palette.Violet,
            "Open what the stack compiled into: every stage's SPIR-V, disassembled, in a read-only tab that follows each good compile",
            UiCommand.Of(ToolCommand.Spirv)),
    ];

    /// <summary>Each IDE slot's node (<see cref="IdeSlot"/>), placed by <see cref="GameBarSystem"/>.</summary>
    private readonly UiNode?[] _slots = new UiNode?[IdeSlot.Count];

    public Shell Shell { get; }
    public ModeSwitch ViewSwitch { get; }
    public UiNode Crumbs, Note, Save, Revert, RunClock;
    public UiNode ResourcesSlot, CodeSlot, BarSlot, SideSlot, DividerSlot, Preview, IdeArea, IdeCatch, InspectorSlot, FooterSlot, PerfSlot, OutputSlot;
    private UiNode _stackActions, _browse, _projectDivider;
    private ShaderViewMode _viewMode;
    private bool? _picking;

    public ShaderToolLayout(EntityStore entities, bool graph)
    {
        _viewMode = graph ? ShaderViewMode.Graph : ShaderViewMode.Code;
        ViewSwitch = new ModeSwitch(ViewOptions, selected: (int)_viewMode, height: 24, quiet: true);
        UiNode ui = UiNode.Layer(entities, default, UiLayers.Base, null, UiStage.Full).Theme(UiThemes.Tools);
        ui.Add(Shell = new Shell
        {
            Page = true,
            Header = new Row(grow: 1, gap: UiMetrics.Space.Sm, cross: StackCrossAlignment.Center)
            {
                new Custom(p => Tool(p, "PROJECT", ToolCommand.Project, "Open another project: a top-level package, the packages under it and the ones it uses")
                    .Border(UiRole.EdgeSubtle, 1)),
                new Custom(p => _projectDivider = Divider(p)),
                new Custom(p => Crumbs = p.Row().Gap(0).Cross(StackCrossAlignment.Center)),
                new Custom(p => Note = p.Text("", UiType.Small).DimText().Fit(), grow: 1),
                new Custom(p =>
                {
                    _stackActions = p.Row().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center);
                    UiNode clockPill = _stackActions.Row().Fill(UiRole.Inset).Border(UiRole.EdgeSubtle, 1)
                        .Pad(UiMetrics.Space.Xs).Height(HeaderButtonHeight).Cross(StackCrossAlignment.Center);
                    RunClock = clockPill.Text("00.00 / 4.17 ms", UiType.Caption, align: TextAlign.Right).DimText();
                    Divider(_stackActions);
                    UiNode viewBox = _stackActions.Row().Fill(UiRole.Inset).Border(UiRole.EdgeSubtle, 1)
                        .Pad(2).Cross(StackCrossAlignment.Center);
                    viewBox.Add(ViewSwitch);
                    Divider(_stackActions);
                    Tool(_stackActions, "PNG", ToolCommand.Shot,
                        "Save the preview's frame as a PNG in user://shader-shots, at the size it is drawn (Shift+F12; Ctrl+Shift+F12 for 3840 wide)");
                    Tool(_stackActions, "DATA", ToolCommand.SaveData,
                        "Save every pool Buffer with a file (pool Buffer name[n] { type: T, rows: r, file: \"name\" }) as the GPU holds it now, to Assets/ShaderData/name.xsd; the plan fills them from there whenever it loads");
                    Divider(_stackActions);
                    Revert = Tool(_stackActions, "REVERT", ToolCommand.Revert, "Put the code back as the file has it");
                    Save = _stackActions.Button("SAVE", UiType.Small).Height(HeaderButtonHeight).Secondary()
                        .Tooltip("Write the code to the file (Ctrl+S)").With(UiCommand.Of(ToolCommand.Save));
                    Divider(_stackActions);
                    return _stackActions;
                }),
                new Custom(p => _browse = Tool(p, "BROWSE", ToolCommand.Browse, "Browse every stack as a grid of live thumbnails")),
                new Custom(p => Tool(p, "DOCS", ToolCommand.Docs, "The shader docs: the language, the library and the IDE, over everything (` toggles them)")),
                new Custom(p => p.Button("LOOK", UiType.Small).Height(HeaderButtonHeight).Flat().With(UiCommand.Of(LookCommand.Toggle))
                    .Tooltip("The tools' look: interface and code themes, and any colour set by hand")),
            },
            Centre = new Custom(p => IdeArea = p.Column().With(new PointerAt()).Input()),
        });
        Shell.HeaderRegion.Solid();
        _slots[IdeSlot.Viewport] = Preview = Floating(ui);
        _slots[IdeSlot.Resources] = ResourcesSlot = Floating(ui).Solid();
        UiNode code = Floating(ui).Solid();
        _slots[IdeSlot.Code] = code;
        CodeSlot = code.Column().Grow().Cross(StackCrossAlignment.Stretch);
        code.Rect(UiRole.EdgeSubtle, size: new Vector2(0, 1)).Stretch();
        BarSlot = code.Column().Height(StatusHeight).Cross(StackCrossAlignment.Stretch);
        DividerSlot = code.Column().Width(0).Hidden();
        UiNode inspect = Floating(ui).Solid();
        _slots[IdeSlot.Inspect] = inspect;
        InspectorSlot = inspect.Column().Cross(StackCrossAlignment.Stretch);
        SideSlot = inspect.Column().Grow().Cross(StackCrossAlignment.Stretch);
        _slots[IdeSlot.Data] = FooterSlot = Floating(ui).Solid();
        _slots[IdeSlot.Perf] = PerfSlot = Floating(ui).Solid();
        _slots[IdeSlot.Output] = OutputSlot = Floating(ui).Solid();
        // While the IDE's world holds the pointer (a menu, a drag), it is the world's wherever it is: this takes it from what lies under.
        IdeCatch = UiNode.Layer(entities, default, UiLayers.ShaderIdeCatch, null, UiStage.Full)
            .Rect(new Color(0, 0, 0, 0)).Cover().With(new PointerAt()).Input().Hidden();
    }

    /// <summary>A panel of the host's on the layer, out of the shell's layout: hidden until the world places its slot.</summary>
    private static UiNode Floating(UiNode layer) =>
        layer.Column().IgnoreLayout().Cross(StackCrossAlignment.Stretch).Clip().Hidden();

    /// <summary>Slot <paramref name="slot"/>'s node (<see cref="IdeSlot"/>).</summary>
    public UiNode? Slot(int slot) => _slots[slot];

    /// <summary>The panels the host asked to bring forward, for the world (<see cref="GameBarSystem"/> passes them on).</summary>
    public Queue<int> Shows { get; } = new();

    /// <summary>Hides stack-only header controls while waiting for the user to pick a project.</summary>
    public void SetPicking(bool picking)
    {
        if (_picking == picking)
            return;
        _picking = picking;
        _projectDivider.Hidden(picking);
        _stackActions.Hidden(picking);
        _browse.Hidden(picking);
        Crumbs.Hidden(picking);
        if (picking)
            Note.SetText("");
    }

    /// <summary>
    /// Names the open stack: its folders dim, its own name crisp. Made again for each stack, since a text box is
    /// measured from what it holds when made.
    /// </summary>
    public void ShowStack(string name)
    {
        UiLayout.DeleteChildren(Crumbs.Entity);
        int cut = name.LastIndexOf('/');
        if (cut > 0)
        {
            string prefix = name[..cut].Replace("/", " / ") + " /";
            Crumbs.Text(prefix, UiType.Body).DimText().Width(MathF.Ceiling(UiTextMetrics.Width(prefix, UiType.Body)) + UiNode.TextInset);
        }
        Crumbs.Text(name[(cut + 1)..], UiType.Body, UiRole.TextBright);
    }

    /// <summary>Beside the name: unsaved edits in the warning colour, nothing once saved; SAVE stands out in the accent only while unsaved.</summary>
    public void ShowSaved(bool changed)
    {
        if (_saved == !changed)
            return;
        _saved = !changed;
        Note.SetText(changed ? "• unsaved" : "").TextColor(UiPaint.Role(UiPaint.Slot.Warn));
        _ = changed ? Save.Accented() : Save.Secondary();
    }

    /// <summary>Beside the name: what the disk refused, until the saved state next changes.</summary>
    public void ShowRefusal(string words)
    {
        _saved = null;
        Note.SetText(words).BadText();
    }

    private bool? _saved;

    /// <summary>Lights the active centre view on the 3-way CODE / GRAPH / SPIR-V switch.</summary>
    public void ShowView(ShaderViewMode mode)
    {
        if (_viewMode == mode)
            return;
        _viewMode = mode;
        ViewSwitch.Select((int)mode);
    }

    /// <summary>Whether <paramref name="panel"/> (a panel's command: EXPLORER, RESOURCES, DATA, PERF or OUTPUT) is in front.</summary>
    public bool Open(ToolCommand panel) => _slots[SlotOf(panel)] is { } slot && !UiLayout.IsHidden(slot);

    /// <summary>Asks the world to bring <paramref name="panel"/>'s tab forward.</summary>
    public void Show(ToolCommand panel) => Shows.Enqueue(SlotOf(panel));

    private static int SlotOf(ToolCommand panel) => panel switch
    {
        ToolCommand.Explorer => IdeSlot.Explorer,
        ToolCommand.Resources => IdeSlot.Resources,
        ToolCommand.Perf => IdeSlot.Perf,
        ToolCommand.Output => IdeSlot.Output,
        _ => IdeSlot.Data,
    };

    private static UiNode Tool(UiNode parent, string label, ToolCommand command, string tip) =>
        parent.Button(label, UiType.Small).Height(HeaderButtonHeight).Flat().Tooltip(tip).With(UiCommand.Of(command));

    private static UiNode Divider(UiNode parent) =>
        parent.Rect(UiRole.EdgeSubtle, size: new Vector2(1, 18));
}
