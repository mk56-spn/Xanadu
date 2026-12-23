using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;
using XSlang.Compiler;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A world's pooled Surfaces (mips, depth, History) with set-4 bindless handles, its uploaded named textures, the
/// target it draws final frames into and its backdrop mip pyramid for Pass Epochs (Docs/xslang/spine.md §8).
/// </summary>
internal sealed class SpineSurfaces : IDisposable
{
    /// <summary>The final frame's depth format.</summary>
    public const TextureFormat FinalDepth = TextureFormat.D32FloatS8Uint;

    private readonly GraphicsDevice _device;
    private readonly SpinePlan _plan;
    private readonly SpineRetire _retire;
    private readonly SpineUploads _uploads;
    private readonly Buffer _worldMeta;
    private readonly Dictionary<string, Texture?[]> _surfacePools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture?[]> _surfaceDepthPools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _historyFlipped = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture> _namedTextures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, uint> _namedIndices = new(StringComparer.Ordinal);
    private readonly List<Texture> _uploadedTextures = [];
    private readonly uint[] _surfaceSampled = new uint[SpinePlan.MaxSurfaces];
    private readonly uint[] _surfaceStorage = new uint[SpinePlan.MaxSurfaces];
    private bool _surfaceTablesDirty = true;

    private Texture? _finalFrame;
    private Texture? _finalDepth;
    private Texture? _backdropMipTexture;
    private uint _backdropWidth, _backdropHeight;
    private int _finalFrameSamples = 1;

    public SpineSurfaces(GraphicsDevice device, SpinePlan plan, SpineRetire retire, SpineUploads uploads, Buffer worldMeta)
    {
        (_device, _plan, _retire, _uploads, _worldMeta) = (device, plan, retire, uploads, worldMeta);
        foreach (SpineSurfacePool sp in _plan.SurfacePools)
        {
            int slots = sp.History ? sp.Count * 2 : sp.Count;
            _surfacePools[sp.Name] = new Texture?[slots];
            if (sp.DepthStencil)
                _surfaceDepthPools[sp.Name] = new Texture?[slots];
            if (sp.History)
                _historyFlipped[sp.Name] = false;
        }
    }

    public Texture? FinalFrame => _finalFrame;
    public int FinalFrameSamples => _finalFrameSamples;

    /// <summary>The pool's textures: both halves of a History pool, half 0 then half 1; null before a frame created them.</summary>
    public Texture?[]? Slots(string name) => _surfacePools.GetValueOrDefault(name);

    /// <summary>Whether a History pool's halves are swapped for the frame running: true picks half 1 as the draw target.</summary>
    public bool HistoryFlipped(string name) => _historyFlipped.GetValueOrDefault(name);

    /// <summary>Image <paramref name="index"/> of the pool as this frame's passes leave it (a History pool's current half); null when there is none.</summary>
    public Texture? Drawn(string name, int index)
    {
        if (Slots(name) is not { } slots)
            return null;
        int count = _historyFlipped.ContainsKey(name) ? slots.Length / 2 : slots.Length;
        return index < count ? slots[HistoryFlipped(name) ? count + index : index] : null;
    }

    /// <summary>Sets a History pool's parity (a snapshot or carry put back); the surface tables follow on the next frame.</summary>
    public void SetHistoryFlipped(string name, bool flipped)
    {
        if (!_historyFlipped.TryGetValue(name, out bool was) || was == flipped)
            return;
        _historyFlipped[name] = flipped;
        if (_surfacePools.TryGetValue(name, out Texture?[]? arr) && arr.Length > 0 && arr[0] is not null)
            RefreshHistoryTables();
    }

    public void FlipHistorySlots()
    {
        foreach (string key in _historyFlipped.Keys)
            _historyFlipped[key] = !_historyFlipped[key];
        if (_historyFlipped.Count > 0)
            RefreshHistoryTables();
    }

    /// <summary>Re-binds the sampled and storage tables of every History pool for the current parity.</summary>
    private void RefreshHistoryTables()
    {
        uint nextSurfId = 1u;
        foreach (SpineSurfacePool sp in _plan.SurfacePools)
        {
            uint count = (uint)Math.Max(1, sp.Count);
            if (sp.History)
                BindPoolTables(sp, nextSurfId);
            nextSurfId += count;
        }
    }

    public void StageTables()
    {
        if (!_surfaceTablesDirty)
            return;
        _surfaceTablesDirty = false;
        _uploads.Add(_worldMeta, (uint)_plan.SurfaceTablesOffset, MemoryMarshal.AsBytes(_surfaceSampled.AsSpan()));
        _uploads.Add(_worldMeta, (uint)(_plan.SurfaceTablesOffset + 4 * SpinePlan.MaxSurfaces), MemoryMarshal.AsBytes(_surfaceStorage.AsSpan()));
    }

    public void ReadyUploaded(CommandBuffer cmd)
    {
        foreach (Texture tex in _uploadedTextures)
            DeviceLayer.BindlessReady(cmd, tex, storage: false);
        _uploadedTextures.Clear();
    }

    public void BindFinalFrame(CommandBuffer cmd, Texture swapchainTarget, int samples)
    {
        _finalFrame = swapchainTarget;
        _finalFrameSamples = samples == 4 ? 4 : 1;
        EnsurePoolTextures(cmd, swapchainTarget.Width, swapchainTarget.Height);

        // The final frame's own depth, cleared each frame even over another renderer's frame: what the opaque pre-pass
        // and the ordered draws test against, so a fill drawn early is never painted over by what lies under it.
        SampleCount count = _finalFrameSamples == 4 ? SampleCount.Four : SampleCount.One;
        if (_finalDepth is { } had && had.Width == swapchainTarget.Width && had.Height == swapchainTarget.Height && had.SampleCount == count)
            return;
        _retire.Defer(_finalDepth);
        _finalDepth = SpineAlloc.Texture2D(_device, "spine:FinalFrame.depth", "the FinalFrame depth texture", swapchainTarget.Width,
            swapchainTarget.Height, FinalDepth, TextureUsageFlags.DepthStencilTarget, samples: count);
    }

    public IReadOnlyList<SurfacePassPlan> BuildPasses(bool over)
    {
        if (_finalFrame is null)
            return [];

        bool hasBackdropReader = false;
        foreach (FragmentShaderEntry frag in _plan.Shaders.Fragments)
            hasBackdropReader |= frag.ReadsBackdrop;

        uint backdropIdx = 0u;
        if (hasBackdropReader)
        {
            EnsureBackdropMipTexture(_finalFrame.Width, _finalFrame.Height);
            backdropIdx = _backdropMipTexture is not null ? DeviceLayer.BindlessSampled(_backdropMipTexture) : 0u;
        }

        return SpineSurfaceGraph.Build(_plan, _surfacePools, _surfaceDepthPools, _historyFlipped, _finalFrame, _finalDepth, _backdropMipTexture, backdropIdx, over);
    }

    public void UploadTextures(IGpuBridgeBackend bridge, IReadOnlyList<StagedTexture> textures)
    {
        foreach (StagedTexture st in textures)
        {
            if (st.Pixels.Length == 0) continue;
            uint neededLayers = (uint)Math.Max(st.LayerCount, st.Layer + 1);
            bool isArray = neededLayers > 1u;
            if (!_namedTextures.TryGetValue(st.Name, out Texture? tex)
                || tex.Width != (uint)st.Width
                || tex.Height != (uint)st.Height
                || tex.LayerCountOrDepth < neededLayers
                || (isArray && tex.Type != TextureType.TwoDimensionalArray))
            {
                _retire.Defer(tex);
                tex = isArray
                    ? SpineAlloc.Texture2DArray(_device, $"spine:tex:{st.Name}", $"texture {st.Name}", (uint)st.Width, (uint)st.Height, neededLayers,
                        TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.Sampler)
                    : SpineAlloc.Texture2D(_device, $"spine:tex:{st.Name}", $"texture {st.Name}", (uint)st.Width, (uint)st.Height,
                        TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.Sampler);
                _namedTextures[st.Name] = tex;
            }
            uint index = isArray ? DeviceLayer.BindlessSampledArray(tex) : DeviceLayer.BindlessSampled(tex);
            _namedIndices[st.Name] = index;
            bridge.PublishTextureIndex(st.Name, index);

            _uploads.AddTexture(tex, (uint)st.Layer, (uint)st.Width, (uint)st.Height, st.Pixels.Span);
            _uploadedTextures.Add(tex);
        }
    }

    /// <summary>
    /// Refreshes bindless indices for named textures each frame: SDL can move a texture to a new VkImage when it
    /// defragments memory (e.g. during a world buffer grow), invalidating the old slot. Returns the new font index if the font moved.
    /// </summary>
    public uint? RefreshNamedTextures(IGpuBridgeBackend bridge)
    {
        uint? movedFont = null;
        foreach ((string name, Texture tex) in _namedTextures)
        {
            uint now = tex.Type == TextureType.TwoDimensionalArray ? DeviceLayer.BindlessSampledArray(tex) : DeviceLayer.BindlessSampled(tex);
            if (_namedIndices.TryGetValue(name, out uint was) && was == now)
                continue;
            _namedIndices[name] = now;
            bridge.PublishTextureIndex(name, now);
            if (name == SpineFontStrip.Texture)
                movedFont = now;
        }
        return movedFont;
    }

    private void EnsurePoolTextures(CommandBuffer cmd, uint screenW, uint screenH)
    {
        uint nextSurfId = 1u;
        foreach (SpineSurfacePool sp in _plan.SurfacePools)
        {
            Texture?[] arr = _surfacePools[sp.Name];
            uint w = sp.ScreenSized ? Math.Max(1u, screenW) : (uint)Math.Max(1, sp.Width);
            uint h = sp.ScreenSized ? Math.Max(1u, screenH) : (uint)Math.Max(1, sp.Height);
            TextureFormat fmt = SpineSurfaceMatch.ParseFormat(sp.Format);
            uint mips = (uint)Math.Max(1, sp.Mips);
            int count = Math.Max(1, sp.Count);

            bool made = false;
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] is not { } existing || existing.Width != w || existing.Height != h)
                {
                    _retire.Defer(arr[i]);
                    arr[i] = SpineAlloc.Texture2D(_device, $"spine:{sp.Name}[{i}]", $"surface pool {sp.Name}[{i}]", w, h, fmt,
                        TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler | TextureUsageFlags.ComputeStorageRead | TextureUsageFlags.ComputeStorageWrite, levels: mips);
                    ClearCreated(cmd, arr[i]!);
                    made = true;
                }
            }

            // SDL's allocator can move a texture to a new VkImage (defragmenting memory when a bigger one is made);
            // asking every frame picks the new image up and keeps the surface tables pointing at its bindless views.
            BindPoolTables(sp, nextSurfId);

            if (sp.DepthStencil && _surfaceDepthPools.TryGetValue(sp.Name, out Texture?[]? depthArr))
            {
                for (int i = 0; i < depthArr.Length; i++)
                {
                    if (depthArr[i] is { } existing && existing.Width == w && existing.Height == h)
                        continue;
                    _retire.Defer(depthArr[i]);
                    depthArr[i] = SpineAlloc.Texture2D(_device, $"spine:{sp.Name}[{i}].depth", $"surface pool {sp.Name}[{i}] depth", w, h,
                        TextureFormat.D32FloatS8Uint, TextureUsageFlags.DepthStencilTarget | TextureUsageFlags.Sampler);
                }
            }
            nextSurfId += (uint)Math.Max(1, sp.Count);
        }
    }

    /// <summary>Clears a freshly made pool texture to zero texels on <paramref name="cmd"/>: a new world's surfaces start clear.</summary>
    private static void ClearCreated(CommandBuffer cmd, Texture texture)
    {
        for (uint level = 0; level < texture.LevelCount; level++)
        {
            RenderPass pass = cmd.BeginRenderPass(new ColorTargetInfo
            {
                Texture = texture.Handle,
                MipLevel = level,
                LoadOp = LoadOp.Clear,
                StoreOp = StoreOp.Store,
                ClearColor = new MoonWorks.Graphics.Color(0, 0, 0, 0),
            });
            cmd.EndRenderPass(pass);
        }
        DeviceLayer.BindlessReady(cmd, texture, storage: false);
    }

    /// <summary>
    /// Binds the pool's entities in the surface tables: a History pool's samples read the last frame's half (the
    /// history half) while its passes draw into the current half; any other pool's sample and storage are its slots.
    /// </summary>
    private void BindPoolTables(SpineSurfacePool sp, uint firstSurfId)
    {
        if (!_surfacePools.TryGetValue(sp.Name, out Texture?[]? arr))
            return;
        int count = Math.Max(1, sp.Count);
        bool flipped = sp.History && _historyFlipped.GetValueOrDefault(sp.Name);
        int current = flipped ? count : 0;
        int history = flipped ? 0 : count;
        for (int i = 0; i < count; i++)
        {
            uint surfId = firstSurfId + (uint)i;
            if (surfId >= SpinePlan.MaxSurfaces)
                break;
            Texture? sampled = sp.History ? arr[history + i] : arr[i];
            Texture? storage = sp.History ? arr[current + i] : arr[i];
            if (sampled is null || storage is null)
                continue;
            uint sampledIdx = DeviceLayer.BindlessSampled(sampled);
            uint storageIdx = DeviceLayer.BindlessStorage(storage);
            if (_surfaceSampled[surfId] != sampledIdx || _surfaceStorage[surfId] != storageIdx)
            {
                (_surfaceSampled[surfId], _surfaceStorage[surfId]) = (sampledIdx, storageIdx);
                _surfaceTablesDirty = true;
            }
        }
    }

    /// <summary>The backdrop pyramid: the target's size, each side at least <see cref="SpineBackdropCodegen.Least"/>, every level.</summary>
    private void EnsureBackdropMipTexture(uint w, uint h)
    {
        w = Math.Max(w, (uint)SpineBackdropCodegen.Least);
        h = Math.Max(h, (uint)SpineBackdropCodegen.Least);
        if (_backdropMipTexture is not null && _backdropWidth == w && _backdropHeight == h)
            return;
        _retire.Defer(_backdropMipTexture);
        (_backdropWidth, _backdropHeight) = (w, h);
        _backdropMipTexture = SpineAlloc.Texture2D(_device, "spine:backdrop_mips", "the backdrop mip pyramid", w, h,
            TextureFormat.R16G16B16A16Float, TextureUsageFlags.Sampler | TextureUsageFlags.ComputeStorageRead | TextureUsageFlags.ComputeStorageWrite,
            levels: SpineBackdropCodegen.Levels);
    }

    public void Dispose()
    {
        _backdropMipTexture?.Dispose();
        _finalDepth?.Dispose();
        foreach (Texture?[] arr in _surfacePools.Values) foreach (Texture? t in arr) t?.Dispose();
        foreach (Texture?[] arr in _surfaceDepthPools.Values) foreach (Texture? t in arr) t?.Dispose();
        foreach (Texture t in _namedTextures.Values) t.Dispose();
    }
}
