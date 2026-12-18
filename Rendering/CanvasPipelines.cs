using System.Collections.Generic;
using System.IO;
using System.Linq;
using MoonWorks.Graphics;
using Xanadu.Core.Rendering;
using Xanadu.Core.Storage;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;
using BlendFactor = MoonWorks.Graphics.BlendFactor;
using BlendOp = MoonWorks.Graphics.BlendOp;
using Shader = MoonWorks.Graphics.Shader;
using Xanadu.Spine.Device;

namespace Xanadu.Rendering;

/// <summary>
/// The canvas's pipelines: the standard vertex stage (or an effect's own, from its
/// <c>deform</c>) with each fragment effect,
/// one per blend mode used (Docs/host.md §3: blend is pipeline state,
/// not shader code). Effects compile the first time they are drawn and are kept;
/// one that fails to compile logs its error once and draws plain.
/// </summary>
/// <remarks>
/// Compiling on first draw can hitch; §2a wants level-load compiles and a disk
/// cache, which come with the level shader slots.
/// </remarks>
internal sealed class CanvasPipelines : IDisposable
{
    private const string PlainVertexSource = """
        import xanadu.stage;
        struct View { float2 screen; float depth; float pad; };
        [[vk::binding(0, 1)]] ConstantBuffer<View> view;
        struct VertexIn { float2 position : TEXCOORD0; float2 uv : TEXCOORD1; float4 colour : TEXCOORD2; float2 local : TEXCOORD3; };
        [shader("vertex")]
        ItemVaryings item(VertexIn v)
        {
            ItemVaryings o;
            float2 ndc = v.position / view.screen * 2.0 - 1.0;
            o.position = float4(ndc.x, -ndc.y, view.depth, 1.0);
            o.uv = v.uv; o.colour = v.colour; o.local = v.local; o.rest = v.position; o.instance = 0;
            return o;
        }
        """;

    private readonly GraphicsDevice _device;
    private readonly TextureFormat _format;
    private readonly Shader _vertex;
    private readonly CanvasEffect _plain;
    private readonly Dictionary<string, CanvasEffect?> _effects = [];
    private readonly ShaderQueue _queue = new(Math.Clamp(Environment.ProcessorCount / 4, 2, 4));

    /// <summary>What is building behind the scenes, for the bar along the bottom.</summary>
    public Xanadu.Ui.Systems.Ui.IBackgroundWork Work => _queue;

    /// <summary>
    /// Draws wait for their effect instead of drawing plain until it is built: shot runs, whose frame N must show the
    /// real thing.
    /// </summary>
    public bool WaitForShaders { get; set; }

    /// <summary>The pass-through vertex stage for non-deforming item-mesh exits.</summary>
    public Shader PlainVertex => _vertex;

    /// <summary>The main frame's MSAA sample count, set by the renderer; warming makes pipelines for it as well as for single-sampled targets.</summary>
    public SampleCount MainSamples { get; set; } = SampleCount.One;

    /// <summary>The depth buffer's format, for pipelines drawing into the renderer's passes (which always carry one).</summary>
    public TextureFormat DepthFormat { get; init; } = TextureFormat.D16Unorm;

    public CanvasPipelines(GraphicsDevice device, TextureFormat format)
    {
        _device = device;
        _format = format;
        CompiledShader vertex = SlangShaders.CompileWrapped(PlainVertexSource, "item", "vertex", samplerSpace: 0, uniformSpace: 1);
        _vertex = Shader.Create(device, vertex.Spirv, "main",
            new ShaderCreateInfo { Format = ShaderFormat.SPIRV, Stage = ShaderStage.Vertex, NumUniformBuffers = vertex.UniformBuffers });
        _plain = Make(SlangShaders.CompileEffectBody("plain", "float4 shade(ItemInput i) { return i.colour; }"));
    }

    /// <summary>The plain canvas fragment: vertex colour times the item's texture.</summary>
    public CanvasEffect Plain => _plain;

    /// <summary>A material's effect: its level shader code when it has some, else its shipped effect.</summary>
    public CanvasEffect Effect(CanvasMaterial? material)
    {
        if (material?.Source is not { } source)
            return Effect(material?.Shader ?? "", material?.Overlay ?? MaterialOverlay.None);

        // Keyed by the code, not the name: two slots may share a name, and an edit makes a new effect.
        string key = SourceKey(material, source);
        string? shadeWith = ShadeWith(material.Overlay);
        if (!_effects.TryGetValue(key, out CanvasEffect? effect) && !Built(key, material.Shader, material.Shader + "@code" + OverlayKey(material.Overlay), () => EffectLoader.Code(material.Shader, source, shadeWith), out effect))
            return _plain;

        return effect ?? _plain;
    }

    /// <summary>
    /// Whether a material's effect is made, so drawing it won't stall: asking for one that isn't compiles it off the
    /// frame, and a later ask finds it ready (the plain one standing in for one that doesn't compile).
    /// </summary>
    public bool Ready(CanvasMaterial material)
    {
        (string path, string? source, string? shadeWith) = (material.Shader, material.Source, ShadeWith(material.Overlay));
        if (source is null && path.Length == 0)
            return true;
        string key = source is null ? OverlayKey(material.Overlay) + path : SourceKey(material, source);
        if (_effects.ContainsKey(key))
            return true;
        string cached = path + (source is null ? "@shipped" : "@code") + OverlayKey(material.Overlay);
        _queue.Enqueue(key, path, () => Build(path, source is null ? EffectLoader.Shipped(path, shadeWith) : EffectLoader.Code(path, source, shadeWith), cached));
        if (!_queue.TryTake(key, out CanvasEffect? effect, wanted: false))
            return false;
        _effects[key] = effect;
        return true;
    }

    private static string SourceKey(CanvasMaterial material, string source) =>
        OverlayKey(material.Overlay) + source;

    private static string OverlayKey(MaterialOverlay overlay) =>
        overlay == MaterialOverlay.None ? "" : overlay + ":";

    /// <summary>The library function an overlay draws instead of shade; null for the effect itself.</summary>
    private static string? ShadeWith(MaterialOverlay overlay) => overlay switch
    {
        MaterialOverlay.Triangles => SlangShaders.TrianglesOverlay,
        MaterialOverlay.UvLines => SlangShaders.UvOverlay,
        _ => null,
    };

    /// <summary>The effect at a path in the game folder (entry point <c>shade</c>), or the plain one if it can't be built.</summary>
    public CanvasEffect Effect(string path, MaterialOverlay overlay = MaterialOverlay.None)
    {
        if (path.Length == 0)
            return _plain;

        string key = OverlayKey(overlay) + path;
        string? shadeWith = ShadeWith(overlay);
        if (!_effects.TryGetValue(key, out CanvasEffect? effect) && !Built(key, path, path + "@shipped" + OverlayKey(overlay), () => EffectLoader.Shipped(path, shadeWith), out effect))
            return _plain;

        return effect ?? _plain;
    }

    /// <summary>The engine's own stacks (the canvas, particles, screen mips): the frame can't draw without them, so it waits.</summary>
    private static bool Essential(string path) => path.StartsWith("Assets/Shaders/Engine/", StringComparison.Ordinal);

    /// <summary>
    /// Takes an effect off the queue once it is built (asking for it at the front if it wasn't asked for, or moving it
    /// there if it was); false while it is still building, and the caller draws plain. Shot runs wait for it.
    /// </summary>
    /// <param name="cached">The effect's name in the pipeline cache on disk: the same across edits, so a new version
    /// replaces the last.</param>
    private bool Built(string key, string label, string cached, Func<CompiledShader?> compile, out CanvasEffect? effect)
    {
        _queue.Enqueue(key, label, () => Build(label, compile(), cached), front: true);
        if (WaitForShaders || Essential(label))
            effect = _queue.Wait(key);
        else if (!_queue.TryTake(key, out effect))
            return false;
        _effects[key] = effect;
        return true;
    }

    private CanvasEffect? Build(string name, CompiledShader? compiled, string? cached = null)
    {
        try
        {
            DeviceLayer.Naming($"effect {name}");
            return compiled is null ? null : Make(compiled, cached);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Shader {name}: the GPU refused it; drawing plain.\n{exception.Message}");
            return null;
        }
    }

    private CanvasEffect Make(CompiledShader compiled, string? cached = null)
    {
        string? folder = cached is null ? null : PipelineDiskCache.Folder(cached, compiled);
        Shader shader = Shader.Create(_device, compiled.Spirv, "main", new ShaderCreateInfo
        {
            Format = ShaderFormat.SPIRV,
            Stage = ShaderStage.Fragment,
            NumSamplers = (uint)compiled.Samplers.Length,
            NumStorageBuffers = (uint)compiled.StorageBuffers,
            NumUniformBuffers = compiled.UniformBuffers,
        });
        Shader? vertex = compiled.Vertex is { } stage
            ? Shader.Create(_device, stage.Spirv, "main", new ShaderCreateInfo
            {
                Format = ShaderFormat.SPIRV,
                Stage = ShaderStage.Vertex,
                NumSamplers = (uint)stage.Samplers.Length,
                NumStorageBuffers = (uint)stage.StorageBuffers,
                NumUniformBuffers = stage.UniformBuffers,
            })
            : null;
        return new CanvasEffect(shader, compiled, vertex, EffectCompute.Passes(_device, compiled, folder), EffectCompute.Draws(_device, compiled))
        {
            CacheFolder = folder,
        };
    }

    /// <summary>
    /// Drops a level-code material's effect and its pipelines, for code that won't
    /// be drawn again (a live-edited shader's old version). SDL releases them once
    /// the GPU is done with them.
    /// </summary>
    public void Forget(CanvasMaterial material)
    {
        Forgotten?.Invoke(material);
        if (material.Source is not { } source)
            return;
        _queue.Forget(SourceKey(material, source));
        if (!_effects.Remove(SourceKey(material, source), out CanvasEffect? effect))
            return;

        Drop(effect);
    }

    /// <summary>
    /// Drops a shipped effect so its next draw compiles it again from its file,
    /// for one just saved over (the shader tool's thumbnails).
    /// </summary>
    public void Reload(string path)
    {
        foreach (MaterialOverlay overlay in Enum.GetValues<MaterialOverlay>())
        {
            _queue.Forget(OverlayKey(overlay) + path);
            if (_effects.Remove(OverlayKey(overlay) + path, out CanvasEffect? effect))
                Drop(effect);
        }
    }

    /// <summary>Frees an effect and every pipeline made with it.</summary>
    private static void Drop(CanvasEffect? effect) => effect?.Dispose();

    /// <summary>Raised when a material is forgotten, so what the renderer keeps for it (its state) can go too.</summary>
    public event Action<CanvasMaterial>? Forgotten;

    /// <summary>Compiles a material's effect and its pipeline now, so its first draw doesn't stall.</summary>
    public void Warm(CanvasMaterial material)
    {
        CanvasEffect effect = Effect(material);
        if (effect.Compiled.Build?.Alone == true)
            return;
        effect.ExitPipeline(_device, -1, material, SampleCount.One, _format, DepthFormat, _vertex);
        effect.ExitPipeline(_device, -1, material, MainSamples, _format, DepthFormat, _vertex);
    }

    /// <summary>
    /// Queues shipped effects to build behind the scenes with their exit pipelines; returns at once.
    /// With <paramref name="all"/> false (tools), queues only the canvas stack every frame draws; any other effect builds on demand.
    /// </summary>
    public void WarmShipped(bool all = true)
    {
        IEnumerable<string> paths;
        if (all)
        {
            string root = GamePaths.Full("Assets/Shaders");
            string library = Path.Combine(root, "Library");
            // The engine's own first: the frame waits on those.
            paths = ShaderStack.Under(root, skip: library)
                .Select(folder => "Assets/Shaders/" + Path.GetRelativePath(root, folder).Replace('\\', '/'))
                .OrderBy(path => !Essential(path));
        }
        else
        {
            paths = ["Assets/Shaders/Engine/canvas"];
        }

        Warm(paths);
    }

    /// <summary>Queues specific shipped effects to build behind the scenes with their exit pipelines.</summary>
    public void Warm(params IEnumerable<string> paths)
    {
        foreach (string path in paths)
        {
            if (_effects.ContainsKey(path) || path.StartsWith("Assets/Shaders/Spine", StringComparison.Ordinal))
                continue;
            _queue.Enqueue(path, path, () =>
            {
                using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span($"warm {path}");
                CanvasEffect? effect = Build(path, EffectLoader.Shipped(path, null), path + "@shipped");
                if (effect is not null && effect.Compiled.Build?.Alone != true)
                {
                    effect.ExitPipeline(_device, -1, null, SampleCount.One, _format, DepthFormat, _vertex);
                    effect.ExitPipeline(_device, -1, null, MainSamples, _format, DepthFormat, _vertex);
                }
                return effect;
            });
        }
    }

    /// <summary>The canvas blend modes, as fixed-function state.</summary>
    internal static ColorTargetBlendState Blend(BlendMode blend) => blend switch
    {
        BlendMode.Add => State(BlendOp.Add, BlendFactor.SrcAlpha, BlendFactor.One, BlendFactor.SrcAlpha, BlendFactor.One),
        BlendMode.Sub => State(BlendOp.ReverseSubtract, BlendFactor.SrcAlpha, BlendFactor.One, BlendFactor.SrcAlpha, BlendFactor.One),
        BlendMode.Mul => State(BlendOp.Add, BlendFactor.DstColor, BlendFactor.Zero, BlendFactor.DstAlpha, BlendFactor.Zero),
        BlendMode.Premultiplied => State(BlendOp.Add, BlendFactor.One, BlendFactor.OneMinusSrcAlpha, BlendFactor.One, BlendFactor.OneMinusSrcAlpha),
        // Mix: colour by source alpha, alpha accumulated as coverage.
        _ => State(BlendOp.Add, BlendFactor.SrcAlpha, BlendFactor.OneMinusSrcAlpha, BlendFactor.One, BlendFactor.OneMinusSrcAlpha),
    };

    /// <summary>A custom blend as it is: Core's enums carry SDL_GPU's numbers.</summary>
    internal static ColorTargetBlendState Blend(CustomBlend blend) => new()
    {
        EnableBlend = blend.Enabled,
        ColorBlendOp = (BlendOp)blend.ColorOp,
        AlphaBlendOp = (BlendOp)blend.AlphaOp,
        SrcColorBlendFactor = (BlendFactor)blend.SrcColor,
        DstColorBlendFactor = (BlendFactor)blend.DstColor,
        SrcAlphaBlendFactor = (BlendFactor)blend.SrcAlpha,
        DstAlphaBlendFactor = (BlendFactor)blend.DstAlpha,
        EnableColorWriteMask = true,
        ColorWriteMask = (ColorComponentFlags)blend.Write,
    };

    private static ColorTargetBlendState State(BlendOp op, BlendFactor src, BlendFactor dst, BlendFactor srcAlpha, BlendFactor dstAlpha) => new()
    {
        EnableBlend = true,
        ColorBlendOp = op,
        AlphaBlendOp = op,
        SrcColorBlendFactor = src,
        DstColorBlendFactor = dst,
        SrcAlphaBlendFactor = srcAlpha,
        DstAlphaBlendFactor = dstAlpha,
    };

    public void Dispose()
    {
        _queue.Dispose();
        foreach (CanvasEffect? effect in _effects.Values)
            effect?.Dispose();
        _plain.Dispose();
        _vertex.Dispose();
    }
}
