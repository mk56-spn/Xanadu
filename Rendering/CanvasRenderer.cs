using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Rendering.Frame;
using Xanadu.Rendering.Gpu;
using Xanadu.Rendering.Kept;
using Xanadu.Rendering.Passes;
using Xanadu.Spine;
using Xanadu.Rendering.Text;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Input;
using EntityStore = Friflo.Engine.ECS.EntityStore;
using MwColor = MoonWorks.Graphics.Color;
using Xanadu.Spine.Device;

namespace Xanadu.Rendering;

/// <summary>
/// Draws a <see cref="CanvasTree"/> (Docs/host.md §5.3). Each frame it walks
/// the tree in order and turns every visible item's primitives into GPU
/// records in pixels; the canvas stack's draws pull them by copy and shape them in
/// the fragment stage (Assets/Shaders/Engine/canvas/draws.slang), so plain content is a handful of
/// draws however much there is.
/// </summary>
/// <remarks>
/// Order is depth: each primitive gets the depth of its place in the frame.
/// Plain opaque rects (square, solid, whole-pixel) go first in a pre-pass,
/// front to back with depth writes, so anything they cover is rejected before
/// it shades; everything else follows in order with the depth test on.
/// Items with a material keep the effect path: their primitives are cut into
/// canvas vertices for the effect's own pipeline. Effects and particles test
/// their place's depth too; only an effect that moves its own vertices
/// (a deform) can't, so once one has drawn, no later rect may join the pre-pass.
/// <para>
/// The frame runs as passes over one <see cref="CanvasFrame"/>: collect
/// (<see cref="CanvasCollect"/>, then the materials' views, <see cref="MaterialViews"/>), build (<see cref="StepBuilder"/>), upload, the
/// canvas stack (<see cref="CanvasStack"/>: the pool, instances and resident trees placed on the GPU), grids, globals, graph preludes (<see cref="GraphRunner"/>),
/// particles, then each job's draw (<see cref="DrawPass"/>); the views' preludes run and their jobs draw before the rest. What is kept between frames
/// lives in one entity store: materials, kept meshes, resident trees and globals.
/// </para>
/// </remarks>
internal sealed class CanvasRenderer : IDisposable
{
    /// <summary>The MSAA sample count asked for; drops to what the GPU can do.</summary>
    public const SampleCount WantedSamples = FrameTargets.WantedSamples;

    private readonly GraphicsDevice _device;
    private readonly CanvasTree _tree;
    private SpineFontStrip? _spineFont;
    private readonly CanvasFrame _frame = new();
    private readonly List<(CanvasItem Root, Texture Target)> _offscreen = [];

    /// <summary>The post list's items, one full-screen rect each, by the material it shows, in order.</summary>
    private readonly List<(CanvasMaterial Material, CanvasItem Item)> _post = [];

    /// <summary>The GPU state the renderer keeps between frames, one entity per thing kept (materials, meshes, trees, globals).</summary>
    private readonly EntityStore _cache = new();

    private readonly FrameTargets _targets;
    private readonly PrimitivePool _pool;
    private readonly PlacedPrimitives _placed;
    private readonly GpuArray<CanvasVertex> _vertices;
    private readonly GlobalBindings _globals;
    private readonly KeptMeshes _keptMeshes;
    private readonly ResidentTrees _residents;
    private readonly SpineUi _spineUi;

    /// <summary>The rows the host's world draws with their material's look, and the materials still waiting for one.</summary>
    internal SpineLooks Looks => _spineUi.Looks;

    /// <summary>The themes' paints, which every recorded role resolves against in the canvas stack's expand; made again on a restyle.</summary>
    private static Vector4[] _paints = UiPaint.Table();
    private static int _paintsVersion = UiThemes.Version;
    private readonly CanvasCollect _collect;
    private readonly StepBuilder _builder;
    private readonly MaterialViews _views;
    private readonly GraphRunner _graphs;
    private readonly FinishedFrames _finished;
    private readonly CanvasStack _canvas;
    private readonly DrawPass _draw;

    private float _lastTime = float.NaN;

    /// <param name="spineRoot">The Spine modules' folder: the host's one GPU world boots from it (null boots none).</param>
    public CanvasRenderer(GraphicsDevice device, CanvasTree tree, TextureFormat format, uint width, uint height, string? spineRoot = null)
    {
        _device = device;
        _tree = tree;
        _targets = new FrameTargets(device, format, width, height);
        Pipelines = new CanvasPipelines(device, format) { DepthFormat = _targets.DepthFormat, MainSamples = _targets.Samples };
        // Start warming the canvas stack immediately so it builds in parallel with Spine.Boot, fonts, and exe construction.
        Pipelines.WarmShipped(all: false);
        Particles = new CanvasParticles(tree);
        _pool = new PrimitivePool();
        _placed = new PlacedPrimitives();
        _vertices = new GpuArray<CanvasVertex>(device, "canvas vertices", BufferUsageFlags.Vertex);

        _globals = new GlobalBindings(device, _cache);
        _keptMeshes = new KeptMeshes(device, _cache);
        _residents = new ResidentTrees(tree, _cache);
        tree.Unmounted += _residents.Drop;

        _collect = new CanvasCollect(tree, _residents, _targets.FullClip);
        _builder = new StepBuilder(_frame, Pipelines, _pool, _placed, _residents, _keptMeshes,
            new CopyGraphSteps(_frame, Pipelines));
        _views = new MaterialViews(device, _targets, tree, Retire);
        _finished = new FinishedFrames(device);
        _graphs = new GraphRunner(device, _cache, _targets, Pipelines, _globals, _views, Textures, _vertices, Retire);
        Pipelines.Forgotten += _graphs.Forget;
        _canvas = new CanvasStack(_graphs);
        _draw = new DrawPass(_frame, _targets, Pipelines, _canvas, _pool, Textures, _graphs);
        Spine = SpineWorlds.Create(device, GpuFrames);
        _spineUi = new SpineUi(Spine, _cache, Textures, () => _pool.Glyphs);
        _residents.Face = _spineUi.Face;
        _residents.Dropped += _spineUi.Dropped;
        if (spineRoot is not null)
        {
            Spine.Boot(spineRoot);
            Viewer = new SpineWorldViewer(this);
        }
    }

    /// <summary>F3's GPU tab: the host world's entities drawn on the GPU; null with no Spine folder.</summary>
    internal SpineWorldViewer? Viewer { get; }

    /// <summary>The 3-Doll Matryoshka Spine runner and its <see cref="IGpuBridge"/> channel.</summary>
    public ISpineWorld Spine { get; }

    /// <summary>A world of its own, with the host's font, for an offscreen IDE preview, a lab or the F3 viewer.</summary>
    public ISpineWorld CreateSpineWorld()
    {
        ISpineWorld world = SpineWorlds.Create(_device, GpuFrames);
        world.Font = _spineFont;
        return world;
    }

    private (long Current, long Finished) GpuFrames() => (_frame.Number, NewestFinished());

    /// <summary>The sole CPU&lt;-&gt;GPU ECS bridge interface.</summary>
    public IGpuBridge Bridge => Spine.Bridge;

    /// <summary>Textures the game can draw by id, minted from the tree so they never clash with items.</summary>
    public Dictionary<ulong, Texture> Textures { get; } = [];

    public CanvasPipelines Pipelines { get; }

    /// <summary>
    /// Why the material's graph can't run with its values this frame (a loop that won't end), or can't share one of its
    /// <c>[Shared]</c> images; null when it runs as written.
    /// </summary>
    public string? GraphProblem(CanvasMaterial material) => _graphs.Problem(material);

    public CanvasParticles Particles { get; }

    /// <summary>The text atlas, whose pages plain primitives read from its layer array instead of a run slot.</summary>
    public TextAtlas? Glyphs { get => _pool.Glyphs; set => _pool.Glyphs = value; }

    /// <summary>The host's text: the canvas's glyph atlas, and the Spine font every world here draws text with.</summary>
    public void UseText(HostText text)
    {
        text.Atlas.Retire = Retire;
        Glyphs = text.Atlas;
        _spineFont = SpineFont.Load(text.Face(FontKind.Regular), text.Face(FontKind.Mono));
        Spine.Font = _spineFont;
    }

    /// <summary>Draw calls in the last frame.</summary>
    public int LastBatchCount => _draw.BatchCount;

    /// <summary>The host submitted the frame just rendered: <paramref name="fence"/> says when the GPU has done it.</summary>
    public void Submitted(MoonWorks.Graphics.Fence fence) => _finished.Submitted(_frame.Number, fence);

    /// <summary>Waits on the GPU until at most <paramref name="most"/> submitted frames are unfinished.</summary>
    public void HoldFramesInFlight(int most) => _finished.Wait(most);

    /// <summary>The frame <see cref="Render"/> last drew: the one whose fence the host hands to <see cref="Submitted"/>.</summary>
    public long FrameNumber => _frame.Number;

    /// <summary>The newest frame the GPU has finished, so anything it copied out can be read; 0 before any.</summary>
    public long NewestFinished()
    {
        _finished.Poll();
        return _finished.Newest;
    }

    /// <summary>Screen copies in the last frame.</summary>
    public int LastCopyCount => _draw.CopyCount;

    /// <summary>Offscreen passes in the last frame.</summary>
    public int LastOffscreenCount => Math.Max(0, _frame.Jobs.Count - 1);

    /// <summary>Primitives placed in the last frame, and how many were sent up because they changed.</summary>
    public int LastPrimitiveCount => _placed.PlacedCount;

    public int LastUploadCount => _pool.ChangedCount;

    /// <summary>Defers disposal of a GPU resource until every in-flight frame that may sample it has finished.</summary>
    public void Retire(IDisposable? resource) => Spine.Retire(resource);

    /// <summary>Makes a target the size of the frame, for an offscreen root.</summary>
    public Texture CreateTarget(string name) => _targets.CreateTarget(name);

    /// <summary>Makes an offscreen target of an explicit pixel size.</summary>
    public Texture CreateTarget(string name, uint width, uint height) => _targets.CreateTarget(name, width, height);

    /// <summary>Draws <paramref name="root"/> (an item with no parent) into <paramref name="target"/> each frame, before the tree.</summary>
    public void AddOffscreen(CanvasItem root, Texture target) => _offscreen.Add((root, target));

    public void RemoveOffscreen(CanvasItem root) => _offscreen.RemoveAll(entry => entry.Root == root);

    /// <summary>Draws the item <paramref name="root"/> (one with no parent) into <paramref name="target"/> each frame, until removed.</summary>
    public void AddOffscreen(Handle root, Texture target)
    {
        if (_tree.Item(root) is { } item)
            AddOffscreen(item, target);
    }

    public void RemoveOffscreen(Handle root)
    {
        if (_tree.Item(root) is { } item)
            RemoveOffscreen(item);
    }

    /// <summary>A handle the canvas draws <paramref name="texture"/> by (<c>AddTextureRegion</c>): a target shown on the tree.</summary>
    public Handle Shown(Texture texture)
    {
        Handle handle = _tree.MintHandle();
        Textures[handle.Id] = texture;
        return handle;
    }

    /// <summary>
    /// Adds <paramref name="material"/> to the end of the post list (Docs/render-graph.md "The post list"): drawn over
    /// the whole frame after the tree, after every material listed before it, as a full-screen item (its <c>screen</c>
    /// is the frame so far). Listing one twice does nothing.
    /// </summary>
    public void AddPost(CanvasMaterial material)
    {
        if (_post.Exists(post => post.Material == material))
            return;
        Handle handle = _tree.CreateItem();
        _tree.AddRect(handle, new Rect2(0, 0, _targets.Width, _targets.Height), Colors.White);
        _tree.SetMaterial(handle, material);
        _post.Add((material, _tree.Item(handle)!));
    }

    public void RemovePost(CanvasMaterial material)
    {
        int at = _post.FindIndex(post => post.Material == material);
        if (at < 0)
            return;
        _tree.Free(CanvasTree.ToHandle(_post[at].Item.Id));
        _post.RemoveAt(at);
    }

    /// <summary>Draws the whole frame into <paramref name="target"/>, cleared to <paramref name="clear"/>; <paramref name="time"/> is an effect's TIME.</summary>
    public void Render(CommandBuffer commands, Texture target, MwColor clear, float time, HostFramePhases? phases = null)
    {
        long lap = HostFramePhases.Now;
        _finished.Poll();
        _graphs.DrainReports(_finished.Newest, static (material, buffer, bytes, frame) =>
        {
            material.Reports.Write(buffer.Name, bytes, frame);
            if (buffer.Name == GpuLaps.List)
                GpuLaps.Read(material.Shader, bytes, frame);
            if (buffer.Type == PointerHolds.Type)
                PointerHolds.Report(bytes);
        });
        _residents.BeginFrame(_canvas.Material);
        _frame.Jobs.Clear();
        foreach ((CanvasItem root, Texture offscreen) in _offscreen)
            _frame.Jobs.Add(_collect.Collect(root, offscreen, new MwColor(0, 0, 0, 0), phases));
        _frame.Jobs.Add(_collect.Collect(_tree.Root, target, clear, phases));
        foreach ((CanvasMaterial _, CanvasItem item) in _post)
            _collect.Last(_frame.Jobs[^1], item);
        int views = _views.Collect(_frame, _collect, phases);
        phases?.Lap(HostFramePhases.Phase.Collect, ref lap);

        _tree.Frame = ++_frame.Number;
        _builder.Build();
        int residentInstances = _residents.Instances;
        _pool.Send(_canvas.Material.Lists);
        _placed.Send(_canvas.Material, residentInstances);
        _residents.Send(_canvas.Material, _placed.Instances.Count);
        SendPaints(_canvas.Material);
        phases?.Lap(HostFramePhases.Phase.Build, ref lap);
        using (commands.Scope("upload primitives"))
        {
            Upload(commands);
            _keptMeshes.Upload(commands, _frame.Number);
        }

        // The frame's clocks, for the canvas stack's passes as for every graph's.
        _frame.Dt = float.IsNaN(_lastTime) ? 0f : Math.Clamp(time - _lastTime, 0f, 0.1f);
        _frame.Time = time;
        _lastTime = time;
        HostFills.Prepare(_frame.Steps, Pipelines);
        _graphs.Begin(new GraphFrameIn(_frame.Number, _frame.Time, _frame.Dt, _frame.Steps.Count));
        using (commands.Scope("upload globals"))
            _globals.Upload(commands);
        using (commands.Scope("canvas stack"))
            _canvas.Run(commands);
        phases?.Lap(HostFramePhases.Phase.Upload, ref lap);

        _draw.BatchCount = 0;
        _draw.CopyCount = 0;
        // The views draw first, their own preludes before them, so every other graph's nodes may read them.
        int viewSteps = views == 0 ? 0 : _frame.Jobs[views - 1].FirstStep + _frame.Jobs[views - 1].StepCount;
        using (commands.Scope("shader graphs"))
            _graphs.Prelude(commands, _frame.Steps, 0, viewSteps);
        using (commands.Scope("particles step"))
            Particles.Step(commands, _graphs, _frame.Dt);
        for (int j = 0; j < views; j++)
            using (commands.Scope("view target"))
                _draw.Draw(commands, _frame.Jobs[j], time, msaa: false);
        using (commands.Scope("shader graphs"))
            _graphs.Prelude(commands, _frame.Steps, viewSteps, _frame.Steps.Count);
        _graphs.DrainUploaded(static material => material.Lists.ClearWrites());
        phases?.Lap(HostFramePhases.Phase.ShaderStates, ref lap);

        for (int j = views; j < _frame.Jobs.Count; j++)
        {
            Job job = _frame.Jobs[j];
            using (commands.Scope(job.Target == target ? "main target" : "offscreen target"))
                _draw.Draw(commands, job, time, job.Target == target && _targets.Msaa is not null);
        }

        if (Spine.Active)
        {
            _spineUi.Send(_frame.Number, Paints());
            using (commands.Scope("spine", whole: true))
                Spine.RunFrame(commands, target, _frame.Number, _finished.Newest,
                    new SpineClock((uint)_frame.Number, _frame.Time, _frame.Dt, Xanadu.Core.Rendering.ShaderClock.Beat), over: true);
        }

        using (commands.Scope("graph reports"))
            _graphs.Report(commands);

        phases?.Lap(HostFramePhases.Phase.DrawPasses, ref lap);
    }

    /// <summary>Sends what changed outside the canvas stack: effect vertices and copies.</summary>
    private void Upload(CommandBuffer commands)
    {
        CopyPass copy = commands.BeginCopyPass();
        _vertices.Upload(copy, CollectionsMarshal.AsSpan(_frame.Vertices));
        commands.EndCopyPass(copy);
    }

    public void Dispose()
    {
        Viewer?.Dispose();
        Spine.Dispose();
        _keptMeshes.Dispose();
        Pipelines.Dispose();
        Particles.Dispose();
        _targets.Dispose();
        _graphs.Dispose();
        _views.Dispose();
        _vertices.Dispose();
        _globals.Dispose();
    }

    /// <summary>The themes' paints, made again after a restyle.</summary>
    private static Vector4[] Paints()
    {
        if (_paintsVersion != UiThemes.Version)
        {
            _paintsVersion = UiThemes.Version;
            _paints = UiPaint.Table();
        }

        return _paints;
    }

    /// <summary>The theme table, as the canvas stack's <c>paints</c> (unchanged data sends nothing).</summary>
    private static void SendPaints(CanvasMaterial canvasStack)
    {
        Vector4[] paints = Paints();
        canvasStack.Lists.Size("paints", paints.Length);
        canvasStack.Lists.Set<Vector4>("paints", paints);
        canvasStack.Set("paintStride", UiPaint.Stride);
    }
}
