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
/// The shader tool's frame on the editor shell: the header (the stack's path, whether it is saved, the GPU's time, the
/// view switches, REVERT and SAVE), the tool strip, the explorer's panel on the left, the game in the centre, and the
/// code over its status bar on the right. The centre is the IDE's own Spine world's (<see cref="GameBarSystem"/>): it
/// lays out the look bar, the game's viewport and its transport there, and says where the host's own pictures go: the
/// game's (<see cref="Preview"/>, placed on the layer by the world's slot rather than by the shell) and the column under
/// it (<see cref="IdeArea"/> holds the world's part of the centre above it). The editor and the explorer build into the
/// slots it leaves.
/// </summary>
internal sealed class ShaderToolLayout
{
    private const float StatusHeight = 32, CodeWidth = 820, FooterHeight = 260;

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

    public Shell Shell { get; }
    public ModeSwitch ViewSwitch { get; }
    public UiNode Crumbs, Note, Save, Revert, RunClock, ExplorerButton, ResourcesButton, DataButton, PerfButton, OutputButton;
    public UiNode ExplorerSlot, ResourcesSlot, CodeSlot, BarSlot, SideSlot, DividerSlot, Preview, IdeArea, IdeCatch, InspectorSlot, FooterSlot, PerfSlot, OutputSlot;
    private ShaderViewMode _viewMode;

    public ShaderToolLayout(EntityStore entities, bool graph)
    {
        _viewMode = graph ? ShaderViewMode.Graph : ShaderViewMode.Code;
        ViewSwitch = new ModeSwitch(ViewOptions, selected: (int)_viewMode);
        UiNode ui = UiNode.Layer(entities, default, UiLayers.Base, null, UiStage.Full).Theme(UiThemes.Tools);
        ui.Add(Shell = new Shell(right: CodeWidth, footer: FooterHeight, leftLeast: WorkspaceExplorer.Least)
        {
            Page = true,
            Header = new Row(grow: 1, gap: UiMetrics.Space.Sm, cross: StackCrossAlignment.Center)
            {
                new Custom(p => Crumbs = p.Row().Cross(StackCrossAlignment.Center)),
                new Custom(p => Note = p.Text("", UiType.Small).DimText().Fit(), grow: 1),
                new Custom(p => RunClock = p.Text("00.00 / 4.17 ms (+00.00)", UiType.Small, align: TextAlign.Right).DimText()),
                ViewSwitch,
                new Custom(p => Tool(p, "PNG", ToolCommand.Shot,
                    "Save the preview's frame as a PNG in user://shader-shots, at the size it is drawn (Shift+F12; Ctrl+Shift+F12 for 3840 wide)")),
                new Custom(p => Tool(p, "DATA", ToolCommand.SaveData,
                    "Save every pool Buffer with a file (pool Buffer name[n] { type: T, rows: r, file: \"name\" }) as the GPU holds it now, to Assets/ShaderData/name.xsd; the plan fills them from there whenever it loads")),
                new Custom(p => Revert = Tool(p, "REVERT", ToolCommand.Revert, "Put the code back as the file has it")),
                new Custom(p => Save = Tool(p, "SAVE", ToolCommand.Save, "Write the code to the file (Ctrl+S)").Primary()),
                new Custom(p => Tool(p, "DOCS", ToolCommand.Docs, "The shader docs: the language, the library and the IDE, over everything (` toggles them)")),
                new Custom(p => p.Button("LOOK", UiType.Small).Secondary().With(UiCommand.Of(LookCommand.Toggle))
                    .Tooltip("The tools' look: interface and code themes, and any colour set by hand")),
            },
            Strip = new Column(gap: EditorShellMetrics.StripDockPad)
            {
                new Custom(p => ExplorerButton = Strip(p, "EX", ToolCommand.Explorer, "The explorer: every folder and stack").Chosen(true)),
                new Custom(p => ResourcesButton = Strip(p, "RS", ToolCommand.Resources,
                    "The resources: every list, value and image of the stack's plan, and its passes")),
                new Custom(p => DataButton = Strip(p, "DA", ToolCommand.Data,
                    "The DATA dock: live tables, plots and image viewer for watched GPU resources")),
                new Custom(p => PerfButton = Strip(p, "PF", ToolCommand.Perf,
                    "The PERF dock: per-pass GPU timings, 10 s lanes, invocations, pipeline stats and pinned compare")),
                new Custom(p => OutputButton = Strip(p, "OU", ToolCommand.Output,
                    "The OUTPUT dock: the last frame's print(…) lines from the stack's passes and shade, each opening its line")),
                new Custom(p => Strip(p, "BR", ToolCommand.Browse, "Browse every stack as a grid of live thumbnails")),
            },
            Left = new Column(grow: 1, stretch: true, cross: StackCrossAlignment.Stretch)
            {
                new Custom(p => ExplorerSlot = p.Column().Grow().Cross(StackCrossAlignment.Stretch)),
                new Custom(p => ResourcesSlot = p.Column().Grow().Cross(StackCrossAlignment.Stretch).Hidden()),
            },
            Centre = new Column(width: 0, grow: 1, stretch: true, cross: StackCrossAlignment.Stretch)
            {
                new Custom(p => IdeArea = p.Column().Height(0).With(new PointerAt()).Input()),
                new Column(grow: 1, stretch: true, gap: UiMetrics.Space.Sm, pad: UiMetrics.Space.Sm, cross: StackCrossAlignment.Stretch)
                {
                    new Custom(p => InspectorSlot = p.Column().Cross(StackCrossAlignment.Stretch)),
                    new Custom(p => SideSlot = p.Column().Grow()),
                },
            },
            Right = new Column(grow: 1, stretch: true, gap: UiMetrics.Space.Sm, pad: UiMetrics.Space.Sm, cross: StackCrossAlignment.Stretch)
            {
                new Custom(p => CodeSlot = p.Column().Grow()),
                new Custom(p => BarSlot = p.Column().Height(StatusHeight)),
                new Custom(p => DividerSlot = p.Column().Width(0).Hidden()),
            },
            Footer = new Column(grow: 1, stretch: true, cross: StackCrossAlignment.Stretch)
            {
                new Custom(p => FooterSlot = p.Column().Grow().Cross(StackCrossAlignment.Stretch)),
                new Custom(p => PerfSlot = p.Column().Grow().Cross(StackCrossAlignment.Stretch).Hidden()),
                new Custom(p => OutputSlot = p.Column().Grow().Cross(StackCrossAlignment.Stretch).Hidden()),
            },
        });
        // The game's picture: on the layer, where the IDE's world laid its viewport out (GameBarSystem places it).
        Preview = ui.Column().IgnoreLayout();
        // While a menu of the IDE's world is open, the pointer is the world's wherever it is: this takes it from what lies under.
        IdeCatch = UiNode.Layer(entities, default, UiLayers.ShaderIdeCatch, null, UiStage.Full)
            .Rect(new Color(0, 0, 0, 0)).Cover().With(new PointerAt()).Input().Hidden();
        ShowFooter(null);
    }

    /// <summary>
    /// Names the open stack: its folders dim, its own name plain. Made again for each stack, since a text box is
    /// measured from what it holds when made.
    /// </summary>
    public void ShowStack(string name)
    {
        UiLayout.DeleteChildren(Crumbs.Entity);
        int cut = name.LastIndexOf('/');
        if (cut > 0)
            Crumbs.Text(name[..cut].Replace("/", " / ") + " /", UiType.Label).DimText();
        Crumbs.Text(name[(cut + 1)..], UiType.Label);
    }

    /// <summary>Beside the name: unsaved edits in the warning colour, nothing once saved.</summary>
    public void ShowSaved(bool changed)
    {
        if (_saved == !changed)
            return;
        _saved = !changed;
        Note.SetText(changed ? "• unsaved" : "").TextColor(UiPaint.Role(UiPaint.Slot.Warn));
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

    /// <summary>Whether the footer shows <paramref name="panel"/> (DATA, PERF or OUTPUT).</summary>
    public bool Open(ToolCommand panel) => !UiLayout.IsHidden(Shell.FooterRegion) && !UiLayout.IsHidden(FooterPanel(panel).Slot);

    private (UiNode Slot, UiNode Button) FooterPanel(ToolCommand panel) => panel switch
    {
        ToolCommand.Perf => (PerfSlot, PerfButton),
        ToolCommand.Output => (OutputSlot, OutputButton),
        _ => (FooterSlot, DataButton),
    };

    /// <summary>Opens <paramref name="panel"/> (DATA, PERF or OUTPUT) in the footer, or folds it away when null or pressed again.</summary>
    public void ShowFooter(ToolCommand? panel, bool toggle = false)
    {
        bool open = panel is { } shown && !(toggle && Open(shown));
        Shell.FooterRegion.Hidden(!open);
        Shell.FooterSplit.Hidden(!open);
        foreach (ToolCommand each in (ToolCommand[])[ToolCommand.Data, ToolCommand.Perf, ToolCommand.Output])
        {
            (UiNode slot, UiNode button) = FooterPanel(each);
            slot.Hidden(!open || each != panel);
            button.Chosen(open && each == panel);
        }
    }

    /// <summary>
    /// A strip button's panel: shown in the left region, the other one hidden; its button pressed again while it
    /// shows folds the region away.
    /// </summary>
    public void ShowLeft(ToolCommand panel)
    {
        bool resources = panel == ToolCommand.Resources;
        bool fold = !UiLayout.IsHidden(Shell.LeftRegion) && !UiLayout.IsHidden(resources ? ResourcesSlot : ExplorerSlot);
        Shell.LeftRegion.Hidden(fold);
        Shell.LeftSplit.Hidden(fold);
        ExplorerSlot.Hidden(resources);
        ResourcesSlot.Hidden(!resources);
        ExplorerButton.Chosen(!fold && !resources);
        ResourcesButton.Chosen(!fold && resources);
    }

    private static UiNode Tool(UiNode parent, string label, ToolCommand command, string tip) =>
        parent.Button(label, UiType.Small).Secondary().Tooltip(tip).With(UiCommand.Of(command));

    private static UiNode Strip(UiNode parent, string label, ToolCommand command, string tip) =>
        parent.Button(label, UiType.Small).Size(EditorShellMetrics.StripButtonWidth, EditorShellMetrics.StripButtonHeight).Quiet().Tooltip(tip)
            .With(UiCommand.Of(command));
}
