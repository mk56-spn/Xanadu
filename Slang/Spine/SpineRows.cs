using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A Spine list's or pool's rows as DATA reads them (<see cref="BufferLayout"/>, the shape a canvas stack's watched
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

    /// <summary>The list or pool <paramref name="plan"/> calls <paramref name="name"/> (as RESOURCES shows it): its name in the world, type, rows and layout.</summary>
    public static (string Asked, string Type, long Rows, BufferLayout Layout)? Find(SpinePlan plan, string name)
    {
        foreach (SpineBufferSlot pool in plan.Buffers)
            if (pool.Name == name)
                return (pool.Name, pool.Type, (long)pool.Count * pool.Rows, Layout(pool.Stride, pool.Fields));
        foreach (SpineListSlot list in plan.Lists)
            if (list.Shown == name || list.Name == name)
                return (list.Name, list.Type, list.Capacity, Layout(list.Stride, list.Fields));
        return null;
    }
}
