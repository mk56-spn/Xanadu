using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// What a world holds, as a number a part: each component, the tags and prefabs, each <c>pool Buffer</c> and each relation.
/// Two runs of one world are the same when every number is. Where a row lies in memory doesn't count, only which entity
/// it is of, so a world put back from a snapshot has the numbers it was taken with. Working memory (<c>[Scratch]</c>),
/// what a library asks to leave out (<c>[Uncompared]</c>), the frame's row of a singleton that has another for the steps, addresses,
/// pictures and where the last step lies on the real clock (<c>GameClock.at</c>, which follows it through a pause) are left out.
/// </summary>
public static class SpineWorldHash
{
    /// <summary>The kinds of an entity, as a part.</summary>
    public const string Kinds = "(kinds)";

    private const string RealTime = "_spineSingle_GameClock.at";

    public static IReadOnlyDictionary<string, ulong> Of(SpineBackup backup)
    {
        SpineBackupLayout layout = backup.Layout;
        var world = SpineWorldShape.Of(layout).World;
        ReadOnlySpan<byte> bytes = Section(backup, SpineBackupPart.World), pool = bytes[(int)world.Pool..];
        ReadOnlySpan<uint> archetypes = Words(Section(backup, SpineBackupPart.Archetypes)), meta = Words(Section(backup, SpineBackupPart.Meta));
        var hashes = new SortedDictionary<string, ulong>(StringComparer.Ordinal);
        int count = (int)meta[SpineWorldLayout.ErrorWords + 2];
        for (int a = 0; a < count; a++)
        {
            ReadOnlySpan<uint> arch = archetypes.Slice(a * world.ArchWords, world.ArchWords);
            (int rows, uint capacity, uint block) = ((int)arch[SpineWorldAbi.ACount], arch[SpineWorldAbi.ACap], arch[SpineWorldAbi.ABlock]);
            if (rows == 0)
                continue;
            ReadOnlySpan<uint> ids = Words(pool.Slice((int)block, rows * 4));
            ReadOnlySpan<byte> key = MemoryMarshal.AsBytes(arch.Slice(SpineWorldAbi.AKey, world.KeyWords));
            foreach (uint id in ids)
                Add(hashes, Kinds, Hash(key, id));
            foreach (SpineBackupComponent c in layout.ComponentSlots.Where(c => !c.Uncompared && c.Name != "DynamicMesh"))
            {
                uint per = arch[SpineWorldAbi.AKey + world.KeyWords + c.Kind];
                if (per == uint.MaxValue)
                    continue;
                int stride = (c.Stride + 15) & ~15;
                ReadOnlySpan<byte> column = pool.Slice((int)(block + capacity * per), rows * stride);
                for (int r = 0; r < rows; r++)
                    foreach (SpineBackupField f in c.Fields)
                        Add(hashes, $"{c.Name}.{f.Name}", Hash(column.Slice(r * stride + f.Offset, f.Size), ids[r]));
            }
        }
        foreach (SpineBackupSection s in backup.Sections)
        {
            if (s.Part == SpineBackupPart.Buffer)
            {
                SpineBackupBuffer buffer = layout.Buffers.First(b => b.Name == s.Name);
                if (!buffer.Uncompared)
                    Buffer(hashes, buffer, s.Bytes);
            }
            else if (s.Part == SpineBackupPart.Relation)
            {
                int stride = layout.Relations.First(r => r.Name == s.Name).Stride;
                int rows = (int)Words(s.Bytes)[0];
                hashes[s.Name] = Hash(s.Bytes.AsSpan(SpineRelationSlot.HeadBytes, rows * new SpineRelationSlot(s.Name, 0, "", "", 0, 0, 0, stride, 0).RowBytes), (uint)rows);
            }
        }
        hashes.Remove(RealTime);
        return hashes;
    }

    /// <summary>The parts that differ, by name; those only one has among them.</summary>
    public static IReadOnlyList<string> Differ(IReadOnlyDictionary<string, ulong> a, IReadOnlyDictionary<string, ulong> b) =>
        [.. a.Keys.Union(b.Keys).Where(k => !a.TryGetValue(k, out ulong x) || !b.TryGetValue(k, out ulong y) || x != y).Order(StringComparer.Ordinal)];

    /// <summary>A singleton with a row for the steps and one for the frame (<c>[EachClock]</c>).</summary>
    private static bool EachClock(SpineBackupBuffer buffer, ReadOnlySpan<byte> bytes) =>
        buffer.Name.StartsWith(XSlang.Frames.FrameCompiler.SingletonPrefix, StringComparison.Ordinal) && bytes.Length >= 2 * Math.Max(buffer.Stride, 1);

    /// <summary>A pool's rows, field by field so that padding doesn't count; a zero row counts for nothing, so a pool that has grown is the same.</summary>
    private static void Buffer(SortedDictionary<string, ulong> hashes, SpineBackupBuffer buffer, ReadOnlySpan<byte> bytes)
    {
        int stride = Math.Max(buffer.Stride, 1);
        foreach (SpineBackupField f in buffer.Fields)
            if (f.Offset + f.Size <= stride)
                for (int r = EachClock(buffer, bytes) ? 1 : 0; (r + 1) * stride <= bytes.Length; r++)
                {
                    ReadOnlySpan<byte> value = bytes.Slice(r * stride + f.Offset, f.Size);
                    if (value.ContainsAnyExcept((byte)0))
                        Add(hashes, $"{buffer.Name}.{f.Name}", Hash(value, (uint)r));
                }
    }

    private static void Add(SortedDictionary<string, ulong> hashes, string part, ulong hash) => hashes[part] = unchecked(hashes.GetValueOrDefault(part) + hash);

    private static ReadOnlySpan<byte> Section(SpineBackup backup, SpineBackupPart part) => backup.Sections.First(s => s.Part == part).Bytes;

    private static ReadOnlySpan<uint> Words(ReadOnlySpan<byte> bytes) => MemoryMarshal.Cast<byte, uint>(bytes);

    private static ulong Hash(ReadOnlySpan<byte> bytes, uint seed)
    {
        ulong h = 14695981039346656037ul ^ seed * 0x9E3779B97F4A7C15ul;
        foreach (byte b in bytes)
            h = unchecked((h ^ b) * 1099511628211ul);
        h ^= h >> 32;
        h = unchecked(h * 0xD6E8FEB86659FD93ul);
        return h ^ h >> 32;
    }
}
