using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary><c>[History(other)] list T name;</c>: the other half of a list, what it held last frame; the two swap each frame.</summary>
internal static class XsHistory
{
    /// <summary>Gives each history list in <paramref name="buffers"/> its source's size and points it at that source.</summary>
    public static void Lists(List<BuildBuffer> buffers, IReadOnlyList<Declaration> declared, Func<Item, string> label)
    {
        for (int k = 0; k < declared.Count; k++)
        {
            if (declared[k] is not ListItem { History: { } from } list)
                continue;
            int source = Enumerable.Range(0, declared.Count).FirstOrDefault(at => declared[at] is ListItem { History: null } && declared[at].Name == from, -1);
            if (source < 0)
                throw new XsError(label(list), list.Line, $"{list.Name} is the history of {from}, which isn't a list this stack declares");
            BuildBuffer of = buffers[source];
            if (of.HostSized || of.Host || of.Cached || of.Shared)
                throw new XsError(label(list), list.Line, $"{from} is {(of.HostSized ? "sized by the host" : of.Host ? "[Host]" : of.Cached ? "[Cached]" : "[Shared]")}, so it keeps no history");
            if (buffers.Any(buffer => buffer.Source == source))
                throw new XsError(label(list), list.Line, $"{from} has a history already");
            if (list.Type != of.Type)
                throw new XsError(label(list), list.Line, $"{from} holds {of.Type}, so {list.Name} does too");
            buffers[k] = buffers[k] with { Count = of.Count, Source = source };
        }
    }
}
