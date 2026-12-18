using System;
using System.Text;

namespace Xanadu.Core.Storage;

/// <summary>
/// A song of the game's library named by a 64-bit key: the FNV-1a hash of its catalog slug or id, as a shader reads it
/// from a data file and sends it with its music command. Storage wires <see cref="Resolve"/> to the song library when
/// the game's files are installed; without a resolver a key names no file.
/// </summary>
public static class SongKeys
{
    /// <summary>The key of a song's catalog slug or id: the low and high 32-bit words.</summary>
    public static (uint Lo, uint Hi) Of(string name)
    {
        ulong hash = 14695981039346656037UL;
        foreach (byte b in Encoding.UTF8.GetBytes(name))
            hash = (hash ^ b) * 1099511628211UL;
        return ((uint)hash, (uint)(hash >> 32));
    }

    /// <summary>Given a key, the song's audio file; set by Storage with the game's files.</summary>
    public static Func<uint, uint, string?>? Resolve { get; set; }
}
