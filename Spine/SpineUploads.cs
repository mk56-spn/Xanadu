using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A frame's CPU→GPU writes for the Spine, gathered into one growing staging buffer and recorded in one copy pass
/// (<see cref="Flush"/>). Cycles the transfer buffer each frame, so the GPU never reads one being written.
/// </summary>
internal sealed class SpineUploads(GraphicsDevice device) : IDisposable
{
    private readonly record struct BufferWrite(Buffer Target, uint Offset, uint From, uint Size);
    private readonly record struct TextureWrite(Texture Target, uint Layer, uint Width, uint Height, uint From);

    private readonly List<BufferWrite> _buffers = [];
    private readonly List<TextureWrite> _textures = [];
    private readonly List<Buffer> _touch = [];
    private TransferBuffer? _sink;
    private byte[] _bytes = new byte[4096];
    private uint _used;
    private TransferBuffer? _staging;

    public void Add(Buffer target, uint offset, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
            return;
        _buffers.Add(new BufferWrite(target, offset, Append(bytes), (uint)bytes.Length));
    }

    /// <summary>
    /// A buffer the GPU reaches only by its address, read once by SDL so SDL counts it as holding data. SDL moves a
    /// buffer to new memory when it defragments, and copies the contents only of a buffer it has used itself; one it
    /// has never touched would come back empty, the world or a list wiped while the Spine runs on.
    /// </summary>
    public void Touch(Buffer target) => _touch.Add(target);

    public void AddTexture(Texture target, uint layer, uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        if (pixels.Length == 0)
            return;
        _textures.Add(new TextureWrite(target, layer, width, height, Append(pixels)));
    }

    public void Flush(CommandBuffer cmd)
    {
        TouchAll(cmd);
        if (_used == 0)
            return;

        if (_staging is null || _staging.Size < _used)
        {
            _staging?.Dispose();
            _staging = TransferBuffer.Create<byte>(device, TransferBufferUsage.Upload, Math.Max(_used, (uint)_bytes.Length));
        }

        _bytes.AsSpan(0, (int)_used).CopyTo(_staging.Map<byte>(cycle: true));
        _staging.Unmap();

        CopyPass copy = cmd.BeginCopyPass();
        foreach (BufferWrite w in _buffers)
            copy.UploadToBuffer(
                new TransferBufferLocation { TransferBuffer = _staging.Handle, Offset = w.From },
                new BufferRegion { Buffer = w.Target.Handle, Offset = w.Offset, Size = w.Size },
                cycle: false);
        foreach (TextureWrite w in _textures)
            copy.UploadToTexture(
                new TextureTransferInfo { TransferBuffer = _staging.Handle, Offset = w.From, PixelsPerRow = w.Width, RowsPerLayer = w.Height },
                new TextureRegion { Texture = w.Target.Handle, Layer = w.Layer, W = w.Width, H = w.Height, D = 1 },
                cycle: false);
        cmd.EndCopyPass(copy);

        _buffers.Clear();
        _textures.Clear();
        _used = 0;
    }

    private void TouchAll(CommandBuffer cmd)
    {
        if (_touch.Count == 0)
            return;
        uint bytes = (uint)_touch.Count * 4u;
        if (_sink is null || _sink.Size < bytes)
        {
            _sink?.Dispose();
            _sink = TransferBuffer.Create<byte>(device, TransferBufferUsage.Download, bytes);
        }

        CopyPass copy = cmd.BeginCopyPass();
        for (int i = 0; i < _touch.Count; i++)
            copy.DownloadFromBuffer(new BufferRegion { Buffer = _touch[i].Handle, Offset = 0, Size = 4 },
                new TransferBufferLocation { TransferBuffer = _sink.Handle, Offset = (uint)i * 4u });
        cmd.EndCopyPass(copy);
        _touch.Clear();
    }

    /// <summary>Copies bytes in at a 16-byte boundary (texture rows want alignment); where they start.</summary>
    private uint Append(ReadOnlySpan<byte> bytes)
    {
        uint at = (_used + 15u) & ~15u;
        uint end = at + (uint)bytes.Length;
        if (end > _bytes.Length)
            Array.Resize(ref _bytes, (int)Math.Max(end, (uint)_bytes.Length * 2));
        bytes.CopyTo(_bytes.AsSpan((int)at));
        _used = end;
        return at;
    }

    public void Dispose()
    {
        _staging?.Dispose();
        _sink?.Dispose();
    }
}
