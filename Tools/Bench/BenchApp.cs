using System.Collections.Generic;
using System.Linq;
using Xanadu.Core.Theme;
using Xanadu.Host;
using Xanadu.Slang;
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
        _target = spec.Spine.Length > 0 ? LoadSpine(spec) : Stack(spec, page);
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
        string entry = string.Concat(spec.Spine.Select(module => $"use {module};\n"));
        string[] roots = [.. spec.Roots.Select(System.IO.Path.GetFullPath), Xanadu.Core.Storage.GamePaths.Full("Assets/Shaders/Spine")];
        Xanadu.Slang.Spine.SpinePlan plan = Renderer.Spine.LoadSources([("bench.xs", entry)], roots);
        return new SpineTarget(Renderer.Spine, plan, spec.Scene);
    }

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
