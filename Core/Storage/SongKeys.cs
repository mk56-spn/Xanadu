using System;
using System.Collections.Concurrent;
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

    private static readonly ConcurrentDictionary<(uint, uint), string> Opened = new();

    /// <summary>A song a world opened by name, with the audio file it plays: its key names it from now on.</summary>
    public static void Open(string name, string audioFile) => Opened[Of(name)] = audioFile;

    /// <summary>The audio file a key names, an opened song's first; null when it names none.</summary>
    public static string? File(uint lo, uint hi) => Opened.TryGetValue((lo, hi), out string? opened) ? opened : Resolve?.Invoke(lo, hi);

    /// <summary>Given a key, the song's audio file; set by Storage with the game's files.</summary>
    public static Func<uint, uint, string?>? Resolve { get; set; }
}
