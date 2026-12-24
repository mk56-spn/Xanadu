using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A Spine list's, pool's, component's, event's or relation's rows as DATA reads them (<see cref="BufferLayout"/>, the shape
/// a canvas stack's watched buffer has): each leaf of its row type (<see cref="SpineListSlot.Fields"/>,
/// <see cref="SpineBufferSlot.Fields"/>) in row order, cut into lanes of up to four 32-bit words (a <c>float4x4</c> or an
/// array is a column a four). An event's or relation's answer is counted (<see cref="Unpack"/>): its count word, padded to
/// 16 bytes, then its rows, and for an event each row's sort key after them.
/// </summary>
public static class SpineRows
{
    /// <summary>Bytes before a counted answer's rows: the count word, padded.</summary>
    public const int HeadBytes = 16;

    /// <summary>Bytes of an event's sort key (<c>_SpineEventKey</c>: system, thread, emit, the row's place).</summary>
    public const int KeyBytes = 16;

    /// <summary>The name an event's or relation's rows are asked back by (<c>IGpuBridge.RequestBuffer</c>).</summary>
    public static string EventRows(string name) => $"spine_event_rows__{name}";
    public static string RelationRows(string name) => $"spine_relation_rows__{name}";

    /// <summary>The layout of rows <paramref name="stride"/> bytes apart whose leaves are <paramref name="fields"/>.</summary>
    public static BufferLayout Layout(int stride, IReadOnlyDictionary<string, SpineFieldSlot> fields)
    {
        var columns = new List<BufferField>();
        foreach ((string name, SpineFieldSlot f) in fields.OrderBy(f => f.Value.Offset))
        {
            ScalarKind kind = !f.Whole ? ScalarKind.Float : f.Signed ? ScalarKind.Int : ScalarKind.Uint;
            int words = System.Math.Max(1, f.Size / 4);
            if (words <= 4)
            {
                columns.Add(new BufferField(name, f.Offset, kind, words));
                continue;
            }
            for (int part = 0; part * 4 < words; part++)
                columns.Add(new BufferField($"{name}[{part}]", f.Offset + part * 16, kind, System.Math.Min(4, words - part * 4)));
        }
        return new BufferLayout(stride, [.. columns]);
    }

    /// <summary>
    /// What <paramref name="plan"/> calls <paramref name="name"/> (as RESOURCES shows it) and can hand back as rows: a pool
    /// or list whole, an event's rows this frame, a relation's rows (owner first), a component, tag or prefab as a row an entity
    /// that has it (<see cref="SpineKindRows"/>); null for anything else.
    /// </summary>
    public static SpineRowSource? Find(SpinePlan plan, string name)
    {
        foreach (SpineBufferSlot pool in plan.Buffers)
            if (pool.Name == name || pool.Shown == name)
                return new SpineRowSource(pool.Name, pool.Type, (long)pool.Count * pool.Rows, Layout(pool.Stride, pool.Fields));
        foreach (SpineListSlot list in plan.Lists)
            if (list.Shown == name || list.Name == name)
                return new SpineRowSource(list.Name, list.Type, list.Capacity, Layout(list.Stride, list.Fields));
        foreach (SpineEventSlot e in plan.Events)
            if (e.Name == name)
                return new SpineRowSource(EventRows(e.Name), e.RowType, null, Layout(Math.Max(e.Stride, 4), e.Fields))
                    { Capacity = e.Capacity, KeysAt = HeadBytes + e.RowsBytes, Dropped = !e.Consumed };
        foreach (SpineRelationSlot r in plan.Relations)
            if (r.Name == name)
                return new SpineRowSource(RelationRows(r.Name), r.Name, null, Owned(r)) { Capacity = r.Capacity, Owners = true };
        if (!SpineKindRows.In(plan))
            return null;
        foreach (SpineComponentSlot c in plan.Components)
            if (c.Name == name)
                return new SpineRowSource(SpineKindRows.List, "component", null, Entities(c.Stride, c.Fields)) { Kind = (uint)c.Kind, Stride = c.Stride };
        foreach (SpineTagBit tag in plan.Tags)
            if (tag.Name == name)
                return new SpineRowSource(SpineKindRows.List, "tag", null, Entities(0, new Dictionary<string, SpineFieldSlot>())) { Kind = (uint)tag.Kind };
        foreach (SpinePrefabSlot prefab in plan.Prefabs)
            if (prefab.Name == name)
                return new SpineRowSource(SpineKindRows.List, "prefab", null, Entities(0, new Dictionary<string, SpineFieldSlot>())) { Kind = prefab.Mark };
        return null;
    }

    /// <summary>A relation's rows: its owner, then its value's leaves.</summary>
    private static BufferLayout Owned(SpineRelationSlot relation)
    {
        const string Owner = "owner", Value = "value.";
        int stride = Math.Max(relation.Stride, 4);
        int owner = relation.Leaves.TryGetValue(Owner, out SpineFieldSlot at) ? at.Offset : stride - 4;
        Dictionary<string, SpineFieldSlot> value = relation.Leaves.Where(l => l.Key.StartsWith(Value, StringComparison.Ordinal))
            .ToDictionary(l => l.Key[Value.Length..], l => l.Value, StringComparer.Ordinal);
        return new BufferLayout(stride, [new BufferField(Owner, owner, ScalarKind.Uint, 1), .. Layout(stride, value).Fields]);
    }

    /// <summary>
    /// The rows of a counted answer (<see cref="SpineRowSource.Capacity"/>): how many there are and their bytes, an event's
    /// in the order its consumers read them (by sort key, as its sort step orders them, whether or not one runs).
    /// </summary>
    public static (long Rows, byte[] Bytes) Unpack(SpineRowSource source, byte[] answer)
    {
        int stride = source.Layout.Stride;
        long count = answer.Length >= 4 ? MemoryMarshal.Read<uint>(answer) : 0;
        int rows = (int)Math.Min(Math.Min(count, source.Capacity ?? 0), Math.Max(0, answer.Length - HeadBytes) / stride);
        byte[] bytes = answer.AsSpan(HeadBytes, rows * stride).ToArray();
        if (source.KeysAt == 0 || answer.Length < source.KeysAt + (long)rows * KeyBytes)
            return (rows, bytes);
        var keys = MemoryMarshal.Cast<byte, Key>(answer.AsSpan((int)source.KeysAt, rows * KeyBytes)).ToArray();
        Array.Sort(keys);
        byte[] sorted = new byte[bytes.Length];
        int kept = 0;
        foreach (Key key in keys)
            if (key.Index < rows)
                bytes.AsSpan((int)key.Index * stride, stride).CopyTo(sorted.AsSpan(kept++ * stride));
        return (kept, kept == rows ? sorted : sorted[..(kept * stride)]);
    }

    /// <summary>An event row's sort key, ordered as <c>_spineEventBefore</c> orders them.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Key(uint Step, uint Thread, uint Emit, uint Index) : IComparable<Key>
    {
        public int CompareTo(Key other) =>
            Step != other.Step ? Step.CompareTo(other.Step) : Thread != other.Thread ? Thread.CompareTo(other.Thread)
            : Emit != other.Emit ? Emit.CompareTo(other.Emit) : Index.CompareTo(other.Index);
    }

    /// <summary>The rows of a component's entities: the entity's id, then the component's columns, as far as a row reaches.</summary>
    private static BufferLayout Entities(int stride, IReadOnlyDictionary<string, SpineFieldSlot> fields)
    {
        int bytes = SpineKindRows.RowBytes(stride);
        return new BufferLayout(bytes,
        [
            new BufferField("entity", 0, ScalarKind.Uint, 1),
            .. Layout(stride, fields).Fields.Select(f => f with { Offset = f.Offset + 4 }).Where(f => f.Offset + f.Bytes <= bytes),
        ]);
    }
}

/// <summary>
/// Something of a world DATA reads as rows: the buffer asked back for it, its row type, its rows (null when only the GPU
/// knows: the entities that have a kind, an event's or a relation's rows) and their layout.
/// </summary>
public sealed record SpineRowSource(string Requested, string Type, long? Rows, BufferLayout Layout)
{
    /// <summary>What the entities whose rows these are have (<see cref="SpineKindRows"/>): a component's or tag's kind, or a prefab's mark; null for a list or pool.</summary>
    public uint? Kind { get; init; }

    /// <summary>The component's bytes; 0 for a tag, a list or a pool.</summary>
    public int Stride { get; init; }

    /// <summary>An event's or relation's most rows: its answer is counted (<see cref="SpineRows.Unpack"/>); null for the rest.</summary>
    public int? Capacity { get; init; }

    /// <summary>Where an event's sort keys start in its answer; 0 for anything else.</summary>
    public long KeysAt { get; init; }

    /// <summary>An event nothing consumes: its emits are compiled out, so it never holds a row.</summary>
    public bool Dropped { get; init; }

    /// <summary>A relation's: each row's first column is the entity that owns it.</summary>
    public bool Owners { get; init; }

    /// <summary>Whether each row's first column is an entity (a component's, a tag's or a relation's rows), not its place.</summary>
    public bool ByEntity => Kind is not null || Owners;
}
