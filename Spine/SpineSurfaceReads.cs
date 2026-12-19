using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// The <c>pool Surface</c> images asked back (<see cref="IGpuBridge.RequestSurface"/>), as <see cref="SpineBuffers"/> does
/// buffers: each copied after the frame it was asked in and handed over once that frame's fence is done, never a GPU wait.
/// One bigger than <see cref="SurfaceImage.MostWidth"/> by <see cref="SurfaceImage.MostHeight"/> is first drawn smaller on
/// the GPU (nearest texel, so every value is one the surface holds).
/// </summary>
internal sealed class SpineSurfaceReads(GraphicsDevice device) : IDisposable
{
    private sealed record Requested(SurfaceImage Image, long Frame, TransferBuffer Bytes, Texture? Small);

    private readonly List<Requested> _requested = [];

    /// <summary>Copies each image asked for that <paramref name="drawn"/> finds, as this frame left it.</summary>
    public void Copy(CommandBuffer cmd, IReadOnlyList<(string Pool, int Index)> requested, Func<string, int, Texture?> drawn, long frameIndex)
    {
        foreach ((string pool, int index) in requested)
        {
            if (drawn(pool, index) is not { } surface)
                continue;
            (uint width, uint height) = Fit(surface.Width, surface.Height);
            Texture from = surface;
            Texture? small = null;
            DeviceLayer.Barrier(cmd);
            if (width != surface.Width || height != surface.Height)
            {
                small = SpineAlloc.Texture2D(device, "spine:surface-read", $"the smaller {pool}[{index}] read back", width, height, surface.Format,
                    TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
                cmd.Blit(surface, small, Filter.Nearest);
                from = small;
            }
            uint size = (uint)SpineSurfaceMatch.LevelBytes(surface.Format, width, height);
            TransferBuffer bytes = SpineAlloc.Transfer(device, "spine:surface-readback", $"the readback of {pool}[{index}]", TransferBufferUsage.Download, size);
            CopyPass copy = cmd.BeginCopyPass();
            copy.DownloadFromTexture(
                new TextureRegion { Texture = from.Handle, W = width, H = height, D = 1 },
                new TextureTransferInfo { TransferBuffer = bytes.Handle, PixelsPerRow = width, RowsPerLayer = height });
            cmd.EndCopyPass(copy);
            DeviceLayer.BindlessReady(cmd, surface, storage: false);
            _requested.Add(new Requested(new SurfaceImage(pool, index, (int)width, (int)height, (int)surface.Width, (int)surface.Height, Texels(surface.Format), []),
                frameIndex, bytes, small));
        }
    }

    /// <summary>Hands over each image copied in a frame the GPU has finished.</summary>
    public void Drain(long newestCompletedFrame, IGpuBridgeBackend bridge)
    {
        for (int i = 0; i < _requested.Count; i++)
        {
            Requested requested = _requested[i];
            if (requested.Frame > newestCompletedFrame)
                continue;
            byte[] texels = requested.Bytes.Map<byte>(cycle: false).ToArray();
            requested.Bytes.Unmap();
            bridge.PublishSurface(requested.Image with { Texels = texels });
            Free(requested);
            _requested.RemoveAt(i--);
        }
    }

    /// <summary>The size an image is read back at: its own, or as much of the most as keeps its shape.</summary>
    private static (uint Width, uint Height) Fit(uint width, uint height)
    {
        float scale = Math.Min(1f, Math.Min(SurfaceImage.MostWidth / (float)width, SurfaceImage.MostHeight / (float)height));
        return scale >= 1f ? (width, height) : (Math.Max(1u, (uint)(width * scale)), Math.Max(1u, (uint)(height * scale)));
    }

    private static SurfaceTexels Texels(TextureFormat format) => format switch
    {
        TextureFormat.R8G8B8A8Unorm => SurfaceTexels.Rgba8,
        TextureFormat.R32G32B32A32Float => SurfaceTexels.Rgba32F,
        TextureFormat.R16G16Float => SurfaceTexels.Rg16F,
        TextureFormat.R32Float => SurfaceTexels.R32F,
        _ => SurfaceTexels.Rgba16F,
    };

    private static void Free(Requested requested)
    {
        requested.Bytes.Dispose();
        requested.Small?.Dispose();
    }

    public void Dispose()
    {
        _requested.ForEach(Free);
        _requested.Clear();
    }
}
