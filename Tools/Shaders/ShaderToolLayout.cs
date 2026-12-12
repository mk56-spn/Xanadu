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
/// The shader tool's frame on the editor shell: the header (the stack's path, whether it is saved, the run controls,
/// the view switches, REVERT and SAVE), the tool strip, the explorer's panel on the left, the game in the centre (the
/// viewport's bar of ways to look at it, the viewport at 16:9, the column under it), and the code over its status bar
/// on the right. The editor and the explorer build into the slots it leaves.
/// </summary>
internal sealed class ShaderToolLayout
{
    private const float StatusHeight = 32, CodeWidth = 820, FooterHeight = 260;

    /// <summary>The least the column under the viewport keeps (problems, values): the viewport stops growing there.</summary>
    private const float UnderLeast = 280;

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

    private static readonly ModeSwitchOption[] SizeOptions =
    [
        new("FIT", UiRole.Chosen, "Render the game at the viewport's own pixels", UiCommand.Of(ToolCommand.SizeFit)),
        new("1080", UiRole.Chosen, "Render the game at its full 1920x1080 and show it scaled into the viewport", UiCommand.Of(ToolCommand.SizeFull)),
        new("540", UiRole.Chosen, "Render the game at half size, 960x540, and show it scaled into the viewport", UiCommand.Of(ToolCommand.SizeHalf)),
        new("270", UiRole.Chosen, "Render the game at a quarter size, 480x270, and show it scaled into the viewport", UiCommand.Of(ToolCommand.SizeQuarter)),
    ];

    public Shell Shell { get; }
    public ModeSwitch SizeSwitch { get; } = new(SizeOptions);
    public ModeSwitch ViewSwitch { get; }
    public UiNode Crumbs, Note, Save, Revert, RunClock, CutWords, PauseButton, NodeBack, NodeOn, FixtureButton, TrianglesButton, UvButton, InspectButton, UndefinedButton, ValuesButton, CostButton, CompareButton, ExplorerButton, ResourcesButton, DataButton, PerfButton, OutputButton;
    public UiNode ExplorerSlot, ResourcesSlot, CodeSlot, BarSlot, SideSlot, DividerSlot, ViewBar, Preview, InspectorSlot, FooterSlot, PerfSlot, OutputSlot;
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
                new Custom(p => RunClock = p.Text("frame 000000 · 0000.00 s · 00.00 / 4.17 ms", UiType.Small, align: TextAlign.Right).DimText()),
                new Custom(p => FixtureButton = Tool(p, "FIXTURE xxxxxxxxxxxx", ToolCommand.Fixture,
                    "The fixture the stack runs from in place of its host (its fixture.slang): the next one, then none").Hidden()),
                new Custom(p => PauseButton = p.RunToggle(running: true).Secondary().With(UiCommand.Of(ToolCommand.Pause)).Tooltip(
                    "Stop the stack: nothing of it runs, its lists and images hold, and the preview keeps its last frame. Again to run on")),
                new Custom(p => CutWords = p.Text("after xxxxxxxxxx (00/000)", UiType.Small, align: TextAlign.Right).AccentText().Hidden()),
                new Custom(p => NodeBack = Tool(p, "◀ NODE", ToolCommand.NodeBack,
                    "Stop the paused frame one node earlier: everything as it stood after the pass before").Hidden()),
                new Custom(p => NodeOn = Tool(p, "NODE ▶", ToolCommand.NodeOn,
                    "Run the paused frame one node further: everything as it stood after the next pass").Hidden()),
                new Custom(p => Tool(p, "STEP", ToolCommand.Step, "Run the stack one frame (1/240 s of its clock, the game's frame), then hold; pauses it first if running")),
                new Custom(p => Tool(p, "RUN 10 s", ToolCommand.RunFast,
                    "Run the stack 2400 frames (10 s of its clock) as fast as the GPU goes, then hold: what its lists look like after a while")),
                new Custom(p => Tool(p, "RESET", ToolCommand.Reset,
                    "Start the stack again: its kept lists, histories and caches dropped and its clock at 0, as a new compile does, without compiling")),
                new Custom(p => Tool(p, "REPLAY", ToolCommand.Replay,
                    "Run a Spine world again from RESET on the input it had, frame for frame, then on yours: the same play against the code as it is now")),
                new Custom(p => Tool(p, "-1 s", ToolCommand.Rewind,
                    "Go back a second of a Spine world's run and hold there: the frame ring's snapshot before it, replayed up to it. Play goes on from there")),
                new Custom(p => Tool(p, "TAPE", ToolCommand.Tape,
                    "Save the input REPLAY would run on as a tape, named for the stack, in user://spine-tapes: --tape=name replays it in the IDE or the game exe")),
                new Custom(p => Tool(p, "SNAP", ToolCommand.Snap,
                    "Keep a Spine world as it stands: every entity, list and buffer, in GPU memory until the next SNAP")),
                new Custom(p => Tool(p, "BACK", ToolCommand.Restore,
                    "Put the world SNAP kept back, carried by name into code edited since; the values you set stay")),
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
            Centre = new Column(width: 0, grow: 1, stretch: true, gap: UiMetrics.Space.Sm, pad: UiMetrics.Space.Sm, cross: StackCrossAlignment.Stretch)
            {
                new Row(gap: UiMetrics.Space.Sm, main: StackMainAlignment.Center, cross: StackCrossAlignment.Center,
                    style: bar => ViewBar = bar)
                {
                    new Custom(p => TrianglesButton = Tool(p, "TRIANGLES", ToolCommand.Triangles,
                        "Outline every triangle of the preview's mesh, where the vertex stage put it (not for pools yet)")),
                    new Custom(p => UvButton = Tool(p, "UV", ToolCommand.Uv,
                        "Lines where uv is 0 (solid) and 1 (dashed): red for u, green for v, after the vertex stage (not for pools yet)")),
                    new Custom(p => InspectButton = Tool(p, "INSPECT", ToolCommand.Inspect,
                        "Press a pixel of the preview to see every value the open file works out there, at the end of its line (stacks with a graph)")),
                    new Custom(p => UndefinedButton = Tool(p, "UB", ToolCommand.Undefined,
                        "Check the open file's risky calls (sqrt or log of a negative, pow of a negative base, clamp with min above max…) on every pixel and thread: the preview turns magenta where one went wrong, the rest grey, and each is a problem on its line")),
                    new Custom(p => ValuesButton = Tool(p, "VALUE", ToolCommand.Values,
                        "Show what the caret's line sets (a declaration or assignment, in any function) on every pixel, against the range the frame saw: a number from dark blue (low) to yellow (high), a vector as red, green and blue; grey where the line didn't run, magenta for NaN or infinity. Move the caret to show another")),
                    new Custom(p => CostButton = Tool(p, "COST", ToolCommand.Cost,
                        "Show what every pixel of the open file's pixel functions costs, in the GPU's own clock cycles: on a log scale from the frame's cheapest (black) to its dearest (pale yellow); the range at each function's name")),
                    new Custom(p => CompareButton = Tool(p, "COMPARE", ToolCommand.Compare,
                        "Run the stack as last saved beside the edited one, on the same clock and pointer: saved left of the line, edited right; drag the line (Ctrl+Alt+D; with Shift, swap the sides)")),
                    SizeSwitch,
                },
                new Custom(p => Preview = p.Row().Main(StackMainAlignment.Center).Column().Height(PreviewHeight(CodeWidth))),
                new Custom(p => InspectorSlot = p.Column().Cross(StackCrossAlignment.Stretch)),
                new Custom(p => SideSlot = p.Column().Grow()),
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

    /// <summary>The preview's height for a panel <paramref name="width"/> wide, less its padding: 16:9.</summary>
    private static float PreviewHeight(float width) => MathF.Round((width - UiMetrics.Space.Sm * 2) * 9f / 16f);

    /// <summary>
    /// The viewport as big as the centre lets it be at 16:9: the centre's width less its padding, unless that would
    /// leave the column under it less than <see cref="UnderLeast"/>; then as tall as that allows, centred.
    /// </summary>
    public void FitPreview(Vector2 centre)
    {
        float pad = UiMetrics.Space.Sm;
        float tallest = centre.Y - pad * 4 - UiLayout.Box(ViewBar).Size.Y - UnderLeast;
        float height = MathF.Max(0, MathF.Min(PreviewHeight(centre.X), tallest));
        Preview.Width(MathF.Round(height * 16f / 9f)).Height(height);
    }
}
