using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Buffer = MoonWorks.Graphics.Buffer;
using Shader = MoonWorks.Graphics.Shader;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The frame an XSlang program sees: <c>frame.time</c>, <c>frame.dt</c>, <c>frame.size</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XsFrame
{
    public float Time;
    public float Dt;
    public Vector2 Size;
}

/// <summary>
/// The XSlang prototype's runtime, the whole of it: one world buffer, a pipeline a system, and a frame that runs the
/// groups in order, every system its own dispatch or draw, the world's flush after each group. Nothing is chosen on
/// the GPU yet: an entity system starts a thread per slot of the world and a draw an instance per slot, and the dead
/// ones leave at once.
/// </summary>
internal sealed class XsRuntime : IDisposable
{
    private readonly XsCompiled _compiled;
    private readonly Buffer _world;
    private readonly ComputePipeline _clear, _flush;
    private readonly List<Pass> _passes = [];
    private readonly List<IDisposable> _owned = [];
    private readonly XsChannels _channels;
    private bool _fresh = true;
    private long _frame;

    /// <summary>A system ready to run: a compute pipeline, or a draw's.</summary>
    private sealed record Pass(XsSystem System, ComputePipeline? Compute, GraphicsPipeline? Draw);

    public XsRuntime(GraphicsDevice device, XsCompiled compiled, TextureFormat screen)
    {
        _compiled = compiled;
        _world = Own(Buffer.Create<uint>(device, "xslang world",
            BufferUsageFlags.ComputeStorageRead | BufferUsageFlags.ComputeStorageWrite | BufferUsageFlags.GraphicsStorageRead, compiled.Words));
        _clear = Own(Compute(device, compiled.Clear, "xslang clear", pixel: false));
        _flush = Own(Compute(device, compiled.Flush, "xslang flush", pixel: false));
        _channels = Own(new XsChannels(device, compiled.Program));
        foreach (XsCompiledSystem made in compiled.Systems)
        {
            XsSystem system = made.System;
            _passes.Add(system.Domain == XsDomain.Draw
                ? new Pass(system, null, Own(Draw(device, made, screen)))
                : new Pass(system, Own(Compute(device, made.Spirv[0], $"xslang {system.Name}", system.Domain == XsDomain.Pixel)), null));
        }
    }

    /// <summary>Empties the world: the next frame starts from nothing and runs the once groups again.</summary>
    public void Reset()
    {
        _fresh = true;
        _channels.Reset();
    }

    /// <summary>
    /// One frame: what the outboxes held a few frames ago to <paramref name="heard"/>, the inboxes' rows up, the groups,
    /// then the outboxes copied down.
    /// </summary>
    public void Run(CommandBuffer commands, Texture screen, XsFrame frame, IReadOnlyDictionary<string, List<uint[]>> inbox, Action<XsHeard> heard)
    {
        _channels.Drain(_frame, heard);
        commands.PushComputeUniformData(frame);
        commands.PushVertexUniformData(frame);
        commands.PushFragmentUniformData(frame);
        bool first = _fresh;
        if (_fresh)
        {
            Dispatch(commands, _clear, screen, null, (_compiled.Words + 63) / 64, 1);
            _fresh = false;
        }

        _channels.Upload(commands, _world, inbox);

        foreach (XsGroup group in _compiled.Program.Groups)
        {
            if (group.Once && !first)
                continue;
            foreach (Pass pass in _passes.Where(pass => pass.System.Group == group.Name))
                Run(commands, screen, pass);
            Dispatch(commands, _flush, screen, null, XsEmit.Capacity / 64, 1);
        }

        _channels.Download(commands, _world, _frame++);
    }

    private void Run(CommandBuffer commands, Texture screen, Pass pass)
    {
        XsSystem system = pass.System;
        switch (system.Domain)
        {
            case XsDomain.Draw:
                RenderPass draw = commands.BeginRenderPass(new ColorTargetInfo(screen, LoadOp.Load));
                draw.BindGraphicsPipeline(pass.Draw!);
                draw.BindVertexStorageBuffers(_world);
                draw.BindFragmentStorageBuffers(_world);
                draw.DrawPrimitives(system.Corners, XsEmit.Capacity, 0, 0);
                commands.EndRenderPass(draw);
                break;
            case XsDomain.Pixel:
                Dispatch(commands, pass.Compute!, screen, screen, (screen.Width + 7) / 8, (screen.Height + 7) / 8);
                break;
            case XsDomain.Index or XsDomain.Inbox:
                Dispatch(commands, pass.Compute!, screen, null, (system.Threads + 63) / 64, 1);
                break;
            case XsDomain.Once:
                Dispatch(commands, pass.Compute!, screen, null, 1, 1);
                break;
            default:
                Dispatch(commands, pass.Compute!, screen, null, XsEmit.Capacity / 64, 1);
                break;
        }
    }

    private void Dispatch(CommandBuffer commands, ComputePipeline pipeline, Texture screen, Texture? written, uint x, uint y)
    {
        Span<StorageTextureReadWriteBinding> textures = written is null ? [] : [new StorageTextureReadWriteBinding(screen)];
        ComputePass pass = commands.BeginComputePass(textures, [new StorageBufferReadWriteBinding(_world)]);
        pass.BindComputePipeline(pipeline);
        pass.Dispatch(x, y, 1);
        commands.EndComputePass(pass);
    }

    private static ComputePipeline Compute(GraphicsDevice device, byte[] spirv, string name, bool pixel) =>
        ComputePipeline.Create(device, spirv, "main", new ComputePipelineCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            NumReadWriteStorageBuffers = 1,
            NumReadWriteStorageTextures = pixel ? 1u : 0u,
            NumUniformBuffers = 1,
            ThreadCountX = pixel ? 8u : 64u,
            ThreadCountY = pixel ? 8u : 1u,
            ThreadCountZ = 1,
        }) ?? throw new InvalidOperationException($"{name}: the driver refused the compute pipeline (see the SDL error logged)");

    private GraphicsPipeline Draw(GraphicsDevice device, XsCompiledSystem made, TextureFormat screen)
    {
        Shader Stage(byte[] spirv, ShaderStage stage) => Own(Shader.Create(device, spirv, "main", new ShaderCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            Stage = stage,
            NumStorageBuffers = 1,
            NumUniformBuffers = 1,
        }));

        // The merger: what the fragment returns is laid over what the screen holds, by its alpha.
        var blend = new ColorTargetBlendState
        {
            EnableBlend = true,
            SrcColorBlendFactor = BlendFactor.SrcAlpha,
            DstColorBlendFactor = BlendFactor.OneMinusSrcAlpha,
            ColorBlendOp = BlendOp.Add,
            SrcAlphaBlendFactor = BlendFactor.One,
            DstAlphaBlendFactor = BlendFactor.OneMinusSrcAlpha,
            AlphaBlendOp = BlendOp.Add,
            EnableColorWriteMask = true,
            ColorWriteMask = ColorComponentFlags.RGBA,
        };
        return GraphicsPipeline.Create(device, new GraphicsPipelineCreateInfo
        {
            VertexShader = Stage(made.Spirv[0], ShaderStage.Vertex),
            FragmentShader = Stage(made.Spirv[1], ShaderStage.Fragment),
            VertexInputState = VertexInputState.Empty,
            PrimitiveType = made.System.Strip ? PrimitiveType.TriangleStrip : PrimitiveType.TriangleList,
            RasterizerState = RasterizerState.CCW_CullNone,
            MultisampleState = MultisampleState.None,
            DepthStencilState = DepthStencilState.Disable,
            TargetInfo = new GraphicsPipelineTargetInfo
            {
                ColorTargetDescriptions = [new ColorTargetDescription { Format = screen, BlendState = blend }],
                HasDepthStencilTarget = false,
            },
        }) ?? throw new InvalidOperationException($"xslang {made.System.Name}: the driver refused the draw pipeline (see the SDL error logged)");
    }

    private T Own<T>(T made) where T : IDisposable
    {
        _owned.Add(made);
        return made;
    }

    public void Dispose()
    {
        foreach (IDisposable owned in _owned)
            owned.Dispose();
        _owned.Clear();
    }
}
