using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A Spine list's, pool's or component's rows as DATA reads them (<see cref="BufferLayout"/>, the shape a canvas stack's watched
/// buffer has): each leaf of its row type (<see cref="SpineListSlot.Fields"/>, <see cref="SpineBufferSlot.Fields"/>) in
/// row order, cut into lanes of up to four 32-bit words (a <c>float4x4</c> or an array is a column a four).
/// </summary>
public static class SpineRows
{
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
    /// or list whole, a component or tag as a row an entity that has it (<see cref="SpineKindRows"/>); null for anything else.
    /// </summary>
    public static SpineRowSource? Find(SpinePlan plan, string name)
    {
        foreach (SpineBufferSlot pool in plan.Buffers)
            if (pool.Name == name)
                return new SpineRowSource(pool.Name, pool.Type, (long)pool.Count * pool.Rows, Layout(pool.Stride, pool.Fields));
        foreach (SpineListSlot list in plan.Lists)
            if (list.Shown == name || list.Name == name)
                return new SpineRowSource(list.Name, list.Type, list.Capacity, Layout(list.Stride, list.Fields));
        if (!SpineKindRows.In(plan))
            return null;
        foreach (SpineComponentSlot c in plan.Components)
            if (c.Name == name)
                return new SpineRowSource(SpineKindRows.List, "component", null, Entities(c.Stride, c.Fields)) { Kind = c.Kind, Stride = c.Stride };
        foreach (SpineTagBit tag in plan.Tags)
            if (tag.Name == name)
                return new SpineRowSource(SpineKindRows.List, "tag", null, Entities(0, new Dictionary<string, SpineFieldSlot>())) { Kind = tag.Kind };
        return null;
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
/// knows: the entities that have a kind) and their layout.
/// </summary>
public sealed record SpineRowSource(string Requested, string Type, long? Rows, BufferLayout Layout)
{
    /// <summary>The component or tag whose entities the rows are (<see cref="SpineKindRows"/>); null for a list or pool.</summary>
    public int? Kind { get; init; }

    /// <summary>The component's bytes; 0 for a tag, a list or a pool.</summary>
    public int Stride { get; init; }
}
