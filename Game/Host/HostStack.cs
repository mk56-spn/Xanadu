using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host;

/// <summary>
/// The game exe running a Spine stack (<c>--stack=game/swarm/play</c>) over the whole frame: the same
/// <see cref="SpineStage"/>, plan, data files and input path as the Shader IDE's preview, with no IDE around it
/// (Docs/xslang/spine.md §12.8). A world that stops full says why and keeps its last frame.
/// </summary>
internal sealed class HostStack : HostApp
{
    // The game's files hooked in before the stack loads: its pools' shader data files (binds) come through Storage.
    static HostStack() => Xanadu.Storage.GameFiles.Install();

    private readonly SpineStage _stage;
    private readonly InputTape _tape = new();

    /// <summary>The page the world is shown under: where the pointer is over it comes from the UI.</summary>
    private readonly UiNode _page;
    private bool _told;

    public HostStack(HostOptions options) : base("Xanadu",
        new HostWindowOptions(options.WindowWidth, options.WindowHeight, options.ShotPath, options.ShotFrame))
    {
        string module = options.Stack!.Replace('\\', '/').Trim('/').Replace('/', '.');
        if (module.EndsWith(".xs", StringComparison.Ordinal))
            module = module[..^".xs".Length];
        SpinePlan plan = SpineModules.CompileWithImports([("stack.xs", $"use {module};\n")], GamePaths.Full("Assets/Shaders/Spine"));
        _page = UiNode.Layer(Entities, default, UiLayers.Base, stage: UiStage.Full).Page().With(new PointerAt()).Input();
        _stage = new SpineStage(Renderer, Canvas.RootHandle, $"stack {module}");
        _stage.Place(new Rect2(0f, 0f, Width, Height));
        _stage.Show(plan);
        Console.WriteLine($"Running stack {module}");
        if (options.Tape is { } tape)
            Console.WriteLine(_tape.Load(tape) ? $"Replaying {InputTape.PathOf(tape)}" : $"No tape {InputTape.PathOf(tape)}");
    }

    protected override void Tick(float delta, float time)
    {
        _stage.UseClock(time);
        PointerAt at = _page.Entity.GetComponent<PointerAt>();
        _stage.Play(Inputs, at.Fraction * new Vector2(Width, Height), keys: !TerminalOpen, buttons: at.Over);
        if (_stage.Fault is { } fault && !_told)
        {
            _told = true;
            Console.Error.WriteLine($"The stack stopped: {fault}");
        }
    }

    protected override void RenderOffscreen(CommandBuffer commands)
    {
        (Xanadu.Spine.SpineInputFrame input, float time, float dt) = _tape.Next(_stage.Live, _stage.Time, _stage.Dt);
        _stage.Run(commands, input, time, dt);
    }

    protected override void Shutdown() => _stage.Dispose();
}
