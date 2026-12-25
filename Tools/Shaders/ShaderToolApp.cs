using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Core.Rendering.Rhythm;
using Xanadu.Core.Theme;
using Xanadu.Host;
using Xanadu.Host.Tools;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Rendering;
using Xanadu.Screens.Settings;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>What the tool's own buttons ask.</summary>
internal enum ToolCommand { Explorer, Resources, Data, Perf, Output, Timeline, Browse, Code, Graph, Spirv, Triangles, Uv, Revert, Save, Pause, Step, RunFast, Reset, Replay, Tape, Rewind, BackFrame, Snap, Restore, PlayOpen, NodeBack, NodeOn, Fixture, Inspect, Undefined, Values, Cost, Docs, Shot, ShotLarge, Compare, Swap, SaveData, SizeFit, SizeFull, SizeHalf, SizeQuarter, EditScene, PlayScene, StopScene, SaveScene, WorldUndo, WorldRedo, WorldDelete, WorldDuplicate, Project, Search, Look }

/// <summary>
/// The shader IDE: the editor's shell (<see cref="Shell"/>) with the explorer of every folder and stack on the left
/// (<see cref="ExplorerSystem"/>, a tree on the IDE's world), the open stack's code in the centre (<see cref="ShaderCodeEditor"/>) and its
/// preview, values, clips and problems on the right. Every panel edge drags; the preview stays 16:9 in whatever width
/// its panel has. Edits (files added, renamed and removed too) stay in memory, kept per stack while others are
/// picked, until saved (Ctrl+S or SAVE) or put back (REVERT). The strip's BR opens every stack as live
/// thumbnails (<see cref="ShaderGrid"/>). The built-in docs drop over it all on the backtick (<see cref="ShaderDocs"/>).
/// <para>
/// Its parts are systems on the tool's entities (Docs/shader-ide-ecs.md): the stacks (<see cref="ShelfSystem"/>), the session editing the open one (<see cref="SessionSystem"/>,
/// <see cref="ChangesSystem"/>) and the buttons (<see cref="ToolbarSystem"/>). The app wires them to the host, which
/// runs the session's editor, preview, compile and chrome itself (<see cref="SessionSystems"/>), as it does the docs'.
/// </para>
/// </summary>
internal sealed class ShaderToolApp : HostApp
{
    // The game's shader globals, filled by the editor's stand-ins; declared before the shipped effects warm.
    static ShaderToolApp()
    {
        RhythmGlobals.Declare();
        PerfDock.EnableNative();
        SlangShaders.Prepare();
        ToolLook.Load("user://shader-ide/look.xlk", "Folio");
    }

    private readonly ShaderGrid _grid;
    private readonly JournalSystem? _journal;
    private readonly ShaderToolLayout _ui;
    private readonly ExplorerSystem _explorer;
    private readonly PlanSystem _plan;
    private readonly FooterSystem _footer;
    private readonly ShaderDocs _docs;
    private readonly ShelfSystem _shelf;
    private readonly ToolbarSystem _toolbar;
    private readonly IdeGame _game;
    private readonly IdeWorld _world;
    private readonly ManualSystem _manual;
    private readonly HostFileDialog _fileDialog;
    private readonly SongPlayback? _song = SongPlayback.Pick is { } pick ? SongPlayback.Start(pick) : null;

    /// <summary>Whether the TRIANGLES overlay starts on (<c>--triangles</c>).</summary>
    public static bool StartTriangles { get; set; }

    public ShaderToolApp(HostWindowOptions window, string? open, bool graph = false) : base("Xanadu Shaders", window)
    {
        EditorLibrary.Warm();
        DeviceRecoveryState? recovery = DeviceRecovery.Read();
        if (recovery is not null)
        {
            DeviceRecovery.Notice = recovery.Notice;
            DeviceRecovery.Problem = recovery.Problem;
            WorldRun.HoldOnLoad = recovery.HoldPaused;
            Console.WriteLine($"Device recovery: {recovery.Problem}");
        }
        Renderer.Pipelines.Warm(
            "Assets/Shaders/Editor/probe_lanes",
            "Assets/Shaders/Misc/ShaderBackground",
            "Assets/Shaders/Ui/window_icon");
        var toasts = new ToastSystem(Entities, new Vector2(Width, Height), HostPlatform.Visuals);
        if (recovery is not null)
            toasts.Show(recovery.Notice, 8f);
        _docs = new ShaderDocs(Entities);
        _grid = new ShaderGrid(UiNode.Layer(Entities, default, UiLayers.ShaderPicker, null, UiStage.Full).Theme(UiThemes.Tools));
        _ui = new ShaderToolLayout(Entities, graph);

        _game = new IdeGame(Renderer);
        _world = new IdeWorld(Renderer, Canvas.RootHandle, SessionSystem.StageZ + 1);
        _footer = new FooterSystem(Entities, Renderer, Canvas.RootHandle, SessionSystem.StageZ + 1, _ui, _world);
        _game.Requests = _world;
        _plan = new PlanSystem(Entities, _ui, _footer, _world);
        _explorer = new ExplorerSystem(Entities, _world);
        _fileDialog = new HostFileDialog(MainWindow);
        var session = new SessionSystem(Entities, _ui, Renderer, Canvas.RootHandle, toasts, _footer.Timings, _grid, _explorer.Entity, graph, StartTriangles, _game);
        _shelf = new ShelfSystem(Entities, _grid, _ui, _explorer.Entity, open);
        _toolbar = new ToolbarSystem(Entities, _ui, _grid, Inputs.Keyboard, () => TerminalOpen, _world);
        Entity places = Shelf.Places(Entities);
        _ = new ProjectSystem(Entities, _shelf.Found ? Shelf.PathOf(Shelf.Open(Entities)) : null);
        var search = new ShaderSearch(Entities, new QuickPick(Entities), new SearchPlaces(
            () => places.GetComponent<ShaderPlaces>().Value,
            path => Shelf.Stack(Entities, path) is { IsNull: false } stack ? Shelf.FilesOf(stack) : ShaderStacks.Store.Read(path),
            () => Session.Stack(Session.Of(Entities)) is { IsNull: false } stack ? Shelf.PathOf(stack) : null,
            path => places.EmitSignal(new OpenStack(path)),
            () => ToolActions.All(_toolbar.Press)), Inputs);
        _manual = new ManualSystem(Entities, _world, _ui, _footer.Timings, Inputs, Renderer, Canvas.RootHandle, SessionSystem.StageZ);
        _toolbar.Manual = _manual;
        var look = new LookSystem(Entities);
        Session.Of(Entities).AddSignalHandler<SearchEverywhere>(_ => search.Show("everything"));
        Session.Of(Entities).AddSignalHandler<ToggleLook>(_ => look.Toggle());
        var design = new DesignSystem(Entities, _world);
        var systems = new SystemRoot(Entities, "Shaders")
        {
            new StartingSystem(Entities, _world), toasts, _docs.System, new Xanadu.Ui.Systems.Groups.TimelineSystemGroup(Pointer, Pointer), look,
            _toolbar, _shelf, new ChangesSystem(Entities, _ui, _grid, Renderer), session, search,
            _plan, _footer, new RunStripSystem(Entities, _ui, _footer, _world), new GameBarSystem(Entities, _ui, _world, Inputs, new GameRequests(Entities, _toolbar, _fileDialog, _plan.Panels, _footer, design), _explorer, _manual, () => TerminalOpen), design, _manual, _explorer, new WorldTreeSystem(Entities, _world),
        };
        // Unseen runs leave the journal of unsaved edits alone.
        if (!window.Unseen)
            systems.Add(_journal = new JournalSystem(Entities, toasts, _grid));
        UseSystems(systems);
    }

    protected internal override string? Loading => _world.CompileProblem is { } problem ? $"the editor didn't compile: {problem}" : _world.Compiled ? null : "compiling the editor";

    protected override void BeforeSystems(float delta)
    {
        _docs.ReadKeys(Inputs.Keyboard, TerminalOpen);
        Session.Of(Entities).SetTag<Covered>(_docs.Blocks);
    }

    /// <summary>The IDE's own world's frame (<see cref="IdeWorld"/>), offscreen, after the sessions' previews.</summary>
    protected override void RenderOffscreen(MoonWorks.Graphics.CommandBuffer commands) 
    {
        _world.Render(commands);
        _manual.Render(commands);
    }

    protected override bool BurstFrame() => Session.Shown(Entities) is { IsNull: false } session && session.GetComponent<ShaderPreview>().View.Run?.Burst() == true;

    /// <summary>
    /// The GPU device was lost (a bad read or write from the running stack, a driver fault): keep the CPU-side edits
    /// in the journal and start a fresh copy of the tool on the stack that was running instead of taking the tool down.
    /// </summary>
    protected override bool OnDeviceLost(Exception error)
    {
        Entity session = Session.Of(Entities);
        string? stack = null;
        long frame = 0;
        if (!session.IsNull)
        {
            if (Session.Stack(session) is { IsNull: false } open)
                stack = Shelf.ShortName(open);
            if (session.TryGetComponent(out SessionEditor editor) && editor.Code is { } code)
                frame = code.View.Run?.Ran ?? 0;
        }
        if (!session.IsNull)
            session.EmitSignal(new SettleFiles());
        _journal?.Keep(force: true);
        return DeviceRecovery.Restart(stack, frame, error, DeviceRecovery.OwnArgs());
    }

    /// <summary>After the host ran the sessions: the grid's keys and the view mode.</summary>
    protected override void Tick(float delta, float time)
    {
        _fileDialog.Poll();
        var laps = TickLaps.Start();
        if (!UiLayout.Settled(_ui.CodeSlot) || !UiLayout.Settled(_ui.SideSlot))
            return;

        Entity session = Session.Of(Entities);
        ShaderCodeEditor? code = session.GetComponent<SessionEditor>().Code;
        bool docs = session.Tags.Has<Covered>();
        if (!docs && code is not null && ShaderGrid.TakeStartOpen())
            _grid.Show(true);
        if (_grid.Open && Inputs.Keyboard.IsPressed(MoonWorks.Input.KeyCode.Escape))
            _shelf.CloseGrid();
        if (code is null || docs)
            return;

        laps.Lap("shader tool: bar");
        _ui.ShowView(code.ShowsGraph ? ShaderViewMode.Graph : code.ShowsSpirv ? ShaderViewMode.Spirv : ShaderViewMode.Code);
    }

    protected override void Shutdown()
    {
        Session.Of(Entities).EmitSignal(new SettleFiles());
        _journal?.Keep();
        // Closed while its own code or the open stack's is still being built: those threads use the graphics device, so nothing is taken from under them.
        if (_world.Compiling || IdeAhead.GameCompiling || CompileSystem.Compiling(Session.Of(Entities)))
            DeviceRecovery.ExitNow(0);
        Session.Close(Session.Of(Entities));
        _game.Dispose();
        _world.Dispose();
        _manual.Dispose();
        _fileDialog.Dispose();
        _toolbar.Dispose();
        _shelf.Dispose();
        _footer.Dispose();
        _docs.System.Dispose();
        _song?.Dispose();
    }
}
