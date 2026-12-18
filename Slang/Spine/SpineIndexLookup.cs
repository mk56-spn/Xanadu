using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>Lowers the index lookup intrinsics (<c>indexCount&lt;T&gt;(</c>, <c>incomingEntity&lt;T&gt;(</c>, …) to header helpers.</summary>
internal static class SpineIndexLookup
{
    /// <summary>
    /// An index lookup at <paramref name="k"/>: the helper function to call; throws when <paramref name="typeName"/> isn't
    /// an indexed or link component, or the lookup doesn't fit its kind.
    /// </summary>
    internal static string? Accessor(IReadOnlyList<XsToken> tokens, int k, IReadOnlyList<SpineIndexSlot>? indexes, IReadOnlyList<SpineComponentSlot> components)
    {
        if (!SpineIndex.IsLookup(tokens, k, out string lookup, out string typeName))
            return null;
        SpineIndexSlot? slot = SpineIndex.Slot(indexes, typeName);
        if (slot is null)
        {
            SpineComponentSlot? known = components.FirstOrDefault(c => c.Name == typeName);
            if (known is null || known.Index == ComponentIndexKind.None)
                throw new XsError("<spine>", tokens[k].Line,
                    $"{lookup}<{typeName}>: {typeName} isn't an indexed or link component; declare it with indexed component {typeName} {{ … }} or link component {typeName} {{ … }}");
            throw new XsError("<spine>", tokens[k].Line, $"{lookup}<{typeName}>: {typeName}'s index isn't built");
        }
        bool link = slot.Kind == ComponentIndexKind.Link;
        string? helper = lookup switch
        {
            "indexCount" => link ? null : SpineIndex.Helper("IndexCount", typeName),
            "indexEntity" => link ? null : SpineIndex.Helper("IndexEntity", typeName),
            "indexRangeCount" => link ? null : SpineIndex.Helper("IndexRangeCount", typeName),
            "indexRangeEntity" => link ? null : SpineIndex.Helper("IndexRangeEntity", typeName),
            "indexValueCount" => SpineIndex.Helper("IndexValueCount", typeName),
            "indexValue" => SpineIndex.Helper("IndexValue", typeName),
            "incomingCount" => link ? SpineIndex.Helper("IncomingCount", typeName) : null,
            "incomingEntity" => link ? SpineIndex.Helper("IncomingEntity", typeName) : null,
            _ => null,
        };
        if (helper is null)
            throw new XsError("<spine>", tokens[k].Line, link
                ? $"{lookup}<{typeName}>: {typeName} is a link component; use incomingCount<{typeName}>(target) or incomingEntity<{typeName}>(target, i)"
                : $"{lookup}<{typeName}>: {typeName} is an indexed component, not a link; use indexCount<{typeName}>(value) or indexEntity<{typeName}>(value, i)");
        return helper;
    }
}
