using System;
using System.IO;
using System.IO.Compression;

namespace Xanadu.Core.Storage;

/// <summary>
/// Compression for Spine world backups (Docs/engine.md step 6): a world's 96 MB of fixed tables and pool is mostly
/// zeroes and repeated rows, and zlib packs it to a couple hundred KB in tens of milliseconds (measured on
/// gameplay_v6: 96,967,148 bytes → 225,541 bytes in ~23 ms on a worker thread; restoring it takes ~117 ms).
/// So RAM keeps minutes of snapshots and disk files stay small. Bytes in, bytes out; no framing beyond zlib's own.
/// </summary>
public static class WorldPack
{
    public static byte[] Pack(ReadOnlySpan<byte> bytes)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(bytes);
        return output.ToArray();
    }

    public static byte[] Unpack(byte[] packed, int rawLength = -1)
    {
        using var input = new MemoryStream(packed, writable: false);
        using var z = new ZLibStream(input, CompressionMode.Decompress);
        if (rawLength < 0)
        {
            using var output = new MemoryStream();
            z.CopyTo(output);
            return output.ToArray();
        }
        byte[] bytes = new byte[rawLength];
        int done = 0;
        while (done < rawLength)
        {
            int read = z.Read(bytes, done, rawLength - done);
            if (read == 0)
                throw new InvalidDataException($"packed world data ended at {done} of {rawLength} bytes");
            done += read;
        }
        return bytes;
    }
}
