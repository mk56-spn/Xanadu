using System.Collections.Generic;

namespace Xanadu.Slang.Spine;

/// <summary>
/// One relation type (Docs/xslang/spine.md §9.4f): its name, its place among the plan's relations (what a command keeps
/// as its kind), its key field and that field's type (<c>Entity</c>: a link relation), the BDA slots of its rows (a count
/// word, then its rows sorted by owner and key), its spare rows (playback's compaction target) and its playback work (sort
/// records, gathered commands, a scan), its reflected row stride, and the rows a new world has room for (a power of two;
/// the host makes room for more as they come).
/// </summary>
public sealed record SpineRelationSlot(string Name, int Ordinal, string Key, string KeyType, int RowsBdaSlot, int SpareBdaSlot,
    int WorkBdaSlot, int Stride, int Capacity)
{
    /// <summary>Where each field of the relation's value sits in its row, by name (empty before reflection reads them).</summary>
    public IReadOnlyDictionary<string, SpineFieldSlot> Fields { get; init; } = new Dictionary<string, SpineFieldSlot>();

    /// <summary>Its row's leaves by name, nested structs flattened (<c>value.target.id</c>, <c>owner</c>): what DATA shows its rows by.</summary>
    public IReadOnlyDictionary<string, SpineFieldSlot> Leaves { get; init; } = new Dictionary<string, SpineFieldSlot>();

    /// <summary>Keyed by an entity: a link relation, dropped when its target is despawned.</summary>
    public bool Link => XSlang.RelationKeys.IsLink(KeyType);

    /// <summary>Bytes before the first row: the row count, padded to 16.</summary>
    public const int HeadBytes = 16;

    public int RowBytes => System.Math.Max(Stride, 4);
    public long RowsBytes(long capacity) => HeadBytes + capacity * RowBytes;
    public long SpareBytes(long capacity) => capacity * RowBytes;

    /// <summary>Playback's work: its words, the commands' records and the merged ones (16 bytes each), the gathered commands, a scan word a thread.</summary>
    public static long WorkBytes(long capacity) => 4L * SpineRelations.WorkWords + 36L * capacity + 4L * SpinePlan.PlaybackThreads;
}
