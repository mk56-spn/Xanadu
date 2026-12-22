using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// One snapshot's asynchronous device-to-host readback (Docs/engine.md step 6): copies every snapshot buffer and kept
/// surface texture (each mip level) into a download transfer buffer in the snapshot's frame command buffer, then lets
/// the host read the bytes once <see cref="SpineHost.Listen"/> hears that frame's fence. Never waits for the GPU.
/// </summary>
internal sealed class SpineSnapshotReadback : IDisposable
{
    private sealed record Piece(SpineBackupPart Part, int Index, string Name, int Width, int Height, (uint At, uint Length)[] Parts);

    private readonly TransferBuffer _download;
    private readonly SpineSpareDownload _spare;
    private readonly Piece[] _pieces;
    private bool _mapped, _done;

    private SpineSnapshotReadback(TransferBuffer download, SpineSpareDownload spare, Piece[] pieces)
    {
        _spare = spare;
        _download = download;
        _pieces = pieces;
    }

    /// <summary>Records the copies from <paramref name="snapshot"/>'s buffers and textures into a download buffer (the <paramref name="spare"/> one, when it fits) in <paramref name="cmd"/>.</summary>
    public static SpineSnapshotReadback Record(GraphicsDevice device, CommandBuffer cmd, SpineSnapshot snapshot, SpineSpareDownload spare)
    {
        var pieces = new List<Piece>();
        var bufferCopies = new List<(int Piece, Buffer Buffer, uint At, uint Length)>();
        var textureCopies = new List<(int Piece, Texture Texture, int Level, uint At, uint Length, uint Width, uint Height)>();
        uint offset = 0;
        foreach (SpineSnapshotSection section in snapshot.Sections)
        {
            uint at = Align(offset);
            uint length = section.Buffer.Size;
            bufferCopies.Add((pieces.Count, section.Buffer, at, length));
            pieces.Add(new Piece(section.Part, section.Index, section.Name, 0, 0, [(at, length)]));
            offset = at + length;
        }
        foreach (SpineSurfaceTexture surface in snapshot.SurfaceTextures)
        {
            Texture texture = surface.Texture;
            int piece = pieces.Count;
            var parts = new (uint At, uint Length)[texture.LevelCount];
            for (int level = 0; level < texture.LevelCount; level++)
            {
                uint width = SpineSurfaceMatch.LevelWidth(texture, level), height = SpineSurfaceMatch.LevelHeight(texture, level);
                uint length = (uint)SpineSurfaceMatch.LevelBytes(texture.Format, width, height);
                uint at = Align(offset);
                parts[level] = (at, length);
                textureCopies.Add((piece, texture, level, at, length, width, height));
                offset = at + length;
            }
            pieces.Add(new Piece(SpineBackupPart.Surface, surface.Index, $"{surface.Pool.Name}[{surface.Slot}]",
                (int)texture.Width, (int)texture.Height, parts));
        }
        TransferBuffer download = spare.Take(Math.Max(offset, 16u)) ?? SpineAlloc.Transfer(device, "spine:snapshot-readback", $"the snapshot readback ({offset} bytes)",
            TransferBufferUsage.Download, Math.Max(offset, 16u));
        CopyPass copy = cmd.BeginCopyPass();
        foreach ((int piece, Buffer buffer, uint at, uint length) in bufferCopies)
            copy.DownloadFromBuffer(
                new BufferRegion { Buffer = buffer.Handle, Offset = 0, Size = length },
                new TransferBufferLocation { TransferBuffer = download.Handle, Offset = at });
        foreach ((int piece, Texture texture, int level, uint at, uint length, uint width, uint height) in textureCopies)
            copy.DownloadFromTexture(
                new TextureRegion { Texture = texture.Handle, MipLevel = (uint)level, Layer = 0, W = width, H = height, D = 1 },
                new TextureTransferInfo { TransferBuffer = download.Handle, Offset = at, PixelsPerRow = width, RowsPerLayer = height });
        cmd.EndCopyPass(copy);
        return new SpineSnapshotReadback(download, spare, [.. pieces]);
    }

    /// <summary>Maps the copied bytes for <see cref="Pack"/>; only call once the frame's fence has signalled.</summary>
    public void Map()
    {
        _download.Map(cycle: false);
        _mapped = true;
    }

    /// <summary>
    /// Compresses every copied buffer and texture straight from the mapping: a world is hundreds of megabytes, so this runs
    /// on a worker thread and the main one never copies them. The readback must outlive it.
    /// </summary>
    public SpineSnapshotImage.Section[] Pack()
    {
        var sections = new SpineSnapshotImage.Section[_pieces.Length];
        for (int i = 0; i < _pieces.Length; i++)
        {
            Piece piece = _pieces[i];
            int total = 0;
            foreach ((uint _, uint length) in piece.Parts)
                total += (int)length;
            // The upload scatter works in whole words: a buffer whose size isn't is padded.
            int raw = piece.Part == SpineBackupPart.Surface ? total : (total + 3) & ~3;
            byte[] packed;
            if (piece.Parts is [var whole] && raw == total)
                packed = WorldPack.Pack(Mapped(whole));
            else
            {
                byte[] joined = new byte[raw];
                int at = 0;
                foreach ((uint At, uint Length) part in piece.Parts)
                {
                    Mapped(part).CopyTo(joined.AsSpan(at));
                    at += (int)part.Length;
                }
                packed = WorldPack.Pack(joined);
            }
            sections[i] = new SpineSnapshotImage.Section(piece.Part, piece.Index, piece.Name, raw, piece.Width, piece.Height, packed);
        }
        return sections;
    }

    private ReadOnlySpan<byte> Mapped((uint At, uint Length) part) => _download.MappedSpan<byte>(part.At)[..(int)part.Length];

    public void Dispose()
    {
        if (_done)
            return;
        _done = true;
        if (_mapped)
            _download.Unmap();
        _spare.Keep(_download);
    }

    private static uint Align(uint at) => (at + 15u) & ~15u;
}

/// <summary>
/// The last readback's download buffer, kept for the next: the ring reads a world back every second, and the host clearing
/// a hundred fresh megabytes each time was most of what that frame cost. One past <see cref="Most"/> isn't worth holding.
/// </summary>
internal sealed class SpineSpareDownload : IDisposable
{
    private const uint Most = 256u << 20;
    private TransferBuffer? _spare;
    private bool _disposed;

    /// <summary>The spare when it is exactly <paramref name="bytes"/>; else null, and one that no longer fits goes.</summary>
    public TransferBuffer? Take(uint bytes)
    {
        (TransferBuffer? spare, _spare) = (_spare, null);
        if (spare?.Size == bytes)
            return spare;
        spare?.Dispose();
        return null;
    }

    /// <summary>A readback is done with <paramref name="download"/>, which the GPU has finished writing.</summary>
    public void Keep(TransferBuffer download)
    {
        if (_disposed || _spare is not null || download.Size > Most)
            download.Dispose();
        else
            _spare = download;
    }

    public void Dispose()
    {
        _disposed = true;
        _spare?.Dispose();
    }
}
