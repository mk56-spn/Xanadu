using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MoonWorks.Graphics;
using SDL3;
using Xanadu.Core.Rendering;
using Xanadu.Core.Storage;
using Xanadu.Ui.Systems.Canvas;
using Texture = MoonWorks.Graphics.Texture;
using Xanadu.Spine.Device;

namespace Xanadu.Rendering;

/// <summary>
/// The host's <see cref="ITextureServer"/> (Docs/host.md §5.7):
/// uploads pixels into GPU textures the renderer draws by id, with mipmaps
/// made on the GPU, and loads image files through IRO.
/// </summary>
internal sealed class HostTextures : ITextureServer
{
    private readonly GraphicsDevice _device;
    private readonly CanvasTree _tree;
    private readonly CanvasRenderer _renderer;
    private readonly Dictionary<string, Handle> _loaded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, uint> _bindless = new(StringComparer.Ordinal);

    public HostTextures(GraphicsDevice device, CanvasTree tree, CanvasRenderer renderer)
    {
        _device = device;
        _tree = tree;
        _renderer = renderer;
        Gpu.ShaderParams.ResolveAsset = LoadBindless;
    }

    /// <summary>Loads <paramref name="path"/> if needed and returns its global bindless sampled-image slot (1..4095), or 0.</summary>
    public uint LoadBindless(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !DeviceLayer.Bindless)
            return 0;
        if (_bindless.TryGetValue(path, out uint slot))
            return slot;
        Handle rid = Load(path);
        if (rid.Id != 0 && _renderer.Textures.TryGetValue(rid.Id, out Texture? gpu))
            slot = DeviceLayer.BindlessSampled(gpu);
        _bindless[path] = slot;
        return slot;
    }

    private const uint IconCacheVersion = 1;

    private static RasterImage LoadSvgCached(string file)
    {
        byte[] raw = File.ReadAllBytes(file);
        string? cache = SvgCachePath(raw);
        if (cache is not null && TryReadIcon(cache) is { } cached)
            return cached;
        RasterImage rendered = SvgRaster.Render(Encoding.UTF8.GetString(raw), 1f);
        if (cache is not null)
            TryWriteIcon(cache, rendered);
        return rendered;
    }

    private static string? SvgCachePath(byte[] svgBytes)
    {
        try
        {
            string hash = Convert.ToHexString(SHA256.HashData(svgBytes))[..16].ToLowerInvariant();
            return GamePaths.Full($"user://icon_cache/svg_v{IconCacheVersion}_{hash}.bin");
        }
        catch
        {
            return null;
        }
    }

    private static RasterImage? TryReadIcon(string path)
    {
        if (!File.Exists(path))
            return null;
        try
        {
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 12)
                return null;
            ReadOnlySpan<byte> span = data;
            if (MemoryMarshal.Read<uint>(span) != IconCacheVersion)
                return null;
            int w = MemoryMarshal.Read<int>(span[4..]);
            int h = MemoryMarshal.Read<int>(span[8..]);
            if (w <= 0 || h <= 0 || data.Length != 12 + w * h * 4)
                return null;
            return new RasterImage(w, h, span[12..].ToArray());
        }
        catch
        {
            return null;
        }
    }

    private static void TryWriteIcon(string path, RasterImage image)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + $".{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            using (var fs = File.Create(tmp))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(IconCacheVersion);
                bw.Write(image.Width);
                bw.Write(image.Height);
                bw.Write(image.Pixels);
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Non-fatal: next boot will simply re-rasterize.
        }
    }

    public Handle Create(int width, int height, byte[] pixels, bool mipmaps)
    {
        if (width <= 0 || height <= 0 || pixels.Length < width * height * 4)
            return default;

        Handle rid = _tree.MintHandle();
        _renderer.Textures[rid.Id] = Upload(width, height, pixels.AsSpan(0, width * height * 4), TextureFormat.R8G8B8A8Unorm, 4, mipmaps);
        return rid;
    }

    public Handle CreateFloat(int width, int height, float[] values)
    {
        if (width <= 0 || height <= 0 || values.Length < width * height * 4)
            return default;

        Handle rid = _tree.MintHandle();
        _renderer.Textures[rid.Id] = Upload(
            width, height, System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan(0, width * height * 4)),
            TextureFormat.R32G32B32A32Float, 16, mipmaps: false);
        return rid;
    }

    public unsafe Handle Load(string path)
    {
        if (path.Length == 0)
            return default;
        if (_loaded.TryGetValue(path, out Handle known))
            return known;

        Handle rid = default;
        string file = GamePaths.Full(path);
        if (File.Exists(file) && file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            // At the document's own size, as Godot's SVG import (scale 1) made it.
            try
            {
                RasterImage image = LoadSvgCached(file);
                rid = Create(image.Width, image.Height, image.Pixels, mipmaps: true);
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException)
            {
                Console.Error.WriteLine($"SVG {path}: {exception.Message}");
            }
        }
        else if (File.Exists(file))
        {
            byte* data = ImageUtils.GetPixelDataFromBytes(File.ReadAllBytes(file), out uint width, out uint height, out uint size);
            if (data is not null)
            {
                byte[] pixels = new byte[size];
                Marshal.Copy((IntPtr)data, pixels, 0, (int)size);
                ImageUtils.FreeBufferData((IntPtr)data);
                rid = Create((int)width, (int)height, pixels, mipmaps: true);
            }
        }

        if (rid.Id == 0)
            Console.Error.WriteLine($"Texture {path} could not be loaded.");
        _loaded[path] = rid;
        return rid;
    }

    public void Free(Handle texture)
    {
        if (_renderer.Textures.Remove(texture.Id, out Texture? gpu))
            gpu.Dispose();
    }

    private Texture Upload(int width, int height, ReadOnlySpan<byte> pixels, TextureFormat format, int texelBytes, bool mipmaps)
    {
        uint levels = mipmaps ? (uint)Math.Floor(Math.Log2(Math.Max(width, height))) + 1 : 1;
        // Images stay colour targets as they always were (mipmaps blit); plain float data is only ever read.
        TextureUsageFlags usage = format == TextureFormat.R8G8B8A8Unorm
            ? TextureUsageFlags.Sampler | TextureUsageFlags.ColorTarget
            : TextureUsageFlags.Sampler;
        Texture texture = Texture.Create2D(_device, "image", (uint)width, (uint)height, format, usage, levels);

        using var transfer = TransferBuffer.Create<byte>(_device, TransferBufferUsage.Upload, (uint)(width * height * texelBytes));
        pixels.CopyTo(transfer.Map<byte>(false));
        transfer.Unmap();
        CommandBuffer commands = _device.AcquireCommandBuffer();
        CopyPass copy = commands.BeginCopyPass();
        copy.UploadToTexture(new TextureTransferInfo(transfer), new TextureRegion(texture) { W = (uint)width, H = (uint)height }, false);
        commands.EndCopyPass(copy);
        if (levels > 1)
            SDL.SDL_GenerateMipmapsForGPUTexture(commands.Handle, texture.Handle);
        DeviceLayer.BindlessReady(commands, texture, storage: false);
        // No wait: what draws with it is submitted after, and SDL_GPU runs submissions in order. Waiting here held the
        // frame until the GPU had finished everything queued ahead (150 ms for the first icon).
        _device.Submit(commands);
        return texture;
    }
}
