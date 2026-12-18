using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// A frame's CPU→GPU writes for the Spine, gathered into one staging buffer (<see cref="Flush"/>). Buffer writes reach the
/// GPU by one dispatch reading that buffer in place (SpineUploadCodegen): a copy each cost SDL a fence of its own.
/// Textures still go in a copy pass. The staging buffers take turns, so the GPU never reads one being written.
/// </summary>
internal sealed class SpineUploads(GraphicsDevice device, SpineRetire retire) : IDisposable
{
    private readonly record struct BufferWrite(Buffer Target, uint Offset, uint From, uint Size);
    private readonly record struct TextureWrite(Texture Target, uint Layer, uint Mip, uint Width, uint Height, uint From);

    /// <summary>Staging buffers in turn: more than the frames the device keeps in flight (SpineReadbackRing's depth too).</summary>
    private const int Turns = SpineReadbackRing.RingDepth;

    private const uint ChunkBytes = SpineUploadCodegen.ChunkWords * 4u, EntryBytes = SpineUploadCodegen.ChunkEntryWords * 4u;

    private readonly List<BufferWrite> _buffers = [];
    private readonly List<TextureWrite> _textures = [];
    private readonly List<Buffer> _touch = [];
    private TransferBuffer? _sink;
    private byte[] _bytes = new byte[4096];
    private uint _used;
    private readonly TransferBuffer?[] _staging = new TransferBuffer?[Turns];
    private int _turn;

    /// <summary>
    /// Writes <paramref name="bytes"/> at <paramref name="offset"/>, a word at a time on the GPU, so both are whole words.
    /// A later write wins where it overlaps an earlier one: the earlier is cut round it, as the GPU writes them all at once.
    /// </summary>
    public void Add(Buffer target, uint offset, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
            return;
        if ((offset | (uint)bytes.Length) % 4u != 0)
            throw new InvalidOperationException($"A Spine buffer write of {bytes.Length} bytes at {offset}: the GPU writes whole words, so both must be multiples of 4");
        uint end = offset + (uint)bytes.Length;
        for (int i = _buffers.Count - 1; i >= 0; i--)
        {
            BufferWrite w = _buffers[i];
            if (w.Target != target || w.Offset >= end || w.Offset + w.Size <= offset)
                continue;
            _buffers.RemoveAt(i);
            if (w.Offset < offset)
                _buffers.Add(w with { Size = offset - w.Offset });
            if (w.Offset + w.Size > end)
                _buffers.Add(new BufferWrite(target, end, w.From + (end - w.Offset), w.Offset + w.Size - end));
        }
        _buffers.Add(new BufferWrite(target, offset, Append(bytes), (uint)bytes.Length));
    }

    /// <summary>
    /// A buffer the GPU reaches only by its address, read once by SDL so SDL counts it as holding data. SDL moves a
    /// buffer to new memory when it defragments, and copies the contents only of a buffer it has used itself; one it
    /// has never touched would come back empty, the world or a list wiped while the Spine runs on.
    /// </summary>
    public void Touch(Buffer target) => _touch.Add(target);

    public void AddTexture(Texture target, uint layer, uint width, uint height, ReadOnlySpan<byte> pixels) =>
        AddTexture(target, layer, 0u, width, height, pixels);

    public void AddTexture(Texture target, uint layer, uint mip, uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        if (pixels.Length == 0)
            return;
        _textures.Add(new TextureWrite(target, layer, mip, width, height, Append(pixels)));
    }

    /// <summary>
    /// Maps the frame's bytes in and records its texture copies; the buffer writes' chunk list (its address, and how
    /// many, a workgroup each) for the caller to dispatch the scatter over, after the barrier that orders it.
    /// </summary>
    public (ulong List, uint Chunks) Flush(CommandBuffer cmd)
    {
        TouchAll(cmd);
        if (_used == 0)
            return default;

        uint chunks = 0;
        foreach (BufferWrite w in _buffers)
            chunks += (w.Size + ChunkBytes - 1) / ChunkBytes;
        uint list = (_used + 15u) & ~15u;
        uint total = list + (chunks + 1u) * EntryBytes;
        _turn = (_turn + 1) % Turns;
        if (_staging[_turn] is not { } staging || staging.Size < total)
        {
            retire.Defer(_staging[_turn]);
            _staging[_turn] = staging = SpineAlloc.Transfer(device, "spine:upload", "the upload staging buffer", TransferBufferUsage.Upload, Math.Max(total, (uint)_bytes.Length));
        }

        Span<byte> staged = staging.Map<byte>(cycle: false);
        _bytes.AsSpan(0, (int)_used).CopyTo(staged);
        ulong at = chunks > 0 ? DeviceLayer.Address(staging) : 0UL;
        Span<uint> entries = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(staged[(int)list..(int)total]);
        entries[0] = chunks;
        entries[1] = SpineUploadCodegen.Groups(chunks).X;
        int e = SpineUploadCodegen.ChunkEntryWords;
        foreach (BufferWrite w in _buffers)
        {
            ulong to = DeviceLayer.Address(w.Target) + w.Offset, from = at + w.From;
            for (uint done = 0; done < w.Size; done += ChunkBytes, e += SpineUploadCodegen.ChunkEntryWords)
            {
                entries[e] = (uint)(to + done);
                entries[e + 1] = (uint)((to + done) >> 32);
                entries[e + 2] = (uint)(from + done);
                entries[e + 3] = (uint)((from + done) >> 32);
                entries[e + 4] = Math.Min(ChunkBytes, w.Size - done) / 4u;
            }
        }
        staging.Unmap();

        if (_textures.Count > 0)
        {
            CopyPass copy = cmd.BeginCopyPass();
            foreach (TextureWrite w in _textures)
                copy.UploadToTexture(
                    new TextureTransferInfo { TransferBuffer = staging.Handle, Offset = w.From, PixelsPerRow = w.Width, RowsPerLayer = w.Height },
                    new TextureRegion { Texture = w.Target.Handle, MipLevel = w.Mip, Layer = w.Layer, W = w.Width, H = w.Height, D = 1 },
                    cycle: false);
            cmd.EndCopyPass(copy);
        }

        _buffers.Clear();
        _textures.Clear();
        _used = 0;
        return (at + list, chunks);
    }

    private void TouchAll(CommandBuffer cmd)
    {
        if (_touch.Count == 0)
            return;
        uint bytes = (uint)_touch.Count * 4u;
        if (_sink is null || _sink.Size < bytes)
        {
            retire.Defer(_sink);
            _sink = SpineAlloc.Transfer(device, "spine:touch-sink", "the buffer touch readback", TransferBufferUsage.Download, bytes);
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
        foreach (TransferBuffer? staging in _staging)
            staging?.Dispose();
        _sink?.Dispose();
    }
}
