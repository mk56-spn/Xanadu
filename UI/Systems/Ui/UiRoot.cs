using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Groups;
using Xanadu.Ui.Systems.Input;
using Xanadu.Ui.Systems.Rendering;
using Xanadu.Ui.Terminal;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// The UI's own root, owned by the host, not by the app. Each frame:
/// <list type="number">
/// <item>Input: pointer, focus, buttons, fields and text editors, hit-tested against the layout on screen.</item>
/// <item>App: the app's own root (<see cref="Run"/>), reacting to this frame's clicks.</item>
/// <item>Layout: what the UI and the app made or moved this frame is laid out.</item>
/// <item>Draw.</item>
/// <item>Overlays: F1 frame rate, F3 ECS and systems, F4 UI tree, last so they see everything; then the Ctrl+` terminal.</item>
/// </list>
/// The app's root runs on the same store; its systems are its own business.
/// </summary>
public sealed class UiRoot : SystemRoot, IDisposable
{
    private readonly AppStep _app = new();
    private readonly DebugSystemGroup? _overlays;
    private readonly VisualItemRelease _visuals;
    private readonly UiCanvasMount _mount;
    private readonly Handle _parentCanvas;

    public UiRoot(
        EntityStore entities,
        Handle parentCanvas,
        IPointerInputSource pointer,
        Vector2 screen,
        IKeyboardState? keyboard = null,
        IWheelSource? wheel = null,
        IVisualItemFactory? visuals = null,
        bool tooltips = true,
        bool overlays = true,
        TerminalCommands? terminal = null) : base(entities, "Ui")
    {
        // Deleted UI (F1 and F4 rebuild theirs each time they open) has to take its canvas items with it.
        _visuals = new VisualItemRelease(entities);
        Canvas = HostPlatform.NewCanvas();

        var input = new SystemGroup("UiInput")
        {
            new UiInteractionSystemGroup(
            entities,
            pointer,
            new ScrollSystem(pointer, wheel),
            keyboard,
            visuals,
            screen,
            tooltips: tooltips),
            new TextEditorInputSystem(pointer, keyboard ?? HostPlatform.Keyboard),
            new BoardInputSystem(pointer, keyboard ?? HostPlatform.Keyboard, wheel)
        };
        Add(input);

        Add(_app);
        if (overlays)
        {
            _overlays = new DebugSystemGroup(
                HostPlatform.NewCanvas(),
                parentCanvas,
                new KeyOverlayToggleSource(DebugKeys.Ecs, keyboard),
                entities,
                this,
                HostPlatform.Fps,
                new KeyOverlayPageSource(),
                keyboard,
                pointer);
            Add(_overlays);
        }

        if (HostPlatform.BackgroundWork is { } work)
            Add(new BackgroundWorkBarSystem(entities, work));

        if (terminal is not null)
        {
            Terminal = new TerminalSystem(entities, terminal, keyboard);
            Add(Terminal);
        }

        Add(new InitializationSystemGroup());
        _parentCanvas = parentCanvas;
        _mount = new UiCanvasMount(entities);
        CanvasServer.Current.Mount(parentCanvas, _mount);

        var draw = new SystemGroup("UiDraw")
        {
            new PresentationSystemGroup(Canvas),
            new TextEditorDrawSystem(Canvas),
            new BoardDrawSystem(Canvas)
        };
        Add(draw);
    }

    /// <summary>The canvas the UI draws with, for app systems that draw alongside it.</summary>
    public IRectCanvas Canvas { get; }

    /// <summary>The text terminal (Ctrl+`), when the host gave the UI its commands; it runs last, over everything.</summary>
    public TerminalSystem? Terminal { get; }

    /// <summary>The app's root, stepped between UI input and layout; null runs the UI alone.</summary>
    public SystemRoot? App => _app.Root;

    /// <summary>Hands the app's root to the UI's frame. The app keeps owning it.</summary>
    public void Run(SystemRoot? app) => _app.Root = app;

    public void Dispose()
    {
        _overlays?.Dispose();
        CanvasServer.Current.Unmount(_parentCanvas, _mount);
        _visuals.Dispose();
    }
}

/// <summary>Steps an app's own root from inside the UI's frame, so the two run in one order.</summary>
public sealed class AppStep : BaseSystem
{
    public SystemRoot? Root { get; set; }

    public override string Name => Root?.Name ?? "App";

    protected override void OnUpdateGroup() => Root?.Update(Tick);

    /// <summary>A system's children for tools that walk the tree (F3, the autopsy): a group's, or the root an <see cref="AppStep"/> runs.</summary>
    public static System.Collections.Generic.IEnumerable<BaseSystem> Children(BaseSystem system) => system switch
    {
        AppStep { Root: { } root } => root.ChildSystems,
        SystemGroup group => group.ChildSystems,
        _ => [],
    };

    /// <summary>Turns per-system timing on for a group, everything under it, and any app root it steps.</summary>
    public static void MonitorAll(BaseSystem system)
    {
        if (system is SystemGroup group)
            group.SetMonitorPerf(true);
        if (system is AppStep { Root: { } root })
            root.SetMonitorPerf(true);
        foreach (BaseSystem child in Children(system))
            MonitorAll(child);
    }
}
