using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Rendering.Spine;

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
    private byte[] _bytes = new byte[4096];
    private uint _used;
    private TransferBuffer? _staging;

    public void Add(Buffer target, uint offset, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
            return;
        _buffers.Add(new BufferWrite(target, offset, Append(bytes), (uint)bytes.Length));
    }

    public void AddTexture(Texture target, uint layer, uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        if (pixels.Length == 0)
            return;
        _textures.Add(new TextureWrite(target, layer, width, height, Append(pixels)));
    }

    public void Flush(CommandBuffer cmd)
    {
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

    public void Dispose() => _staging?.Dispose();
}
