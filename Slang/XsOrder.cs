using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>The order a stack's systems run in, worked out from what each reads and writes and what its <c>after</c> says.</summary>
internal static class XsOrder
{
    /// <summary>
    /// The systems, each after every system writing what it reads and after the ones its <c>after</c> names, the rest in
    /// the order written. What a system reads and writes is what <paramref name="found"/> gives (its compiled code, its
    /// draw's targets), its domain (its image is a write) and its header's <c>in</c> and <c>out</c>. Two writers of one
    /// thing need an <c>after</c> between them (directly or through others); a loop is an error.
    /// </summary>
    public static List<SystemItem> Of(IEnumerable<SystemItem> written, Func<Item, string> label,
        Func<SystemItem, (IEnumerable<string> Reads, IEnumerable<string> Writes)> found)
    {
        // The compiler's own systems (Checks.Reserved) first: they clear and roll what the frame's systems add to.
        SystemItem[] systems = [.. written.OrderBy(system => !Checks.IsReserved(system.Name))];
        // What it writes besides its domain (its header's out and what was found), what it writes in all, and what it reads.
        var declared = new Dictionary<SystemItem, string[]>();
        var writes = new Dictionary<SystemItem, string[]>();
        var reads = new Dictionary<SystemItem, string[]>();
        foreach (SystemItem system in systems)
        {
            (IEnumerable<string> foundReads, IEnumerable<string> foundWrites) = found(system);
            declared[system] = [.. system.Writes.Concat(foundWrites).Where(name => name != system.Own).Distinct()];
            writes[system] = [.. (system.Own is { } own ? declared[system].Append(own) : declared[system]).Concat(XsWorld.Columns(system).Writes).Distinct()];
            reads[system] = [.. (system.Drawn is { } drawn ? system.Reads.Append(drawn) : system.Reads).Concat(XsWorld.Columns(system).Reads)
                .Concat(system.LaunchedBy is { } commands ? [commands] : []).Concat(foundReads).Distinct()];
        }

        IEnumerable<string> Writes(SystemItem system) => writes[system];
        IEnumerable<string> Reads(SystemItem system) => reads[system];
        foreach (SystemItem system in systems)
        {
            if (system.After.FirstOrDefault(name => systems.All(other => other.Name != name)) is { } unknown)
                throw new XsError(label(system), system.Line, $"{system.Name} runs after {unknown}, which isn't a system of the stack");
        }

        // Whether system comes after other by hand: other named in its after, or in the after of one it comes after.
        bool Behind(SystemItem system, SystemItem other, HashSet<SystemItem> seen) => seen.Add(system)
            && system.After.Any(name => name == other.Name || systems.Where(named => named.Name == name).Any(named => Behind(named, other, seen)));
        // A system waits on the systems it comes after, and on writers of what it reads or writes unless it goes first
        // by hand: a reader put before a writer with after reads what that writer will change. Systems one block
        // launches never wait on each other: the GPU runs one of them. The world's groups run first in the frame.
        bool Waits(SystemItem system, SystemItem other) => system.Group is null && other.Group is not null
            || (system.Group is null) == (other.Group is null) && Data(system, other);
        bool Data(SystemItem system, SystemItem other) => (system.LaunchedBy is null || system.LaunchedBy != other.LaunchedBy) && (Behind(system, other, [])
            || (Writes(other).Intersect(Reads(system).Concat(declared[system])).Any() && !Behind(other, system, [])));
        List<SystemItem> ordered = [];
        HashSet<SystemItem> placed = [];
        while (ordered.Count < systems.Length)
        {
            SystemItem? next = systems.FirstOrDefault(system => !placed.Contains(system)
                && !systems.Any(other => other != system && !placed.Contains(other) && Waits(system, other)));
            if (next is null)
            {
                SystemItem stuck = systems.First(system => !placed.Contains(system));
                if (systems.FirstOrDefault(other => other != stuck && !placed.Contains(other) && !Behind(stuck, other, []) && !Behind(other, stuck, [])
                    && Writes(other).Intersect(declared[stuck]).Any()) is { } rival)
                    throw new XsError(label(stuck), stuck.Line,
                        $"{stuck.Name} and {rival.Name} both write {Writes(rival).Intersect(declared[stuck]).First()}: say which goes first with after");
                throw new XsError(label(stuck), stuck.Line, $"{stuck.Name} waits on a system that waits on it: what they read and write makes a loop");
            }

            ordered.Add(next);
            placed.Add(next);
        }

        return ordered;
    }
}
