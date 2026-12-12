using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Spine.Device;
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
    private readonly List<int> _order = [];
    private readonly List<BufferWrite> _runs = [];
    private bool _joined;
    private Comparison<int>? _byPlace;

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

        uint total = _used + Join();
        if (_staging is null || _staging.Size < total)
        {
            _staging?.Dispose();
            _staging = TransferBuffer.Create<byte>(device, TransferBufferUsage.Upload, Math.Max(total, (uint)_bytes.Length));
        }

        Span<byte> staged = _staging.Map<byte>(cycle: true);
        _bytes.AsSpan(0, (int)_used).CopyTo(staged);
        _runs.Clear();
        uint packed = _used;
        for (int r = 0; r < _order.Count;)
        {
            BufferWrite first = _buffers[_order[r]];
            int end = r + 1;
            while (_joined && end < _order.Count && Follows(_buffers[_order[end - 1]], _buffers[_order[end]]))
                end++;
            if (end == r + 1)
                _runs.Add(new BufferWrite(first.Target, first.Offset, first.From, first.Size));
            else
            {
                uint from = packed;
                for (int i = r; i < end; i++)
                {
                    BufferWrite part = _buffers[_order[i]];
                    _bytes.AsSpan((int)part.From, (int)part.Size).CopyTo(staged[(int)packed..]);
                    packed += part.Size;
                }
                _runs.Add(new BufferWrite(first.Target, first.Offset, from, packed - from));
            }
            r = end;
        }
        _staging.Unmap();

        // The copies write apart: one barrier ahead of them all, not the device layer's before each (the caller's after).
        DeviceLayer.Barrier(cmd);
        DeviceLayer.AutoSync(cmd, false);
        CopyPass copy = cmd.BeginCopyPass();
        foreach (BufferWrite w in _runs)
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
        DeviceLayer.AutoSync(cmd, true);

        _buffers.Clear();
        _textures.Clear();
        _used = 0;
    }

    /// <summary>
    /// Orders the buffer writes so each buffer's come together by offset, for <see cref="Flush"/> to send a run that
    /// meets end to end as one copy (SDL fences every copy on its own); the bytes the joined runs take. Writes that
    /// overlap keep the order they came in and join nothing, so the last one still wins.
    /// </summary>
    private uint Join()
    {
        _order.Clear();
        for (int i = 0; i < _buffers.Count; i++)
            _order.Add(i);
        _order.Sort(_byPlace ??= ByPlace);
        _joined = true;
        uint bytes = 0;
        for (int i = 1; i < _order.Count; i++)
        {
            BufferWrite a = _buffers[_order[i - 1]], b = _buffers[_order[i]];
            if (a.Target == b.Target && b.Offset < a.Offset + a.Size)
                _joined = false;
            bytes += a.Size;
        }
        if (_joined)
            return bytes + (_order.Count > 0 ? _buffers[_order[^1]].Size : 0u);
        _order.Sort();
        return 0;
    }

    private int ByPlace(int x, int y)
    {
        BufferWrite a = _buffers[x], b = _buffers[y];
        int by = a.Target.Handle.CompareTo(b.Target.Handle);
        if (by == 0)
            by = a.Offset.CompareTo(b.Offset);
        return by != 0 ? by : x.CompareTo(y);
    }

    private static bool Follows(BufferWrite a, BufferWrite b) => a.Target == b.Target && b.Offset == a.Offset + a.Size;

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
