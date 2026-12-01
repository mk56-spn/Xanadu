using MoonWorks.Graphics;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// The canvas as a stack the renderer runs itself (<c>Assets/Shaders/Engine/canvas</c>, Docs/render-graph.md "The
/// resident UI on the graph"): the primitive pool, the CPU's instances and the resident trees are its host lists, and
/// its graph patches the trees, resolves their slots and expands every instance's primitives for its <c>prepass</c> and
/// <c>ordered</c> draws.
/// </summary>
internal sealed class CanvasStack(GraphRunner graphs)
{
    public const string Path = "Assets/Shaders/Engine/canvas";

    /// <summary>Textures one run of the canvas's <c>ordered</c> draw reads; a run starts again when it needs a ninth.</summary>
    public const int Slots = 8;

    /// <summary>The material the renderer runs the stack with: what its passes get from the host.</summary>
    public CanvasMaterial Material { get; } = new(Path, instance: "canvas");

    /// <summary>Runs the stack's graph for this frame, its host lists sent first.</summary>
    public void Run(CommandBuffer commands)
    {
        if (!graphs.RunHosted(commands, Material))
            throw new InvalidOperationException($"{Path} didn't compile as a graph: nothing plain can draw (see the shader log).");
    }

    /// <summary>
    /// The job's opaque rects (<c>prepass</c>, copies <paramref name="first"/> on), depth written; with no colour when
    /// <paramref name="depthOnly"/>, into the depth effects read.
    /// </summary>
    public bool Prepass(CommandBuffer commands, RenderPass pass, SampleCount samples, uint first, uint count, float time, bool depthOnly = false) =>
        graphs.DrawHosted(commands, pass, Material, "prepass", first, count, [], samples, time, depthOnly);

    /// <summary>A run of placed primitives (<c>ordered</c>, copies <paramref name="first"/> on), its textures by slot then the glyph pages.</summary>
    public bool Run(CommandBuffer commands, RenderPass pass, SampleCount samples, uint first, uint count, ReadOnlySpan<TextureSamplerBinding> textures,
        float time) =>
        graphs.DrawHosted(commands, pass, Material, "ordered", first, count, textures, samples, time);
}
