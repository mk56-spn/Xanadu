using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Core.Rendering;
using Xanadu.Rendering.Frame;
using Xanadu.Rendering.Gpu;
using Xanadu.Rendering.Kept;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;
using Buffer = MoonWorks.Graphics.Buffer;
using MwColor = MoonWorks.Graphics.Color;
using Shader = MoonWorks.Graphics.Shader;
using Texture = MoonWorks.Graphics.Texture;
using Xanadu.Spine.Device;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// The one graphics draw path for every graph: <c>[Draw]</c> nodes into images or onto <c>frame</c>, hosted draws,
/// and shade-only stacks' item-mesh exits (<see cref="ExitMesh"/>).
/// </summary>
internal sealed class ImageDraws(GraphicsDevice device, FrameTargets targets, GlobalBindings globals, MaterialStore materials,
    Dictionary<ulong, Texture> textures, Shader plainVertex, GpuArray<CanvasVertex> vertices)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ViewUniforms { public float Width, Height, Depth, Span; }

    /// <summary>The unit last pushed with the frame in this pass: a run with another one pushes the frame again.</summary>
    private float _pushedUnit = 1;
    /// <summary>Where a shade's own samplers start, after the item's texture, the screen and the depth.</summary>
    public const int OwnSamplers = 3;

    /// <summary>The images a draw's shade reads, gathered for binding; grown as needed, never shrunk.</summary>
    private Texture[] _read = new Texture[4];

    /// <summary>
    /// A draw's grid over the item's quad into the images the call names. Its depth carries on from the draw before only
    /// when that one wrote the same images; otherwise it starts afresh.
    /// </summary>
    public void Draw(CommandBuffer commands, CanvasEffect effect, BuildBuffers kept, ItemSet set, ItemImages images, RestFrame rest, StackBuild.Run call, Step step, float time)
    {
        CompiledDraw draw = effect.Compiled.Build!.Passes[call.Pass].Drawn!;
        int count = 0;
        uint into = 0;
        Span<ColorTargetInfo> colours = stackalloc ColorTargetInfo[DrawOutput.Most];
        Span<TextureFormat> formats = stackalloc TextureFormat[DrawOutput.Most];
        for (; count < DrawOutput.Most && call.Target(count) != StackBuild.Run.None; count++)
        {
            Texture image = set.Images[(int)call.Target(count)];
            colours[count] = new ColorTargetInfo(image, LoadOp.Load);
            formats[count] = image.Format;
            into = (into << 8) | call.Target(count);
        }

        uint depthSlot = call.DepthTarget;
        int first = count > 0 ? (int)call.Target(0) : (int)depthSlot;
        Texture firstTex = set.Images[first];
        GraphImage firstImage = effect.Images[first];
        bool explicitDepth = depthSlot != StackBuild.Run.None;
        Texture depthTex = explicitDepth ? set.Images[(int)depthSlot] : set.Depth(firstTex.Width, firstTex.Height, images.Depth);
        TextureFormat depthFormat = explicitDepth ? depthTex.Format : targets.DepthFormat;
        GraphicsPipeline pipeline = effect.DrawPipeline(device, call.Pass, formats[..count], depthFormat);
        using GpuScope scope = commands.Scope(effect.Compiled.Build!.Passes[call.Pass].Name);
        bool hasStencil = explicitDepth && effect.Images[(int)depthSlot].Stencil;
        var z = new DepthStencilTargetInfo
        {
            Texture = depthTex.Handle,
            ClearDepth = 1f,
            ClearStencil = 0,
            LoadOp = explicitDepth || set.DrawnInto == into ? LoadOp.Load : LoadOp.Clear,
            StoreOp = StoreOp.Store,
            StencilLoadOp = hasStencil ? (draw.StencilClear ? LoadOp.Clear : LoadOp.Load) : LoadOp.DontCare,
            StencilStoreOp = hasStencil ? StoreOp.Store : StoreOp.DontCare,
            Cycle = !explicitDepth && set.DrawnInto != into,
        };
        if (!explicitDepth)
            set.DrawnInto = into;
        if (DeviceLayer.Bindless && (draw.Vertex.UsesBindlessSampled || draw.Fragment.UsesBindlessSampled))
        {
            for (int i = 0; i < set.Images.Length; i++)
            {
                if (i == (int)depthSlot)
                    continue;
                bool isTarget = false;
                for (int t = 0; t < count; t++)
                    if (call.Target(t) == (uint)i) { isTarget = true; break; }
                if (!isTarget)
                    DeviceLayer.BindlessReady(commands, set.Images[i], storage: false);
            }
        }
        RenderPass pass = count > 0 ? commands.BeginRenderPass(z, colours[..count]) : commands.BeginRenderPass(z);
        pass.BindGraphicsPipeline(pipeline);
        if (draw.Stencil != StencilMode.None)
            pass.SetStencilReference(0);
        if (firstImage.Size.Box)
        {
            // The vertex stage places the grid on the target; the target moved by the box's corner lands the box on the images.
            pass.SetViewport(new Viewport(-set.Box.X, -set.Box.Y, targets.Width, targets.Height));
            var corner = new Vector2(set.Box.X, set.Box.Y);
            Bind(commands, pass, effect, draw, kept, set, rest, step.Material, step.Values, time, corner, new Vector2(0, 1), copies: call.Copies, call: call);
        }
        else
        {
            (uint extW, uint extH) = set.Extents[first];
            RestFrame targetRest;
            if (firstImage.Size.Fixed)
                targetRest = new RestFrame(Vector2.Zero, new Vector2(extW, 0), new Vector2(0, extH));
            else
            {
                var scale = new Vector2((float)extW / Math.Max(1, set.Box.Width), (float)extH / Math.Max(1, set.Box.Height));
                var boxOrigin = new Vector2(set.Box.X, set.Box.Y);
                targetRest = new RestFrame((rest.Corner - boxOrigin) * scale, rest.XAxis * scale, rest.YAxis * scale);
            }
            pass.SetViewport(new Viewport(0, 0, extW, extH));
            Bind(commands, pass, effect, draw, kept, set, targetRest, step.Material, step.Values, time, Vector2.Zero, new Vector2(0, 1),
                copies: call.Copies, targetSize: (extW, extH), call: call);
        }
        if (call.Picked)
        {
            Span<ulong> pipelines = stackalloc ulong[call.PickedCount];
            for (int k = 0; k < pipelines.Length; k++)
                pipelines[k] = DeviceLayer.Pipeline(effect.DrawPipeline(device, call.PickedPass(k), formats[..count], depthFormat));
            IssuePicked(commands, pass, effect, draw, kept, call, pipelines);
        }
        else
            Issue(pass, draw, kept, call);
        commands.EndRenderPass(pass);
    }

    /// <summary>Draws a shade-only stack's item mesh onto the frame inside the job's render pass.</summary>
    public bool ExitMesh(CommandBuffer commands, RenderPass pass, Step step, CanvasEffect effect, SampleCount samples,
        in FrameUniforms frame, ref bool clocked)
    {
        // No vertices this frame at all (every item drawn by graphs): nothing of the item's mesh to draw.
        if ((step.Mesh?.Gpu.Buffer ?? vertices.Buffer) is not { } buffer)
            return false;
        commands.PushVertexUniformData(new ViewUniforms { Width = frame.Width, Height = frame.Height, Depth = step.Depth, Span = step.Span });
        FrameUniforms drawn = frame.For(step.Values);
        if (!clocked || drawn.Unit != _pushedUnit)
        {
            commands.PushVertexUniformData(drawn, SlangShaders.VertexFrameSlot);
            commands.PushFragmentUniformData(drawn);
            _pushedUnit = drawn.Unit;
            clocked = true;
        }

        GraphicsPipeline pipeline = effect.ExitPipeline(device, -1, step.Material, samples, targets.Format, targets.DepthFormat, plainVertex);
        if (step.Material?.Custom is { UsesConstant: true } custom)
            pass.SetBlendConstants(new MwColor(custom.Constant.R, custom.Constant.G, custom.Constant.B, custom.Constant.A));
        pass.BindGraphicsPipeline(pipeline);
        pass.BindVertexBuffers(buffer);
        pass.SetScissor(step.Clip);
        BindMeshSamplers(pass, step, effect.Compiled.Samplers);

        if (effect.Compiled.StorageBuffers > 0)
            pass.BindFragmentStorageBuffers(globals.Bound(effect.Compiled));
        Buffer[]? built = effect.Compiled.Build is null ? null : materials.Built(step.Material);
        ListAddresses.Fragment(commands, effect.Compiled, built);
        if (effect.Compiled.Vertex is { } vx)
            ListAddresses.Vertex(commands, vx, built);
        if (effect.Compiled.ParamsSize > 0)
            ShaderParams.Push(commands, effect.Compiled, step.Material, step.Values);

        if (effect.Compiled.Vertex is { } vertex)
        {
            if (vertex.Samplers.Length > 0)
                pass.BindVertexSamplers(new TextureSamplerBinding(targets.DepthRead, device.PointSampler));
            if (vertex.StorageBuffers > 0)
                pass.BindVertexStorageBuffers(globals.Bound(vertex));
            if (vertex.ParamsSize > 0)
                ShaderParams.Push(commands, vertex, step.Material, step.Values, stage: ParamsStage.Vertex);
        }

        if (effect.Compiled.Build is not null && built is null)
            return false;
        pass.DrawPrimitives(step.Count, 1, step.Start, 0);
        return true;
    }

    private void BindMeshSamplers(RenderPass pass, Step step, string[] names)
    {
        Span<TextureSamplerBinding> samplers = stackalloc TextureSamplerBinding[8];
        int count = Math.Clamp(names.Length, 1, samplers.Length);
        samplers[0] = new TextureSamplerBinding(textures.GetValueOrDefault(step.Texture) ?? targets.White, targets.Sampler);
        for (int i = 1; i < count; i++)
        {
            if (i == SlangShaders.FragmentDepth && names[i] == "depthTexture")
            {
                samplers[i] = new TextureSamplerBinding(targets.DepthRead, device.PointSampler);
                continue;
            }

            Texture? texture = i == 1 && names[i] == "screenTexture"
                ? targets.Screen
                : names[i] is { } name && step.Material?.Textures.TryGetValue(name, out Handle id) == true
                    ? textures.GetValueOrDefault(id.Id)
                    : null;
            samplers[i] = new TextureSamplerBinding(texture ?? targets.White, targets.Sampler);
        }

        pass.BindFragmentSamplers(samplers[..count]);
    }

    /// <summary>A draw onto the frame, inside the job's pass. False when the item has no images to read (no box).</summary>
    public bool Exit(CommandBuffer commands, RenderPass pass, CanvasEffect effect, ItemSet? set, RestFrame rest, StackBuild.Run call,
        Step step, SampleCount samples, float time)
    {
        CompiledDraw draw = effect.Compiled.Build!.Passes[call.Pass].Drawn!;
        if ((set is null && (draw.Reads.Length > 0 || draw.Sampled.Length > 0 || draw.CoversBox)) || materials.Find(step.Material!) is not { IsNull: false } entity ||
            !entity.TryGetComponent(out BuildBuffers kept))
            return false;
        pass.BindGraphicsPipeline(effect.ExitPipeline(device, call.Pass, step.Material, samples, targets.Format, targets.DepthFormat));
        pass.SetViewport(new Viewport(0, 0, targets.Width, targets.Height));
        pass.SetScissor(step.Clip);
        Bind(commands, pass, effect, draw, kept, set, rest, step.Material, step.Values, time, Vector2.Zero, new Vector2(step.Depth - step.Span, step.Span),
            step.FirstCopy, copies: step.Copies > 0 ? step.Copies : call.Copies, itemTexture: step.Texture, call: call);
        if (call.Picked)
        {
            Span<ulong> pipelines = stackalloc ulong[call.PickedCount];
            for (int k = 0; k < pipelines.Length; k++)
                pipelines[k] = DeviceLayer.Pipeline(effect.ExitPipeline(device, call.PickedPass(k), step.Material, samples, targets.Format, targets.DepthFormat));
            IssuePicked(commands, pass, effect, draw, kept, call, pipelines);
        }
        else if (step.Copies > 0)
            pass.DrawPrimitives(draw.Vertices, step.Copies, 0, 0);
        else
            Issue(pass, draw, kept, call);
        return true;
    }

    /// <summary>
    /// A draw of a material the host runs itself (the canvas stack's): copies <paramref name="first"/> on, <paramref name="count"/>
    /// of them, over the whole target and the whole depth, inside the job's pass; <paramref name="own"/> binds its shade's own
    /// samplers (from 3) and <paramref name="depthOnly"/> draws an <c>[Opaque]</c> one with no colour. False when the
    /// material hasn't run.
    /// </summary>
    public bool Hosted(CommandBuffer commands, RenderPass pass, CanvasEffect effect, CanvasMaterial material, int drawPass, uint first, uint count,
        ReadOnlySpan<TextureSamplerBinding> own, SampleCount samples, float time, bool depthOnly = false)
    {
        CompiledDraw draw = effect.Compiled.Build!.Passes[drawPass].Drawn!;
        if (count == 0 || materials.Find(material) is not { IsNull: false } entity || !entity.TryGetComponent(out BuildBuffers kept))
            return false;
        pass.BindGraphicsPipeline(depthOnly
            ? effect.DepthPipeline(device, drawPass, targets.DepthFormat)
            : effect.ExitPipeline(device, drawPass, material, samples, targets.Format, targets.DepthFormat));
        pass.SetViewport(new Viewport(0, 0, targets.Width, targets.Height));
        pass.SetScissor(targets.FullClip);
        var whole = new RestFrame(Vector2.Zero, new Vector2(targets.Width, 0), new Vector2(0, targets.Height));
        Bind(commands, pass, effect, draw, kept, null, whole, material, null, time, Vector2.Zero, new Vector2(0, 1), first, own, count);
        // Small grids drawn flat, one copy after another in the vertex index, as GPUs pack them best; a task draw's workgroups
        // weigh 32 copies each.
        pass.DrawPrimitives(draw.Task ? CompiledDraw.TaskGroups(count) : draw.Vertices * count, 1, 0, 0);
        return true;
    }

    /// <summary>GPU-picked multi-draw: executes the Commands buffer via DGC over the gathered pipelines.</summary>
    private static void IssuePicked(CommandBuffer commands, RenderPass pass, CanvasEffect effect, CompiledDraw draw, BuildBuffers kept,
        StackBuild.Run call, ReadOnlySpan<ulong> pipelines)
    {
        ulong at = DeviceLayer.Address(kept.Buffers[call.Commands]);
        uint most = (uint)((effect.Compiled.Build!.Shape.Buffers[call.Commands].Count - BuildPicked.Header) / BuildPicked.Stride);
        DeviceLayer.GenerateDraw(commands, pass, DeviceLayer.DrawCommand(pipelines, at + BuildPicked.Header * sizeof(uint), at, most, draw.Mesh));
    }

    /// <summary>The grid, once per copy: indirect when the GPU counted them, else as many as the call says.</summary>
    private static void Issue(RenderPass pass, CompiledDraw draw, BuildBuffers kept, StackBuild.Run call)
    {
        if (draw.CopiesBuffer < 0)
        {
            if (call.Copies > 0)
                pass.DrawPrimitives(draw.Vertices, draw.Task ? CompiledDraw.TaskGroups(call.Copies) : call.Copies, 0, 0);
        }
        else if (kept.DrawArgs is { } args)
            pass.DrawPrimitivesIndirect(args, (uint)call.Pass * GraphResources.ArgsBytes, 1);
    }

    /// <summary>Both stages' uniforms, samplers, read images and globals: the grid moved by <paramref name="shift"/>, its z in <paramref name="slice"/>.</summary>
    private void Bind(CommandBuffer commands, RenderPass pass, CanvasEffect effect, CompiledDraw draw, BuildBuffers kept, ItemSet? set, RestFrame rest,
        CanvasMaterial? material, IReadOnlyDictionary<string, Vector4>? values, float time, Vector2 shift, Vector2 slice, uint firstCopy = 0,
        ReadOnlySpan<TextureSamplerBinding> own = default, uint copies = 0, (uint Width, uint Height)? targetSize = null, ulong itemTexture = 0,
        StackBuild.Run? call = null)
    {
        FrameUniforms frame = FrameUniforms.Now(targetSize?.Width ?? targets.Width, targetSize?.Height ?? targets.Height, time).For(values);
        // A draw that covers the box is handed the box (or the fixed/scaled target's full extent) as its quad.
        DrawQuad quad = draw.CoversBox && targetSize is { } ts
            ? new DrawQuad { Corner = Vector2.Zero, XAxis = new Vector2(ts.Width, 0), YAxis = new Vector2(0, ts.Height), Slice = slice }
            : draw.CoversBox && set is { Box: var box }
            ? new DrawQuad { Corner = new Vector2(box.X, box.Y), XAxis = new Vector2(box.Width, 0), YAxis = new Vector2(0, box.Height), Slice = slice }
            : new DrawQuad { Corner = rest.Corner, XAxis = rest.XAxis, YAxis = rest.YAxis, Slice = slice, FirstCopy = firstCopy, Copies = copies };
        var origin = targetSize is not null || set is null ? Vector2.Zero : new Vector2(set.Box.X, set.Box.Y);
        var drawBox = new DrawBox
        {
            Shift = shift, Origin = origin, Slice = slice, Corner = quad.Corner, XAxis = quad.XAxis, YAxis = quad.YAxis,
        };
        if (call is { Picked: false } c)
        {
            quad.Arg0 = drawBox.Arg0 = c.DrawArg(0); quad.Arg1 = drawBox.Arg1 = c.DrawArg(1);
            quad.Arg2 = drawBox.Arg2 = c.DrawArg(2); quad.Arg3 = drawBox.Arg3 = c.DrawArg(3);
            quad.Arg4 = drawBox.Arg4 = c.DrawArg(4); quad.Arg5 = drawBox.Arg5 = c.DrawArg(5);
            quad.Arg6 = drawBox.Arg6 = c.DrawArg(6); quad.Arg7 = drawBox.Arg7 = c.DrawArg(7);
        }
        commands.PushVertexUniformData(quad);
        commands.PushVertexUniformData(frame, SlangShaders.VertexFrameSlot);
        if (draw.Vertex.ParamsSize > 0)
            ShaderParams.Push(commands, draw.Vertex, material, values, stage: ParamsStage.Vertex);
        commands.PushFragmentUniformData(frame);
        if (draw.Fragment.ParamsSize > 0)
            ShaderParams.Push(commands, draw.Fragment, material, values);
        commands.PushFragmentUniformData(drawBox, SlangShaders.DrawBoxSlot);
        if (draw.Vertex.StorageBuffers > 0)
            pass.BindVertexStorageBuffers(globals.Bound(draw.Vertex));
        ListAddresses.Vertex(commands, draw.Vertex, kept.Buffers, set?.Images);
        ListAddresses.Fragment(commands, draw.Fragment, kept.Buffers, set?.Images);
        // Sampler 0: item texture (white), 1: screen copy, 2: depth read, 3..: host's own samplers, material textures, or graph sampled() images.
        string[] fragSamplers = draw.Fragment.Samplers;
        Span<TextureSamplerBinding> samplers = stackalloc TextureSamplerBinding[Math.Max(draw.Vertex.Samplers.Length, fragSamplers.Length)];
        for (int k = 0; k < samplers.Length; k++)
        {
            if (k == 0 && itemTexture != 0)
                samplers[k] = new TextureSamplerBinding(textures.GetValueOrDefault(itemTexture) ?? targets.White, targets.Sampler);
            else if (k == 1 && draw.ReadsScreen)
                samplers[k] = new TextureSamplerBinding(targets.Screen, targets.Sampler);
            else if (k == SlangShaders.FragmentDepth && draw.ReadsDepth)
                samplers[k] = new TextureSamplerBinding(targets.DepthRead, device.PointSampler);
            else if (k >= draw.SamplerBase && k - draw.SamplerBase < draw.Sampled.Length)
            {
                int img = draw.Sampled[k - draw.SamplerBase];
                samplers[k] = new TextureSamplerBinding(set!.Images[img], effect.Images[img].Depth ? device.PointSampler : targets.Sampler);
            }
            else if (k >= OwnSamplers && k - OwnSamplers < own.Length)
                samplers[k] = own[k - OwnSamplers];
            else if (k < fragSamplers.Length && fragSamplers[k] is { } name && material?.Textures.TryGetValue(name, out Handle texId) == true)
                samplers[k] = new TextureSamplerBinding(textures.GetValueOrDefault(texId.Id) ?? targets.White, targets.Sampler);
            else
                samplers[k] = new TextureSamplerBinding(targets.White, targets.Sampler);
        }
        if (draw.Vertex.Samplers.Length > 0)
            pass.BindVertexSamplers(samplers[..draw.Vertex.Samplers.Length]);
        if (draw.Fragment.Samplers.Length > 0)
            pass.BindFragmentSamplers(samplers[..draw.Fragment.Samplers.Length]);
        if (draw.Reads.Length > 0)
        {
            // The images its shade reads, read-only, after its samplers.
            if (_read.Length < draw.Reads.Length)
                _read = new Texture[draw.Reads.Length];
            for (int k = 0; k < draw.Reads.Length; k++)
                _read[k] = set!.Images[draw.Reads[k]];
            pass.BindFragmentStorageTextures(_read.AsSpan(0, draw.Reads.Length));
        }

        if (draw.Fragment.StorageBuffers > 0)
            pass.BindFragmentStorageBuffers(globals.Bound(draw.Fragment));
    }
}
