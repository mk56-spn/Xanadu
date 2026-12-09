using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Core.Rendering;
using Xanadu.Rendering.Frame;
using Xanadu.Rendering.Gpu;
using Xanadu.Rendering.Kept;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;
using Buffer = MoonWorks.Graphics.Buffer;
using Texture = MoonWorks.Graphics.Texture;
using Xanadu.Spine.Device;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// The graph's compute nodes, each a compute pass of its own (SDL_GPU orders storage writes only between passes):
/// a schedule's <c>[Pass]</c> and <c>[Pixels]</c> calls.
/// </summary>
/// <remarks>
/// A pixel node runs over the item's box on the target (or an image's texels), a thread a pixel, in tiles, on that
/// item's images (<see cref="ItemSet"/>).
/// </remarks>
internal sealed class ComputeNodes(GraphicsDevice device, FrameTargets targets, GlobalBindings globals, GraphResources resources)
{
    /// <summary>
    /// A hosted graph's compute nodes (the canvas stack's). Passes that touch no image share one SDL compute pass: they
    /// reach their lists by address, and the device layer puts a barrier before every dispatch, so a pass each ordered
    /// nothing more and cost several times as much to record (the stack runs one a tree level, every frame).
    /// </summary>
    public void Hosted(CommandBuffer commands, CanvasEffect effect, BuildBuffers kept, IReadOnlyList<GraphNode> nodes, CanvasMaterial material,
        float dt, float time)
    {
        ComputePass? open = null;
        ComputePipeline? bound = null;
        foreach (GraphNode node in nodes)
        {
            if (node.Kind != NodeKind.Compute)
                continue;

            StackBuild.Run call = node.Call;
            CompiledPass pass = effect.Compiled.Build!.Passes[call.Pass];
            if (call.Picked || pass.Indirect || pass.Images.Length > 0 || !pass.Shader.Reached)
            {
                Close(commands, ref open);
                bound = null;
                if (call.Picked)
                    Picked(commands, effect, kept, null, call, material, dt, time);
                else
                    Pass(commands, effect, kept, null, call, material, dt, time);
                continue;
            }

            if (open is null)
            {
                ListAddresses.Compute(commands, pass.Shader, kept.Buffers);
                open = commands.BeginComputePass([], []);
            }

            using GpuScope scope = commands.Scope(pass.Name);
            Push(commands, pass, call, material, dt, time);
            ComputePipeline pipeline = effect.Passes[call.Pass]!;
            if (pipeline != bound)
                Bind(open, bound = pipeline, pass.Shader);

            open.Dispatch(Math.Min(call.Groups, 65535u), 1, 1);
        }

        Close(commands, ref open);
    }

    private static void Close(CommandBuffer commands, ref ComputePass? open)
    {
        if (open is not null)
            commands.EndComputePass(open);
        open = null;
    }

    private static void Push(CommandBuffer commands, CompiledPass pass, StackBuild.Run call, CanvasMaterial material, float dt, float time)
    {
        commands.PushComputeUniformData(new PassUniforms
        {
            Dt = dt, Time = time, Over = call.Over, Beat = ShaderClock.Beat, Arguments = call.Values,
        });
        if (pass.Shader.ParamsSize > 0 && pass.Shader.UniformBuffers > 1)
            ShaderParams.Push(commands, pass.Shader, material, null, stage: ParamsStage.Compute);
    }

    private void Bind(ComputePass compute, ComputePipeline pipeline, CompiledShader shader)
    {
        compute.BindComputePipeline(pipeline);
        if (shader.StorageBuffers > 0)
            compute.BindStorageBuffers(globals.Bound(shader.StorageBuffers));
    }

    /// <summary>A schedule's <c>[Pass]</c> call over elements or groups, once for the material, on its buffers and its own images.</summary>
    public void Pass(CommandBuffer commands, CanvasEffect effect, BuildBuffers kept, Texture?[]? shared, StackBuild.Run call,
        CanvasMaterial material, float dt, float time)
    {
        CompiledPass pass = effect.Compiled.Build!.Passes[call.Pass];
        using GpuScope scope = commands.Scope(pass.Name);
        if (pass.Indirect)
            resources.PrepareDispatch(commands, kept, pass, call.Pass);
        Push(commands, pass, call, material, dt, time);
        ComputePass compute = Begin(commands, shared ?? [], pass.Images, kept.Buffers, effect.Passes[call.Pass]!, pass.Shader);
        if (pass.Indirect)
            compute.DispatchIndirect(kept.DispatchArgs!, (uint)call.Pass * GraphResources.DispatchArgsBytes);
        else
            compute.Dispatch(Math.Min(call.Groups, 65535u), 1, 1);
        commands.EndComputePass(compute);
    }

    /// <summary>
    /// Passes the GPU picks (<see cref="BuildPicked"/>): bound once, on the first of them with the set's values, lists'
    /// addresses and shared storage images, then run as the commands list says, each command a pass and its workgroups.
    /// </summary>
    public void Picked(CommandBuffer commands, CanvasEffect effect, BuildBuffers kept, Texture?[]? shared, StackBuild.Run call, CanvasMaterial material,
        float dt, float time)
    {
        CompiledBuild build = effect.Compiled.Build!;
        CompiledPass first = build.Passes[call.Pass];
        using GpuScope scope = commands.Scope($"picked {first.Name}…");
        commands.PushComputeUniformData(new PassUniforms { Dt = dt, Time = time, Over = call.Over, Beat = ShaderClock.Beat });
        Span<ulong> pipelines = stackalloc ulong[call.PickedCount];
        CompiledShader? valued = null, reaching = null;
        for (int k = 0; k < pipelines.Length; k++)
        {
            CompiledShader shader = build.Passes[call.PickedPass(k)].Shader;
            valued ??= shader.ParamsSize > 0 ? shader : null;
            reaching ??= shader.Reached ? shader : null;
            pipelines[k] = DeviceLayer.Pipeline(effect.Passes[call.PickedPass(k)]!);
        }

        if (valued is not null)
            ShaderParams.Push(commands, valued, material, null, stage: ParamsStage.Compute);
        ComputePass compute = Begin(commands, shared ?? [], first.Images, kept.Buffers, effect.Passes[call.Pass]!, reaching ?? first.Shader);
        ulong at = DeviceLayer.Address(kept.Buffers[call.Commands]);
        uint most = (uint)((build.Shape.Buffers[call.Commands].Count - BuildPicked.Header) / BuildPicked.Stride);
        DeviceLayer.Generate(commands, compute, pipelines, at + BuildPicked.Header * sizeof(uint), at, most);
        commands.EndComputePass(compute);
    }

    /// <summary>
    /// Pixel passes the GPU picks (<see cref="BuildPicked"/>): bound once with the item's box uniforms, shared storage
    /// images and samplers, then run as the commands list says.
    /// </summary>
    public void PickedPixels(CommandBuffer commands, CanvasEffect effect, BuildBuffers kept, ItemSet set, RestFrame rest, StackBuild.Run call,
        Step step, float dt, float time)
    {
        CompiledBuild build = effect.Compiled.Build!;
        CompiledPass first = build.Passes[call.Pass];
        using GpuScope scope = commands.Scope($"picked {first.Name}…");
        Span<ulong> pipelines = stackalloc ulong[call.PickedCount];
        CompiledShader? valued = null, reaching = null;
        for (int k = 0; k < pipelines.Length; k++)
        {
            CompiledShader shader = build.Passes[call.PickedPass(k)].Shader;
            valued ??= shader.ParamsSize > 0 ? shader : null;
            reaching ??= shader.Reached ? shader : null;
            pipelines[k] = DeviceLayer.Pipeline(effect.Passes[call.PickedPass(k)]!);
        }

        PushBox(commands, valued ?? first.Shader, step, rest, set.Box, dt, time, first.OverImage < 0 ? Vector2.One : set.Stretch(first.OverImage));
        ComputePass compute = Begin(commands, set.Images, first.Images, kept.Buffers, effect.Passes[call.Pass]!, reaching ?? first.Shader);
        Span<TextureSamplerBinding> samplers = stackalloc TextureSamplerBinding[SlangShaders.PixelSamplers + first.Sampled.Length];
        samplers[0] = new TextureSamplerBinding(targets.DepthRead, device.PointSampler);
        samplers[1] = new TextureSamplerBinding(targets.Screen, targets.Sampler);
        for (int k = 0; k < first.Sampled.Length; k++)
        {
            int img = first.Sampled[k];
            samplers[SlangShaders.PixelSamplers + k] = new TextureSamplerBinding(set.Images[img], effect.Images[img].Depth ? device.PointSampler : targets.Sampler);
        }
        compute.BindSamplers(samplers);
        ulong at = DeviceLayer.Address(kept.Buffers[call.Commands]);
        uint most = (uint)((build.Shape.Buffers[call.Commands].Count - BuildPicked.Header) / BuildPicked.Stride);
        DeviceLayer.Generate(commands, compute, pipelines, at + BuildPicked.Header * sizeof(uint), at, most);
        commands.EndComputePass(compute);
    }

    /// <summary>
    /// A schedule's <c>[Pixels]</c> call over the item's box, a thread a pixel, in its tiles, on the item's images; or over
    /// the texels of the image it names (<c>over:</c>), each standing for a stretch of the box.
    /// </summary>
    public void Pixels(CommandBuffer commands, CanvasEffect effect, BuildBuffers kept, ItemSet set, RestFrame rest, StackBuild.Run call,
        Step step, float dt, float time)
    {
        CompiledPass pass = effect.Compiled.Build!.Passes[call.Pass];
        using GpuScope scope = commands.Scope(pass.Name);
        (uint width, uint height) = pass.OverImage < 0 ? ((uint)set.Box.Width, (uint)set.Box.Height) : set.Extents[pass.OverImage];
        Vector2 stretch = pass.OverImage < 0 ? Vector2.One : set.Stretch(pass.OverImage);
        if (pass.OverImage >= 0 && pass.OverMip > 0)
        {
            width = Math.Max(1u, width >> pass.OverMip);
            height = Math.Max(1u, height >> pass.OverMip);
            stretch *= 1 << pass.OverMip;
        }
        PushBox(commands, pass.Shader, step, rest, set.Box, dt, time, stretch);
        ComputePass compute = Begin(commands, set.Images, pass.Images, kept.Buffers, effect.Passes[call.Pass]!, pass.Shader,
            pass.OverImage, pass.OverMip, pass.OverLayer);
        // The canvas so far: its depth and the screen copy, fresh when the pass reads them (it then runs mid-frame); then
        // the images it reads through sampled(), filtered by the GPU.
        Span<TextureSamplerBinding> samplers = stackalloc TextureSamplerBinding[SlangShaders.PixelSamplers + pass.Sampled.Length];
        samplers[0] = new TextureSamplerBinding(targets.DepthRead, device.PointSampler);
        samplers[1] = new TextureSamplerBinding(targets.Screen, targets.Sampler);
        for (int k = 0; k < pass.Sampled.Length; k++)
        {
            int img = pass.Sampled[k];
            samplers[SlangShaders.PixelSamplers + k] = new TextureSamplerBinding(set.Images[img], effect.Images[img].Depth ? device.PointSampler : targets.Sampler);
        }
        compute.BindSamplers(samplers);
        (int tileWidth, int tileHeight) = pass.Tile!.Value;
        compute.Dispatch((width + (uint)tileWidth - 1) / (uint)tileWidth, (height + (uint)tileHeight - 1) / (uint)tileHeight, 1);
        commands.EndComputePass(compute);
    }

    /// <summary>A box node's uniforms: the frame, the values, then the quad and box at 2.</summary>
    private void PushBox(CommandBuffer commands, CompiledShader shader, Step step, RestFrame rest, (int X, int Y, int Width, int Height) box,
        float dt, float time, Vector2 stretch)
    {
        commands.PushComputeUniformData(FrameUniforms.Now(targets.Width, targets.Height, time));
        if (shader.ParamsSize > 0)
            ShaderParams.Push(commands, shader, step.Material, step.Values, stage: ParamsStage.Compute);
        commands.PushComputeUniformData(new TraceQuad
        {
            Corner = rest.Corner, XAxis = rest.XAxis, YAxis = rest.YAxis,
            OriginX = box.X, OriginY = box.Y, Width = (uint)box.Width, Height = (uint)box.Height, Dt = dt, Stretch = stretch,
        }, 2);
    }

    /// <summary>A pass begun with the images it touches read-write, its lists' addresses, and the globals read-only.</summary>
    private ComputePass Begin(CommandBuffer commands, Texture?[] images, int[] imagePlaces, Buffer[] buffers,
        ComputePipeline pipeline, CompiledShader shader, int overImage = -1, int mip = 0, int layer = 0)
    {
        Span<StorageTextureReadWriteBinding> writtenImages = stackalloc StorageTextureReadWriteBinding[imagePlaces.Length];
        for (int k = 0; k < writtenImages.Length; k++)
        {
            Texture tex = images[imagePlaces[k]]!;
            writtenImages[k] = imagePlaces[k] == overImage && (mip > 0 || layer > 0)
                ? new StorageTextureReadWriteBinding { Texture = tex.Handle, MipLevel = (uint)mip, Layer = (uint)layer }
                : new StorageTextureReadWriteBinding(tex);
        }
        // Lists and bindless graph images are reached through uniform slot 3, never bound per pass.
        ListAddresses.Compute(commands, shader, buffers, images);
        if (DeviceLayer.Bindless && (shader.UsesBindlessSampled || shader.UsesBindlessStorage))
        {
            for (int i = 0; i < images.Length; i++)
            {
                if (images[i] is not { } tex || Array.IndexOf(imagePlaces, i) >= 0)
                    continue;
                if (shader.UsesBindlessStorage)
                    DeviceLayer.BindlessReady(commands, tex, storage: true);
                else if (shader.UsesBindlessSampled)
                    DeviceLayer.BindlessReady(commands, tex, storage: false);
            }
        }
        ComputePass compute = commands.BeginComputePass(writtenImages, []);
        Bind(compute, pipeline, shader);
        return compute;
    }
}
