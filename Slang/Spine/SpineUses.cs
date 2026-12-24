using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// What a system or look touches as its author wrote it, for the IDE's graph (<see cref="SpineGraph"/>): the module it is
/// from, and the components, tags and surface pools it reads and writes. Its columns and what its own body names
/// (<c>get</c>, <c>has</c>, <c>at</c>, <c>add</c>, <c>remove</c>, a pool's name): what a helper it calls touches isn't seen.
/// </summary>
public sealed partial record SpineUses(string Module, string[] Reads, string[] Writes)
{
    /// <summary>The name the graph gives the frame itself, <c>FinalFrame</c> or wherever an entity's <c>Target</c> says.</summary>
    internal const string Frame = "frame";

    internal static IReadOnlyDictionary<string, SpineUses> Of(SpineIr ir)
    {
        HashSet<string> kinds = [.. ir.Components.Select(c => c.Name), .. ir.Tags.Select(t => t.Name), .. ir.Prefabs.Select(p => p.Name), .. ir.Relations.Select(r => r.Name)];
        HashSet<string> events = [.. ir.Events.Select(e => e.Name)];
        HashSet<string> pools = [.. ir.SurfacePools.Select(p => p.Name)];
        var uses = new Dictionary<string, SpineUses>(StringComparer.Ordinal);

        void Add(string name, string module, string body, IReadOnlyList<Column>? columns, IEnumerable<string>? with, IEnumerable<string> written,
            IEnumerable<string>? eventReads = null)
        {
            HashSet<string> reads = [.. with ?? [], .. eventReads ?? []], writes = [.. written];
            foreach (Column column in columns ?? [])
                (column.Access == Access.In ? reads : writes).Add(column.Type);
            foreach (Match match in Touch().Matches(body))
            {
                string kind = match.Groups["kind"].Value;
                if (!kinds.Contains(kind))
                    continue;
                (match.Groups["how"].Value is "get" or "has" or "count" or "relations" ? reads : writes).UnionWith(match.Groups["how"].Value == "add" ? ir.WithBases(kind) : [kind]);
            }
            foreach (Match match in Emitted().Matches(body))
            {
                string eventName = match.Groups["kind"].Value;
                if (events.Contains(eventName))
                    writes.Add(eventName);
            }
            foreach (Match match in Lookup().Matches(body))
            {
                string looked = match.Groups["kind"].Value;
                if (kinds.Contains(looked))
                    reads.Add(looked);
            }
            foreach (Match word in Word().Matches(body))
                if (pools.Contains(word.Value) && !writes.Contains(word.Value))
                    reads.Add(word.Value);
            uses[name] = new SpineUses(module, [.. reads], [.. writes]);
        }

        foreach (SpineDoll1System sys in ir.Doll1Systems)
        {
            (IReadOnlyList<Column>? columns, IEnumerable<string>? with) = sys.Domain switch
            {
                EntityDomain each => (each.Columns, each.Where is { } filter ? each.With.Append(filter.Name) : each.With),
                RowDomain row => (row.Columns, null),
                _ => ((IReadOnlyList<Column>?)null, (IEnumerable<string>?)null),
            };
            Add(sys.Name, sys.SourceLabel, sys.BodyText, columns, with, sys.Domain switch
                {
                    PixelDomain pixel => [pixel.Image],
                    RelationDomain relation => [relation.Type],
                    _ => sys.EventsSent,
                },
                sys.Domain switch
                {
                    EventDomain evt => [evt.Type],
                    ChangeEventDomain change => [SpineChangeEvents.DisplayName(change)],
                    RelationDomain relation => [relation.Type],
                    _ when sys.EventsRead.Count > 0 => [.. sys.EventsRead],
                    _ => null,
                });
        }
        foreach (SpineGeometrySystem sys in ir.GeometrySystems)
            Add(sys.Name, sys.SourceLabel, sys.BodyText, sys.Meshlet.Columns, sys.Meshlet.With, []);
        foreach (SpineCornerSystem sys in ir.CornerSystems)
            Add(sys.Name, sys.SourceLabel, sys.BodyText, sys.Corner.Columns, sys.Corner.With, []);
        foreach (SpineFragmentSystem look in ir.FragmentSystems)
            Add(look.Name, look.SourceLabel, look.BodyText, look.Domain.Columns, look.Domain.With,
                look.Merges.Select(m => pools.FirstOrDefault(p => m.TargetExpr.StartsWith(p, StringComparison.Ordinal)) ?? Frame));
        return uses;
    }

    [GeneratedRegex(@"\b(?:(?<how>get|has|at|count|relations)\s*<\s*(?<kind>\w+)\s*>|(?<how>add|remove)\s+(?<kind>\w+))")]
    private static partial Regex Touch();

    [GeneratedRegex(@"\bemit\s+(?<kind>\w+)\s*\(")]
    private static partial Regex Emitted();

    [GeneratedRegex(@"\b(?:indexCount|indexEntity|indexRangeCount|indexRangeEntity|indexValueCount|indexValue|incomingCount|incomingEntity)\s*<\s*(?<kind>\w+)\s*>")]
    private static partial Regex Lookup();

    [GeneratedRegex(@"\b[A-Za-z_]\w*\b")]
    private static partial Regex Word();
}
