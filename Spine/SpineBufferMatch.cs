using System.Collections.Generic;
using System.Linq;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// What a <c>pool Buffer</c> of one plan keeps of another's by the same name. Rows of the same type are kept whole. A
/// buffer of one row (a frame list's singleton) whose fields changed keeps each field still there with the same size and
/// kind, as a component's are kept; any other starts empty.
/// </summary>
internal static class SpineBufferMatch
{
    public static bool Whole(SpineBufferSlot was, SpineBufferSlot now) =>
        !now.Scratch && was.Name == now.Name && was.Type == now.Type && was.Stride == now.Stride && (!OneRow(was, now) || SameFields(was, now));

    /// <summary>
    /// The buffer of <paramref name="was"/> that <paramref name="now"/>, one of <paramref name="next"/>'s, keeps rows or
    /// fields of; null when it has none, or was <paramref name="filled"/> from its file. A <c>pool List</c>'s count is kept
    /// only with the list's rows, whole: a list that starts empty counts none.
    /// </summary>
    public static SpineBufferSlot? Source(IReadOnlyList<SpineBufferSlot> was, SpineBufferSlot now, IReadOnlyList<SpineBufferSlot> next, IReadOnlySet<string> filled)
    {
        if (filled.Contains(now.Name))
            return null;
        if (next.FirstOrDefault(b => b.CountBuffer == now.Name) is { } list && (filled.Contains(list.Name) || !was.Any(b => Whole(b, list))))
            return null;
        return was.FirstOrDefault(b => b.Name == now.Name);
    }

    /// <summary>The fields a one-row buffer keeps when its row is not kept whole: where each was, and is.</summary>
    public static IReadOnlyList<(SpineFieldSlot From, SpineFieldSlot To)> Fields(SpineBufferSlot was, SpineBufferSlot now) =>
        now.Scratch || was.Name != now.Name || !OneRow(was, now) || Whole(was, now) ? []
            : [.. now.Fields.Where(f => was.Fields.TryGetValue(f.Key, out SpineFieldSlot from) && Same(from, f.Value)).Select(f => (was.Fields[f.Key], f.Value))];

    /// <summary>What a buffer in both can't keep, as the code names it: fields whose type changed, or the whole buffer; null when nothing.</summary>
    public static string? Lost(SpineBufferSlot was, SpineBufferSlot now)
    {
        if (now.Hidden || was.Name != now.Name || Whole(was, now))
            return null;
        if (!OneRow(was, now) || was.Fields.Count == 0 || now.Fields.Count == 0 || now.Fields.ContainsKey(""))
            return now.Shown;
        string[] lost = [.. now.Fields.Where(f => was.Fields.TryGetValue(f.Key, out SpineFieldSlot from) && !Same(from, f.Value)).Select(f => $"{now.Shown}.{f.Key}")];
        return lost.Length == 0 ? null : string.Join(", ", lost);
    }

    private static bool OneRow(SpineBufferSlot was, SpineBufferSlot now) => (long)was.Count * was.Rows == 1 && (long)now.Count * now.Rows == 1;

    private static bool Same(SpineFieldSlot a, SpineFieldSlot b) => a.Size == b.Size && a.Whole == b.Whole && a.Signed == b.Signed;

    private static bool SameFields(SpineBufferSlot was, SpineBufferSlot now) =>
        was.Fields.Count == now.Fields.Count && was.Fields.All(f => now.Fields.TryGetValue(f.Key, out SpineFieldSlot g) && g == f.Value);
}
