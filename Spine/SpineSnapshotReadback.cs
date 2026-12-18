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
    private readonly Piece[] _pieces;
    private bool _done;

    private SpineSnapshotReadback(TransferBuffer download, Piece[] pieces)
    {
        _download = download;
        _pieces = pieces;
    }

    /// <summary>Records the copies from <paramref name="snapshot"/>'s buffers and textures into a fresh download buffer in <paramref name="cmd"/>.</summary>
    public static SpineSnapshotReadback Record(GraphicsDevice device, CommandBuffer cmd, SpineSnapshot snapshot)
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
        TransferBuffer download = SpineAlloc.Transfer(device, "spine:snapshot-readback", $"the snapshot readback ({offset} bytes)",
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
        return new SpineSnapshotReadback(download, [.. pieces]);
    }

    /// <summary>Reads every copied buffer and texture into fresh byte arrays and frees the download buffer; only call once the frame's fence has signalled.</summary>
    public List<(SpineBackupPart Part, int Index, string Name, int Width, int Height, byte[] Bytes)> Read()
    {
        var raw = new List<(SpineBackupPart, int, string, int, int, byte[])>(_pieces.Length);
        ReadOnlySpan<byte> mapped = _download.Map<byte>(cycle: false);
        foreach (Piece piece in _pieces)
        {
            int total = 0;
            foreach ((uint _, uint length) in piece.Parts)
                total += (int)length;
            byte[] bytes = new byte[total];
            int at = 0;
            foreach ((uint source, uint length) in piece.Parts)
            {
                mapped.Slice((int)source, (int)length).CopyTo(bytes.AsSpan(at));
                at += (int)length;
            }
            raw.Add((piece.Part, piece.Index, piece.Name, piece.Width, piece.Height, bytes));
        }
        _download.Unmap();
        Dispose();
        return raw;
    }

    public void Dispose()
    {
        if (_done)
            return;
        _done = true;
        _download.Dispose();
    }

    private static uint Align(uint at) => (at + 15u) & ~15u;
}
