using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Core.Items;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// What one <see cref="XifDrawer"/> draw makes, before it is drawn: runs of triangles pushed on the CPU and parts the
/// rig stack draws on the GPU, each at its place (layer, then order), drawn back to front at the end.
/// </summary>
internal sealed class XifRuns
{
    private readonly List<XifRun> _runs = [];
    private readonly List<byte> _runTags = [];
    private readonly List<RigGpuPart> _gpuRun = [];

    public List<Vector2> Points { get; } = [];
    public List<Color> Colors { get; } = [];
    public List<Vector2> Uvs { get; } = [];

    /// <summary>Per point, the curve tag of its triangle (<see cref="ArtMesh.Curves"/>); 0 for plain.</summary>
    public List<byte> Tags { get; } = [];

    /// <summary>Points pushed so far: where the next run starts.</summary>
    public int Count => Points.Count;

    public void Clear()
    {
        _runs.Clear();
        Points.Clear();
        Colors.Clear();
        Uvs.Clear();
        Tags.Clear();
    }

    public void Push(Vector2 point, Color colour, Vector2 uv, byte curve = 0)
    {
        Points.Add(point);
        Colors.Add(colour);
        Uvs.Add(uv);
        Tags.Add(curve);
    }

    public void Add(XifRun run) => _runs.Add(run);

    /// <summary>The points pushed since <paramref name="start"/> as one run, drawn with the node's shader.</summary>
    public XifRun Of(Xif node, int layer, int order, int start, uint seed, float unit, Rect2 bounds = default, XifRigContext context = default)
    {
        string shader = XifDrawer.ShaderOf(node);
        return new XifRun(layer, order, start, Points.Count - start, shader, seed, unit)
        {
            Params = shader.Length > 0 ? node.Get<XifShader>() : null,
            HalfSize = bounds.Size / 2,
            Box = bounds,
            Context = context,
        };
    }

    /// <summary>
    /// Draws the runs back to front: by layer, then order, then the order they were made in. Parts on the GPU next
    /// to each other go as one range of <paramref name="gpu"/>'s copies.
    /// </summary>
    public void Flush(IRectCanvas canvas, Handle target, XifRigGpu gpu, bool flatSilhouette = false)
    {
        for (int i = 0; i < _runs.Count; i++)
            _runs[i] = _runs[i] with { Made = i };
        _runs.Sort(static (a, b) =>
            a.Layer != b.Layer ? a.Layer.CompareTo(b.Layer) :
            a.Order != b.Order ? a.Order.CompareTo(b.Order) :
            a.Made.CompareTo(b.Made));

        Span<Vector2> points = CollectionsMarshal.AsSpan(Points);
        Span<Color> colors = CollectionsMarshal.AsSpan(Colors);
        Span<Vector2> uvs = CollectionsMarshal.AsSpan(Uvs);
        foreach (XifRun run in _runs)
        {
            if (run.Gpu is { } part)
            {
                if (flatSilhouette || run.Shader.Length == 0)
                {
                    _gpuRun.Add(part);
                    continue;
                }
                // A shaded part: placed by the rig stack, drawn by its shader's copy graph.
                DrawGpuRun(canvas, target, gpu);
                if (gpu.Placed(canvas, target, part, run.Box, run.UvShift) is not var (placed, words))
                {
                    _gpuRun.Add(part);
                    continue;
                }
                XifShaderValues.Select(canvas, run.Shader, run.Params, run.HalfSize, run.Unit, run.Seed, run.Context);
                canvas.DrawPlaced(target, placed, (uint)part.Triangles, XifRigGpu.PlacedValues(words));
                canvas.SelectCommonShader("");
                continue;
            }
            DrawGpuRun(canvas, target, gpu);
            if (run.Count < 3)
                continue;
            bool shaded = !flatSilhouette && run.Shader.Length > 0;
            if (shaded)
                XifShaderValues.Select(canvas, run.Shader, run.Params, run.HalfSize, run.Unit, run.Seed, run.Context);
            ReadOnlySpan<byte> curves = CurveTags(run);
            if (!curves.IsEmpty)
            {
                canvas.DrawCurveTriangles(target, points.Slice(run.Start, run.Count), colors.Slice(run.Start, run.Count),
                    uvs.Slice(run.Start, run.Count), curves);
            }
            else
            {
                canvas.DrawTriangles(target, points.Slice(run.Start, run.Count), colors.Slice(run.Start, run.Count),
                    uvs.Slice(run.Start, run.Count));
            }
            if (shaded)
                canvas.SelectCommonShader("");
        }
        DrawGpuRun(canvas, target, gpu);
        _runs.Clear();
    }

    private void DrawGpuRun(IRectCanvas canvas, Handle target, XifRigGpu gpu)
    {
        gpu.Draw(canvas, target, CollectionsMarshal.AsSpan(_gpuRun));
        _gpuRun.Clear();
    }

    /// <summary>The run's curve tags, one per triangle, or empty when it has no curves.</summary>
    private ReadOnlySpan<byte> CurveTags(XifRun run)
    {
        _runTags.Clear();
        bool any = false;
        for (int i = run.Start; i + 2 < run.Start + run.Count && i < Tags.Count; i += 3)
        {
            _runTags.Add(Tags[i]);
            any |= Tags[i] != 0;
        }
        return any ? CollectionsMarshal.AsSpan(_runTags) : default;
    }
}

/// <summary>
/// One run of triangles: where it sits in the draw (layer, order, and the order it was made in), its points, and the
/// shader and values it takes; or a part the rig stack poses and draws on the GPU (<see cref="Gpu"/>), with no points.
/// </summary>
internal readonly record struct XifRun(int Layer, int Order, int Start, int Count, string Shader, uint Seed, float Unit)
{
    public int Made { get; init; }

    public RigGpuPart? Gpu { get; init; }

    public XifShader? Params { get; init; }

    /// <summary>Half the shape's size in item units, for a shader fitted to it; zero where there is no one shape.</summary>
    public Vector2 HalfSize { get; init; }

    /// <summary>The shape's box in its own space, which its texture spots run across.</summary>
    public Rect2 Box { get; init; }

    /// <summary>How far across its texture spots move: a chain piece's segment, as a copy's index.</summary>
    public float UvShift { get; init; }

    /// <summary>Rig-aware uniform values for this run.</summary>
    public XifRigContext Context { get; init; }
}
