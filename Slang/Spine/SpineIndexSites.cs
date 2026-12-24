using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Where a frame list's indexes are built (Docs/xslang/frame-lists.md §8.1): before a call that reads one, when something
/// since its last build may have changed it, and after the last call for a look that reads one. So a lookup sees what every
/// call before it did, and an index read in one place is built once. Each place has its own copy of the build's steps.
/// </summary>
internal sealed class SpineIndexSites
{
    private readonly SpineIr _ir;
    private readonly IReadOnlyList<SpineIndexSource> _sources;
    private readonly IReadOnlyDictionary<string, SpineEffects> _effects;
    private readonly Dictionary<string, List<XsToken>> _helpers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _built = new(StringComparer.Ordinal);

    private SpineIndexSites(SpineIr ir, IReadOnlyList<SpineIndexSource> sources)
    {
        _ir = ir;
        _sources = sources;
        _effects = SpineChangeEvents.Effects(ir);
        foreach (SpineHelper helper in ir.Helpers)
        {
            if (!_helpers.TryGetValue(helper.Name ?? "", out List<XsToken>? tokens))
                _helpers[helper.Name ?? ""] = tokens = [];
            tokens.AddRange(Lexer.Read(helper.Text, "<spine-index>"));
        }
    }

    /// <summary>The plan's systems with every build in place, for a program whose steps run in <paramref name="row"/>'s order.</summary>
    public static List<SpineDoll1System> Place(SpineIr ir, IReadOnlyList<SpineIndexSource> sources, IReadOnlyList<string> row) =>
        new SpineIndexSites(ir, sources).Systems(row);

    private List<SpineDoll1System> Systems(IReadOnlyList<string> row)
    {
        Dictionary<string, SpineDoll1System> byName = _ir.Doll1Systems.ToDictionary(s => s.Name, StringComparer.Ordinal);
        Dictionary<string, List<SpineDoll1System>> before = new(StringComparer.Ordinal);
        Dictionary<string, IReadOnlyList<string>> after = new(StringComparer.Ordinal);
        HashSet<string> fresh = new(StringComparer.Ordinal);
        SpineStart? start = null;
        bool inStep = false;
        string? previous = null;
        foreach (string name in row)
        {
            SpineDoll1System system = byName[name];
            // A Start's calls may be skipped whole and a FixedStep's may run many times or not at all, so what is built
            // outside either counts for nothing in it, and the other way round.
            if (previous is null || system.Start != start || system.InStep != inStep)
                fresh.Clear();
            (start, inStep) = (system.Start, system.InStep);
            SpineIndexSource[] stale = [.. _sources.Where(s => !fresh.Contains(s.Name) && Reads(system, s.Name))];
            if (stale.Length > 0)
            {
                List<SpineDoll1System>[] builds = [.. stale.Select(s => Build(s, previous, start, inStep))];
                before[name] = [.. builds.SelectMany(b => b)];
                after[name] = [.. system.After, .. builds.Select(b => b[^1].Name)];
                fresh.UnionWith(stale.Select(s => s.Name));
            }

            fresh.ExceptWith(_sources.Where(s => Changes(system, s)).Select(s => s.Name));
            previous = name;
        }

        if (start is not null)
            fresh.Clear();
        List<SpineDoll1System> last = [.. _sources.Where(s => !fresh.Contains(s.Name) && Drawn(s.Name)).SelectMany(s => Build(s, previous, null))];
        List<SpineDoll1System> placed = [];
        foreach (SpineDoll1System system in _ir.Doll1Systems)
        {
            placed.AddRange(before.GetValueOrDefault(system.Name) ?? []);
            placed.Add(after.TryGetValue(system.Name, out IReadOnlyList<string>? follows) ? system with { After = follows } : system);
            if (system.Name == previous)
                placed.AddRange(last);
        }

        return previous is null ? [.. placed, .. last] : placed;
    }

    /// <summary>One build's steps, a chain after <paramref name="previous"/> and what the host wrote.</summary>
    private List<SpineDoll1System> Build(SpineIndexSource source, string? previous, SpineStart? start, bool inStep = false)
    {
        int site = _built[source.Name] = _built.GetValueOrDefault(source.Name, -1) + 1;
        List<SpineDoll1System> steps = [];
        foreach (SpineDoll1System step in SpineIndex.Systems(source, site))
            steps.Add(step with { Start = start, InStep = inStep, After = steps.Count > 0 ? [steps[^1].Name] : [SpineCpuComponents.Step, SpineEdits.Step, .. previous is null ? (string[])[] : [previous]] });
        return steps;
    }

    private bool Reads(SpineDoll1System system, string index)
    {
        if (system.Domain is EntityDomain { Where: { } filter } && filter.Name == index)
            return true;
        string count = system.Domain switch { IndexDomain d => d.Count, GroupsDomain d => d.Count, _ => "" };
        return Reads($"{system.BodyText}\n{count}", index);
    }

    private bool Reads(string text, string index) =>
        Reached(text).Any(tokens => Enumerable.Range(0, tokens.Count).Any(k => SpineIndex.IsLookup(tokens, k, out _, out string type) && type == index));

    /// <summary>Whether a look, or what places its corners, reads the index.</summary>
    private bool Drawn(string index) => _ir.FragmentSystems.Select(s => s.BodyText).Concat(_ir.GeometrySystems.Select(s => s.BodyText))
        .Concat(_ir.CornerSystems.Select(s => s.BodyText)).Any(body => Reads(body, index));

    /// <summary>Whether a step, or playback after it, may change what the index holds.</summary>
    private bool Changes(SpineDoll1System system, SpineIndexSource source)
    {
        SpineEffects effects = _effects[system.Name];
        if (effects.AllShape || effects.Despawn)
            return true;
        if (source.Component is not { } component)
            return effects.RelationAdds.Contains(source.Name) || effects.RelationRemoves.Contains(source.Name);
        return effects.Adds.Contains(component) || effects.Removes.Contains(component)
            || system.Domain is EntityDomain { Columns: var columns } && columns.Any(c => c.Type == component && c.Access != Access.In)
            || Reached(system.BodyText).Any(tokens => Points(tokens, component));
    }

    /// <summary>Whether code takes a pointer to the component (<c>at&lt;T&gt;(e)</c>), which it may write through.</summary>
    private static bool Points(List<XsToken> tokens, string component) =>
        Enumerable.Range(0, Math.Max(tokens.Count - 2, 0)).Any(k => tokens[k].Is("at") && tokens[k + 1].Is("<") && tokens[k + 2].Is(component));

    /// <summary>A body's tokens, and those of every helper it reaches.</summary>
    private List<List<XsToken>> Reached(string body)
    {
        List<List<XsToken>> reached = [Lexer.Read(body, "<spine-index>")];
        HashSet<string> seen = new(StringComparer.Ordinal) { "" };
        if (_helpers.TryGetValue("", out List<XsToken>? unnamed))
            reached.Add(unnamed);
        for (int at = 0; at < reached.Count; at++)
            foreach (XsToken token in reached[at])
                if (token.IsWord && _helpers.TryGetValue(token.Text, out List<XsToken>? helper) && seen.Add(token.Text))
                    reached.Add(helper);
        return reached;
    }
}
