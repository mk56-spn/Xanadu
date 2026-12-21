using System.Collections.Generic;
using System.Linq;
using MoonWorks.Graphics;
using Xanadu.Core.Theme;
using Xanadu.Host;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems.Canvas;
using static Xanadu.Core.Theme.UiMetrics;

namespace Xanadu.Bench;

/// <summary>
/// The stack on one item of the stage, swept by <see cref="BenchRun"/>; when the run is done it writes the results to
/// the out folder, saves the last frame there and quits. The window stays hidden.
/// </summary>
internal sealed class BenchApp : HostApp
{
    private const float CompileSeconds = 180;

    private readonly BenchSpec _spec;
    private readonly string _folder;
    private readonly BenchRun _run;
    private readonly IBenchTarget _target;
    private readonly StageTarget? _stage;
    private readonly Label _status;
    private float _waited;
    private bool _finished;

    public BenchApp(BenchSpec spec, string folder) : base("Xanadu Bench", Hidden(folder))
    {
        _spec = spec;
        _folder = folder;
        UiNode page = UiNode.Layer(Entities, default, UiLayers.Base, stage: UiStage.Full).Page()
            .Pad(Space.Xxl).Gap(Space.Md).Backing();
        page.Add(
            new Label(spec.Title ?? spec.Name, UiType.Heading, ink: Ink.Accent),
            (_status = new Label("", UiType.Body, ink: Ink.Dim, fit: true, width: spec.Size[0])));
        _target = spec.Spine.Length > 0 ? LoadSpine(spec) : spec.Stack.Length > 0 ? _stage = LoadStage(spec) : Stack(spec, page);
        _run = new BenchRun(spec, _target);
        _run.Prime();
    }

    private static MaterialTarget Stack(BenchSpec spec, UiNode page)
    {
        if (!System.IO.Directory.Exists(Xanadu.Core.Storage.GamePaths.Full(spec.Shader)))
            throw new BenchSpecException($"no stack at {spec.Shader}");
        var material = new CanvasMaterial(spec.Shader);
        page.Add(new DeferredRect(material, spec.Size[0], spec.Size[1]));
        return new MaterialTarget(material, spec.Shader);
    }

    /// <summary>The plan in place of the host's engine world: it runs every frame and draws over the stage.</summary>
    private SpineTarget LoadSpine(BenchSpec spec)
    {
        string[] roots = [.. spec.Roots.Select(System.IO.Path.GetFullPath), Xanadu.Core.Storage.GamePaths.Full("Assets/Shaders/Spine")];
        SpinePlan plan = Xanadu.Slang.Spine.SpineBackend.CompileFrames(SpineModules.ResolveImports(spec.Spine.Select(module => Entry(module, roots)), roots));
        Renderer.Spine.Load(plan);
        return new SpineTarget(Renderer.Spine, plan, spec.Scene);
    }

    /// <summary>A module's file, from the first root that has it.</summary>
    private static (string Label, string Text) Entry(string module, string[] roots)
    {
        string name = module.Replace('.', '/') + ".xs";
        string path = roots.Select(root => System.IO.Path.Combine(root, name)).FirstOrDefault(System.IO.File.Exists)
            ?? throw new BenchSpecException($"no module {module} in {string.Join(", ", roots)}");
        return (name, System.IO.File.ReadAllText(path));
    }

    /// <summary>The world on the game's stage, over the whole frame.</summary>
    private StageTarget LoadStage(BenchSpec spec)
    {
        var stage = new SpineStage(Renderer, Canvas.RootHandle, $"stack {HostStacks.ModuleOf(spec.Stack)}");
        stage.Place(new Rect2(0f, 0f, Width, Height));
        SpinePlan plan = HostStacks.Compile(spec.Stack);
        stage.Show(plan);
        return new StageTarget(stage, plan);
    }

    protected override void RenderOffscreen(CommandBuffer commands) => _stage?.Run(commands);

    protected override void Shutdown() => _stage?.Dispose();

    /// <summary>The design-size window, hidden: a shot is due, so the host never shows it (the last frame is saved at the end).</summary>
    private static HostWindowOptions Hidden(string folder) =>
        new((uint)UiStage.Design1080.X, (uint)UiStage.Design1080.Y, System.IO.Path.Combine(folder, "last.png"), int.MaxValue);

    protected override void Tick(float delta, float time)
    {
        if (_finished)
            return;
        _target.Frame();
        if (_target is SpineTarget spine)
            spine.Play(Inputs);
        _stage?.Play(Inputs, time);
        bool running = _run.Step();
        _status.Node.SetText(_run.Status);
        if (!running && !_run.Done && (_waited += delta) > CompileSeconds)
        {
            Console.Error.WriteLine($"bench: {_spec.Name} never reported its laps in {CompileSeconds} s (did it compile? is it drawn?)");
            Environment.ExitCode = 1;
            Finish();
            return;
        }

        if (!_run.Done)
            return;
        IReadOnlyList<string> entries = AutoLaps.Entries(_target.Stack);
        if (entries.Count == 0 && AutoLaps.Stacks.FirstOrDefault(name => name.Contains(_target.Stack, StringComparison.Ordinal)) is { } named)
            entries = AutoLaps.Entries(named);
        BenchResults.Write(_spec, _run, entries, _folder);
        Console.WriteLine($"entries: {string.Join(", ", entries)}");
        Console.WriteLine($"chart: dotnet run --project Tools/Graph -- {System.IO.Path.Combine(_folder, "graph.json")} --shot={System.IO.Path.Combine(_folder, "graph.png")}");
        Finish();
    }

    private void Finish()
    {
        _finished = true;
        RequestShot(System.IO.Path.Combine(_folder, "last.png"));
    }
}
