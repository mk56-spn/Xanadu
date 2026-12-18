using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;

namespace Xanadu.Spine;

/// <summary>
/// One snapshot's asynchronous device-to-host readback (Docs/engine.md step 6): copies every snapshot buffer into a
/// download transfer buffer in the snapshot's frame command buffer, then lets the host read the bytes once
/// <see cref="SpineHost.Listen"/> hears that frame's fence. Never waits for the GPU.
/// </summary>
internal sealed class SpineSnapshotReadback : IDisposable
{
    private readonly record struct Piece(SpineBackupPart Part, int Index, string Name, uint Offset, uint Length);

    private readonly TransferBuffer _download;
    private readonly Piece[] _pieces;
    private bool _done;

    private SpineSnapshotReadback(TransferBuffer download, Piece[] pieces)
    {
        _download = download;
        _pieces = pieces;
    }

    /// <summary>Records the copies from <paramref name="snapshot"/>'s buffers into a fresh download buffer in <paramref name="cmd"/>.</summary>
    public static SpineSnapshotReadback Record(GraphicsDevice device, CommandBuffer cmd, SpineSnapshot snapshot)
    {
        IReadOnlyList<SpineSnapshotSection> sections = snapshot.Sections;
        var pieces = new Piece[sections.Count];
        uint offset = 0;
        for (int i = 0; i < sections.Count; i++)
        {
            SpineSnapshotSection section = sections[i];
            pieces[i] = new Piece(section.Part, section.Index, section.Name, offset, section.Buffer.Size);
            offset = (offset + section.Buffer.Size + 15u) & ~15u;
        }
        TransferBuffer download = SpineAlloc.Transfer(device, "spine:snapshot-readback", $"the snapshot readback ({offset} bytes)",
            TransferBufferUsage.Download, Math.Max(offset, 16u));
        CopyPass copy = cmd.BeginCopyPass();
        for (int i = 0; i < pieces.Length; i++)
            copy.DownloadFromBuffer(
                new BufferRegion { Buffer = sections[i].Buffer.Handle, Offset = 0, Size = pieces[i].Length },
                new TransferBufferLocation { TransferBuffer = download.Handle, Offset = pieces[i].Offset });
        cmd.EndCopyPass(copy);
        return new SpineSnapshotReadback(download, pieces);
    }

    /// <summary>Reads every copied buffer into fresh byte arrays and frees the download buffer; only call once the frame's fence has signalled.</summary>
    public List<(SpineBackupPart Part, int Index, string Name, byte[] Bytes)> Read()
    {
        var raw = new List<(SpineBackupPart, int, string, byte[])>(_pieces.Length);
        ReadOnlySpan<byte> mapped = _download.Map<byte>(cycle: false);
        foreach (Piece piece in _pieces)
        {
            byte[] bytes = new byte[piece.Length];
            mapped.Slice((int)piece.Offset, (int)piece.Length).CopyTo(bytes);
            raw.Add((piece.Part, piece.Index, piece.Name, bytes));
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
}
