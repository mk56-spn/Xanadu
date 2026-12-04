using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Xanadu.Rendering.Frame;
using Xanadu.Rendering.Gpu;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Passes;

/// <summary>One copy as the lowered copy graph reads it: SlangCopies' <c>XanaduCopy</c>, 96 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuCopy
{
    public Vector2 Origin, XAxis, YAxis;
    public float Unit, UvShift;
    public Vector4 Modulate, Flash;
    public uint ValuesAt, PlacedAt, Placed, Patches;
    public uint MaskAt, Masks, Pad0, Pad1;
}

/// <summary>One of a placed copy's values taken from the GPU: the value's word, then the word of <c>xanaduPlacedWords</c> it takes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuCopyPatch(uint Word, uint From);

/// <summary>One mesh corner as the lowered copy graph reads it: SlangCopies' <c>XanaduCopyCorner</c>, 80 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuCopyCorner
{
    public float X, Y, U, V;
    public float R, G, B, A;
    public float LocalX, LocalY;
    public float RestCornerX, RestCornerY, RestXX, RestXY, RestYX, RestYY;
    public uint Index, Pad0, Pad1, Pad2;
}

/// <summary>
/// Turns <see cref="CopyDraw"/>s into ordinary <see cref="StepKind.Effect"/> steps backed by a lowered 1-draw
/// graph material (<see cref="SlangCopies.Lower"/>): mesh corners, copy transforms, and per-copy values are sent
/// as <c>[Host]</c> lists and drawn through <see cref="GraphRunner"/> and <see cref="ImageDraws"/>.
/// </summary>
internal sealed class CopyGraphSteps(CanvasFrame frame, CanvasPipelines pipelines)
{
    private sealed class EntryState(CanvasMaterial material)
    {
        public readonly CanvasMaterial Material = material;
        public int MeshVersion = -1;
        public int TriCount;
        public CanvasEffect? Effect;
    }

    private readonly Dictionary<(CanvasMaterial Source, CanvasMesh Mesh), EntryState> _entries = [];
    private readonly Dictionary<CanvasEffect, string?> _lowered = new(ReferenceEqualityComparer.Instance);
    /// <summary>A copy graph per placed draw of a shader in a frame: the first, second… draw of it each take their own.</summary>
    private readonly Dictionary<(CanvasMaterial, int), EntryState> _placed = [];
    private readonly Dictionary<CanvasMaterial, int> _placedThisFrame = [];
    private long _placedFrame = -1;
    private readonly List<GpuCopy> _copies = [];
    private readonly List<byte> _values = [];
    private readonly List<GpuCopyCorner> _corners = [];
    private readonly List<GpuCopyPatch> _patches = [];
    private int _nextId;

    /// <summary>Adds a graph effect step for <paramref name="draw"/>; returns the depth steps taken (0 if nothing draws).</summary>
    public uint Add(CanvasItem item, in Entry entry, CopyDraw draw, uint sequence)
    {
        CanvasMaterial? source = item.Material ?? (draw.Run > 0 ? item.Runs[draw.Run - 1].Material : null);
        if (draw.Placed is { } fromGraph)
            return source is null ? 0 : Placed(item, entry, draw.Run, fromGraph, source, sequence);
        if (draw.Mesh is null)
            return source is null ? 0 : Range(entry, draw, source, sequence);
        if (source is null || draw.Copies.Length == 0)
            return 0;
        CanvasEffect effect = pipelines.Effect(source);
        if (effect == pipelines.Plain)
            return 0;

        string? lowered = Lowered(effect, source.Shader);
        if (lowered is null)
            return 0;

        (CanvasMaterial, CanvasMesh) key = (source, draw.Mesh);
        if (!_entries.TryGetValue(key, out EntryState? state) || state.Effect != effect)
        {
            CanvasMaterial material = CanvasMaterial.FromSource($"{source.Shader} (copies)", lowered, source.Blend, custom: source.Custom);
            foreach ((string texName, Handle texId) in source.Textures)
                material.SetTexture(texName, texId);
            material.Lists.Size("xanaduCopyPatches", 1);
            state = new EntryState(material) { Effect = effect };
            _entries[key] = state;
        }

        if (state.MeshVersion != draw.Mesh.Version)
        {
            state.MeshVersion = draw.Mesh.Version;
            state.TriCount = SyncMesh(draw.Mesh, state.Material);
        }
        if (state.TriCount == 0)
            return 0;

        bool deforms = effect.Vertex is not null;
        uint taken = deforms ? StepBuilder.DeformSlice : 1;
        float depth = 1f - (sequence + 1) * PlacedPrimitives.DepthStep;
        float span = deforms ? (taken - 1) * PlacedPrimitives.DepthStep : 0;

        _copies.Clear();
        _values.Clear();
        int size = effect.Compiled.ParamsSize;
        Transform2D placed = entry.Transform;
        foreach (CanvasCopy copy in draw.Copies)
        {
            int atBytes = _values.Count;
            if (size > 0)
            {
                CollectionsMarshal.SetCount(_values, atBytes + size);
                ReadOnlySpan<Vector4> own = copy.Values >= 0 && copy.Values < draw.Values.Length ? draw.Values.AsSpan(copy.Values) : [];
                ShaderParams.Pack(CollectionsMarshal.AsSpan(_values).Slice(atBytes, size), effect.Compiled, source, null, own);
            }

            Transform2D place = placed * copy.Place;
            Color tint = copy.Modulate * entry.Color;
            _copies.Add(new GpuCopy
            {
                Origin = place.Origin, XAxis = place.X, YAxis = place.Y,
                Unit = copy.Unit, UvShift = copy.UvShift,
                Modulate = new Vector4(tint.R, tint.G, tint.B, tint.A),
                Flash = new Vector4(copy.Flash.R, copy.Flash.G, copy.Flash.B, copy.FlashAmount),
                ValuesAt = (uint)(atBytes / 4),
            });
        }

        HostLists lists = state.Material.Lists;
        lists.Size("xanaduCopies", _copies.Count);
        lists.Set<GpuCopy>("xanaduCopies", CollectionsMarshal.AsSpan(_copies));
        int words = Math.Max(1, _values.Count / 4);
        lists.Size("xanaduCopyValues", words);
        if (_values.Count > 0)
            lists.Set<uint>("xanaduCopyValues", MemoryMarshal.Cast<byte, uint>(CollectionsMarshal.AsSpan(_values)));

        state.Material.Set("xanaduTriCount", state.TriCount);
        state.Material.Set("xanaduTotalCopies", state.TriCount * _copies.Count);

        frame.Steps.Add(new Step(StepKind.Effect, 0, 0, Clip: entry.Clip, Material: state.Material,
            Depth: depth, Span: span, Transform: entry.Transform, Color: entry.Color));
        return taken;
    }

    /// <summary>A range of the run's own graph's copies (<see cref="CanvasTree.AddGraphRange"/>), as one step at its own depth slice.</summary>
    private uint Range(in Entry entry, CopyDraw draw, CanvasMaterial material, uint sequence)
    {
        if (pipelines.Effect(material).Compiled.Build is null)
            return 0;
        IReadOnlyDictionary<string, Vector4>? values = draw.Run > 0 ? entry.Item.Runs[draw.Run - 1].Values : null;
        float depth = 1f - (sequence + 1) * PlacedPrimitives.DepthStep;
        frame.Steps.Add(new Step(StepKind.Effect, 0, 0, Clip: entry.Clip, Material: material, Values: values, Depth: depth,
            Span: (StepBuilder.DeformSlice - 1) * PlacedPrimitives.DepthStep, Transform: entry.Transform, Color: entry.Color,
            FirstCopy: draw.First, Copies: draw.Count));
        return StepBuilder.DeformSlice;
    }

    /// <summary>
    /// Triangles another graph placed (<see cref="CanvasTree.AddPlaced"/>), through the run's common shader's copy
    /// graph: one copy, placed by the item, reading its corners from <c>xanaduPlacedCorners</c> and its values from the run.
    /// </summary>
    private uint Placed(CanvasItem item, in Entry entry, int run, PlacedDraw draw, CanvasMaterial source, uint sequence)
    {
        CanvasEffect effect = pipelines.Effect(source);
        if (effect == pipelines.Plain || Lowered(effect, source.Shader) is not { } lowered)
            return 0;
        if (frame.Number != _placedFrame)
        {
            _placedFrame = frame.Number;
            _placedThisFrame.Clear();
        }
        int nth = _placedThisFrame.GetValueOrDefault(source);
        _placedThisFrame[source] = nth + 1;
        if (!_placed.TryGetValue((source, nth), out EntryState? state) || state.Effect != effect)
        {
            CanvasMaterial material = CanvasMaterial.FromSource($"{source.Shader} (placed)", lowered, source.Blend, custom: source.Custom);
            foreach ((string texName, Handle texId) in source.Textures)
                material.SetTexture(texName, texId);
            material.Lists.Size("xanaduCorners", 1);
            _placed[(source, nth)] = state = new EntryState(material) { Effect = effect };
        }

        IReadOnlyDictionary<string, Vector4>? values = run > 0 ? item.Runs[run - 1].Values : null;
        int size = Math.Max(4, effect.Compiled.ParamsSize);
        var bytes = new byte[size];
        ShaderParams.Pack(bytes, effect.Compiled, source, values, []);
        float unit = values is not null && values.TryGetValue(CanvasMaterial.Unit, out Vector4 u) ? u.X : 1f;
        Transform2D place = entry.Transform;
        _patches.Clear();
        foreach (PlacedValue fromGpu in draw.FromGpu ?? [])
        {
            foreach (ShaderParam param in effect.Compiled.Params)
            {
                if (param.Name != fromGpu.Name || param.IsMatrix || param.IsBool)
                    continue;
                for (int k = 0; k < Math.Min(fromGpu.Channels, Math.Clamp(param.Size / 4, 1, 4)); k++)
                    _patches.Add(new GpuCopyPatch((uint)(param.Offset / 4 + k), fromGpu.Word + (uint)k));
            }
        }
        var copy = new GpuCopy
        {
            Origin = place.Origin, XAxis = place.X, YAxis = place.Y, Unit = unit,
            Modulate = new Vector4(entry.Color.R, entry.Color.G, entry.Color.B, entry.Color.A),
            PlacedAt = draw.FirstCorner, Placed = 1, Patches = (uint)_patches.Count,
            MaskAt = draw.FirstMask, Masks = draw.MaskTriangles,
        };
        HostLists lists = state.Material.Lists;
        lists.Size("xanaduCopyPatches", Math.Max(1, _patches.Count));
        lists.Set<GpuCopyPatch>("xanaduCopyPatches", CollectionsMarshal.AsSpan(_patches));
        lists.Size("xanaduCopies", 1);
        lists.Set<GpuCopy>("xanaduCopies", new ReadOnlySpan<GpuCopy>(ref copy));
        lists.Size("xanaduCopyValues", bytes.Length / 4);
        lists.Set<uint>("xanaduCopyValues", MemoryMarshal.Cast<byte, uint>(bytes));
        state.Material.Set("xanaduTriCount", draw.Triangles);
        state.Material.Set("xanaduTotalCopies", draw.Triangles);

        bool deforms = effect.Vertex is not null;
        uint taken = deforms ? StepBuilder.DeformSlice : 1;
        float depth = 1f - (sequence + 1) * PlacedPrimitives.DepthStep;
        frame.Steps.Add(new Step(StepKind.Effect, 0, 0, Clip: entry.Clip, Material: state.Material,
            Depth: depth, Span: deforms ? (taken - 1) * PlacedPrimitives.DepthStep : 0, Transform: entry.Transform, Color: entry.Color));
        return taken;
    }

    private string? Lowered(CanvasEffect effect, string name)
    {
        if (_lowered.TryGetValue(effect, out string? cached))
            return cached;
        string? result = SlangCopies.Refusal(effect.Compiled) is null ? SlangCopies.Lower(name, effect.Compiled) : null;
        _lowered[effect] = result;
        return result;
    }

    private int SyncMesh(CanvasMesh mesh, CanvasMaterial material)
    {
        _corners.Clear();
        int count = Math.Min(mesh.Points.Length, Math.Min(mesh.Colors.Length, mesh.Uvs.Length)) / 3 * 3;
        for (int i = 0; i < count; i += 3)
        {
            byte curve = mesh.Curves is { } curves && i / 3 < curves.Length ? curves[i / 3] : CanvasCurves.None;
            if (curve != CanvasCurves.None && curve != CanvasCurves.Concave)
                continue;

            Vector2 a = mesh.Points[i], b = mesh.Points[i + 1], c = mesh.Points[i + 2];
            Vector2 ua = mesh.Uvs[i], ub = mesh.Uvs[i + 1], uc = mesh.Uvs[i + 2];
            RestFrame rest = RestFrame.Of(a, b, c, ua, ub, uc);
            AddCorner(a, ua, mesh.Colors[i], rest, (uint)i);
            AddCorner(b, ub, mesh.Colors[i + 1], rest, (uint)i + 1);
            AddCorner(c, uc, mesh.Colors[i + 2], rest, (uint)i + 2);
        }

        if (_corners.Count > 0)
        {
            material.Lists.Size("xanaduCorners", _corners.Count);
            material.Lists.Set<GpuCopyCorner>("xanaduCorners", CollectionsMarshal.AsSpan(_corners));
        }

        return _corners.Count / 3;
    }

    private void AddCorner(Vector2 p, Vector2 uv, Color c, in RestFrame rest, uint index) =>
        _corners.Add(new GpuCopyCorner
        {
            X = p.X, Y = p.Y, U = uv.X, V = uv.Y,
            R = c.R, G = c.G, B = c.B, A = c.A,
            LocalX = p.X, LocalY = p.Y,
            RestCornerX = rest.Corner.X, RestCornerY = rest.Corner.Y,
            RestXX = rest.XAxis.X, RestXY = rest.XAxis.Y,
            RestYX = rest.YAxis.X, RestYY = rest.YAxis.Y,
            Index = index,
        });
}
