using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;
using Shader = MoonWorks.Graphics.Shader;

namespace Xanadu.Spine;

/// <summary>
/// The draws a surface pass runs, kept for each kind of pass (its colour format, samples and depth). The quad and corner
/// pairs are one stream of their opaque draws, then their ordered ones, drawn by one device-layer generated draw: the
/// pipeline to bind first and its command. That command carries draw prep's buffer addresses, which change when
/// the streams grow and when SDL defragments memory, so a kind's is made again whenever one has moved (<see cref="Where"/>). The mesh pairs' commands
/// are one a pair in a fixed order, so each is an indirect draw of its own pipeline (<see cref="DrawMeshes"/>): a
/// generated draw's fixed cost, on the CPU and the GPU, buys them nothing.
/// </summary>
internal sealed class SpineDrawSets(SpinePlan plan, SpinePipelines pipelines, SpineDrawPrep prep)
{
    /// <summary>One stream's draws: the pipeline bound before them, and the command that draws them.</summary>
    public sealed record Set(GraphicsPipeline First, string Draws);

    /// <summary>A kind of pass's quad pipelines (as their device layer handles), the command last made from them, its mesh pipelines.</summary>
    private sealed class Kind(GraphicsPipeline? quads, ulong[] quadHandles, GraphicsPipeline[] meshes)
    {
        public readonly GraphicsPipeline? QuadsFirst = quads;
        public readonly ulong[] QuadHandles = quadHandles;
        public readonly GraphicsPipeline[] Meshes = meshes;
        public (ulong, ulong) MadeAt;
        public Set? Quads;
    }

    private readonly Dictionary<(TextureFormat, SampleCount, TextureFormat?), Kind> _kinds = [];

    /// <summary>The quad and corner pairs' draws (null with no pairs) and the mesh pairs' pipelines (empty with no meshes).</summary>
    public (Set? Quads, GraphicsPipeline[] Meshes) For(TextureFormat colour, SampleCount samples, TextureFormat? depth)
    {
        if (!_kinds.TryGetValue((colour, samples, depth), out Kind? kind))
            _kinds[(colour, samples, depth)] = kind = Make(colour, samples, depth);
        (ulong, ulong) at = Where();
        if (kind.MadeAt != at)
        {
            kind.MadeAt = at;
            kind.Quads = kind.QuadsFirst is { } q
                ? new Set(q, DeviceLayer.DrawCommand(kind.QuadHandles, at.Item1 + prep.Streams.DrawnQuadsOffset, at.Item2 + 12UL, 2 * (uint)prep.Streams.Draws, mesh: false))
                : null;
        }

        return (kind.Quads, kind.Meshes);
    }

    /// <summary>Each mesh pair's opaque command, then each one's ordered command, by its own pipeline (<see cref="For"/>).</summary>
    public void DrawMeshes(RenderPass pass, GraphicsPipeline[] meshes)
    {
        // A command is { pipeline, x, y, z, … }: the mesh tasks' groups sit a word in.
        for (int k = 0; k < 2 * meshes.Length; k++)
        {
            pass.BindGraphicsPipeline(meshes[k % meshes.Length]);
            pass.DrawPrimitivesIndirect(prep.Streams.MeshCommands, (uint)(k * SpineDrawStreams.DrawCommandBytes + sizeof(uint)), 1);
        }
    }

    /// <summary>Where draw prep's quad commands and their counts are now.</summary>
    private (ulong, ulong) Where() => (DeviceLayer.Address(prep.Streams.QuadCommands), DeviceLayer.Address(prep.Streams.Counts));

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

        var meshes = new GraphicsPipeline[plan.Shaders.Geometry.Count];
        for (int g = 0; g < meshes.Length; g++)
        {
            GeometryShaderEntry geom = plan.Shaders.Geometry[g];
            meshes[g] = pipelines.GetOrCreateGraphics(pipelines.GetGeometryShader(geom.Id), geometryId: geom.Id + 1,
                plan.Shaders.Fragments[geom.Fragment], colour, samples, depth);
        }

        return new Kind(quads, quadHandles, meshes);
    }
}
