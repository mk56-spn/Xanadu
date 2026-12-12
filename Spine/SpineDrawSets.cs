using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;
using Shader = MoonWorks.Graphics.Shader;

namespace Xanadu.Spine;

/// <summary>
/// The draws a surface pass runs, kept for each kind of pass (its colour format, samples and depth): the pipeline to
/// bind first and the device layer's generated-draw commands for the quad and corner pairs and for the mesh pairs, each
/// stream's (opaque, ordered). Making them a pass, a frame, looked up every pipeline and built arrays and strings each
/// time. The commands carry draw prep's buffer addresses, which SDL changes when it defragments memory, so a kind's
/// commands are made again whenever one has moved (<see cref="Where"/>).
/// </summary>
internal sealed class SpineDrawSets(SpinePlan plan, SpinePipelines pipelines, SpineDrawPrep prep)
{
    /// <summary>One stream's draws: the pipeline bound before them, and the opaque and ordered commands.</summary>
    public sealed record Set(GraphicsPipeline First, string Opaque, string Ordered);

    /// <summary>A kind of pass's pipelines (as their device layer handles) and the commands last made from them.</summary>
    private sealed class Kind(GraphicsPipeline? quads, ulong[] quadHandles, GraphicsPipeline? meshes, ulong[] meshHandles)
    {
        public readonly GraphicsPipeline? QuadsFirst = quads, MeshesFirst = meshes;
        public readonly ulong[] QuadHandles = quadHandles, MeshHandles = meshHandles;
        public (ulong, ulong, ulong, ulong, ulong) MadeAt;
        public Set? Quads, Meshes;
    }

    private readonly Dictionary<(TextureFormat, SampleCount, TextureFormat?), Kind> _kinds = [];

    /// <summary>The quad and corner pairs' draws (null with no pairs) and the mesh pairs' (null with no meshes).</summary>
    public (Set? Quads, Set? Meshes) For(TextureFormat colour, SampleCount samples, TextureFormat? depth)
    {
        if (!_kinds.TryGetValue((colour, samples, depth), out Kind? kind))
            _kinds[(colour, samples, depth)] = kind = Make(colour, samples, depth);
        (ulong, ulong, ulong, ulong, ulong) at = Where();
        if (kind.MadeAt != at)
        {
            kind.MadeAt = at;
            ulong counts = at.Item5;
            kind.Quads = kind.QuadsFirst is { } q
                ? new Set(q, DeviceLayer.DrawCommand(kind.QuadHandles, at.Item1, counts, SpinePlan.MaxDraws, mesh: false),
                    DeviceLayer.DrawCommand(kind.QuadHandles, at.Item2, counts + 4UL, SpinePlan.MaxDraws, mesh: false))
                : null;
            uint most = (uint)kind.MeshHandles.Length;
            kind.Meshes = kind.MeshesFirst is { } m
                ? new Set(m, DeviceLayer.DrawCommand(kind.MeshHandles, at.Item3, counts + 8UL, most, mesh: true),
                    DeviceLayer.DrawCommand(kind.MeshHandles, at.Item4, counts + 12UL, most, mesh: true))
                : null;
        }

        return (kind.Quads, kind.Meshes);
    }

    /// <summary>Where draw prep's command lists and their counts are now.</summary>
    private (ulong, ulong, ulong, ulong, ulong) Where() => (DeviceLayer.Address(prep.OpaqueCommands), DeviceLayer.Address(prep.OrderedCommands),
        DeviceLayer.Address(prep.OpaqueMeshCommands), DeviceLayer.Address(prep.OrderedMeshCommands), DeviceLayer.Address(prep.Counts));

    private Kind Make(TextureFormat colour, SampleCount samples, TextureFormat? depth)
    {
        // A pipeline a pair, as draw prep numbers them: the source (0 the quad, then each corner system) with the look.
        IReadOnlyList<SpinePair> pairs = plan.Shaders.Pairs;
        var quadHandles = new ulong[pairs.Count];
        GraphicsPipeline? quads = null;
        for (int i = 0; i < pairs.Count; i++)
        {
            (int v, int f) = pairs[i];
            Shader vertex = v == 0 ? prep.QuadVertex : pipelines.GetCornerShader(v);
            GraphicsPipeline made = pipelines.GetOrCreateGraphics(vertex, geometryId: -v, plan.Shaders.Fragments[f], colour, samples, depth);
            quads ??= made;
            quadHandles[i] = DeviceLayer.Pipeline(made);
        }

        var meshHandles = new ulong[plan.Shaders.Geometry.Count];
        GraphicsPipeline? meshes = null;
        for (int g = 0; g < meshHandles.Length; g++)
        {
            GeometryShaderEntry geom = plan.Shaders.Geometry[g];
            GraphicsPipeline made = pipelines.GetOrCreateGraphics(pipelines.GetGeometryShader(geom.Id), geometryId: geom.Id + 1,
                plan.Shaders.Fragments[geom.Fragment], colour, samples, depth);
            meshes ??= made;
            meshHandles[g] = DeviceLayer.Pipeline(made);
        }

        return new Kind(quads, quadHandles, meshes, meshHandles);
    }
}
