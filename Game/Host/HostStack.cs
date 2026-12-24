using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host;

/// <summary>
/// The game exe: a Spine stack, the launcher unless <c>--stack=</c> names another (<c>learn/widgets</c>, or its path),
/// over the whole frame: the same <see cref="SpineStage"/>, plan, data files and input path as the Shader IDE's
/// preview, with no IDE around it (Docs/xslang/spine.md §12.8). A world that stops full says why and keeps its last
/// frame.
/// </summary>
internal sealed class HostStack : HostApp
{
    // The game's files hooked in before the stack loads: its pools' shader data files (binds) come through Storage.
    static HostStack() => Xanadu.Storage.GameFiles.Install();

    private readonly SpineStage _stage;
    private readonly InputTape _tape = new();

    /// <summary>The page the world is shown under: where the pointer is over it comes from the UI.</summary>
    private readonly UiNode _page;
    private bool _faultReported;

    public HostStack(HostOptions options) : base("Xanadu",
        new HostWindowOptions(options.WindowWidth, options.WindowHeight, options.ShotPath, options.ShotFrame))
    {
        string module = HostStacks.ModuleOf(options.Stack);
        SpinePlan plan = HostStacks.Compile(options.Stack);
        _page = UiNode.Layer(Entities, default, UiLayers.Base, stage: UiStage.Full).Page().With(new PointerAt()).Input();
        _stage = new SpineStage(Renderer, Canvas.RootHandle, $"stack {module}") { Watched = true, Timed = true, SaveFolder = module };
        _stage.Place(new Rect2(0f, 0f, Width, Height));
        _stage.Show(plan);
        Console.WriteLine($"Running stack {module}");
        if (options.Tape is { } tape)
            Console.WriteLine(_tape.Load(tape) ? $"Replaying {InputTape.PathOf(tape)}" : $"No tape {InputTape.PathOf(tape)}");
    }

    protected override void Tick(float delta, float time)
    {
        _stage.UpdateHost();
        _stage.UseClock(time);
        PointerAt at = _page.Entity.GetComponent<PointerAt>();
        _stage.Play(Inputs, at.Fraction * new Vector2(Width, Height), keys: !TerminalOpen, buttons: at.Over);
        if (_stage.Fault is { } fault && !_faultReported)
        {
            _faultReported = true;
            Console.Error.WriteLine($"The stack stopped: {fault}");
        }
    }

    protected override void RenderOffscreen(CommandBuffer commands) => _stage.Run(commands, _tape.Next(_stage.LiveFrame()));

    protected override void Shutdown() => _stage.Dispose();
}
