using System;
using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Link components and indexed components on the Spine (Docs/xslang/spine.md §9.4h). An indexed component's one field is
/// its indexed value; a link component's one field is an <c>Entity</c> it links to (indexed by that entity's id). For
/// each index some system reads, a generated build pipeline runs at the frame's start, right after the CPU components
/// step (a frame list's, before the calls that read it: <see cref="SpineIndexSites"/>): a one-thread gate checks the index's dirty flag (set when the component's values or membership or the link
/// relation's rows changed) and schedules a contention-free multi-workgroup build only when needed — entries gathered in
/// ascending source id order (an id scan for a component, a two-pass gather for another feature's rows), stable 8-bit
/// radix passes over the key's digits that differ between entries, and a distinct-values compaction. Lookups
/// binary-search the sorted entries, so their semantics are unchanged and the order within a value is ascending source
/// entity id. A clean frame runs only the gate; an index nothing reads costs nothing: no step, no slots, no buffer.
/// </summary>
public static class SpineIndex
{
    /// <summary>Entries an index has room for in a new world. One three quarters full asks the host for more (<see cref="SpineIndexBuild"/>).</summary>
    public const int Capacity = 16384;

    /// <summary>Threads of one index build workgroup (a radix block, the gather, the values compaction or a lookup scan).</summary>
    public const int Threads = 256;

    /// <summary>Words of an index's meta buffer: entry count, distinct count, dirty flag, scratch, the build's own, then <see cref="MetaCapacity"/>.</summary>
    public const int MetaWords = 8;

    /// <summary>The meta word the host keeps: the entries the index has room for now.</summary>
    public const int MetaCapacity = 7;

    /// <summary>Radix passes for a 32-bit key (one 8-bit digit a pass); entries gather in ascending source id order, so a
    /// stable sort by key alone leaves equal keys in ascending id order.</summary>
    public const int RadixPasses = 4;

    /// <summary>Generated build steps' names start this way (starts <c>xanadu</c>: hidden from the graph).</summary>
    internal const string BuildPrefix = "xanaduIndex_";

    /// <summary>The generated build step's name for index <paramref name="name"/>, the <paramref name="site"/>th place it is built.</summary>
    public static string BuildStep(string name, int site = 0) => site == 0 ? BuildPrefix + name : $"{BuildPrefix}{name}__{site}";

    /// <summary>The Slang name of an index helper (<c>Index</c>, <c>Entity</c>, <c>IncomingCount</c>, …) for <paramref name="name"/>.</summary>
    internal static string Helper(string kind, string name) => $"_spine{kind}_{name}";

    /// <summary>The intrinsic words a system body may call for an index lookup, all taking <c>&lt;Type&gt;(…)</c>.</summary>
    internal static readonly string[] Lookups =
        ["indexCount", "indexEntity", "indexRangeCount", "indexRangeEntity", "indexValueCount", "indexValue", "incomingCount", "incomingEntity"];

    /// <summary>Whether <paramref name="tokens"/> at <paramref name="k"/> is an index lookup call; gives its word and type.</summary>
    internal static bool IsLookup(IReadOnlyList<XsToken> tokens, int k, out string lookup, out string type)
    {
        lookup = type = "";
        if (k + 4 >= tokens.Count || !tokens[k].IsWord || Array.IndexOf(Lookups, tokens[k].Text) < 0
            || !tokens[k + 1].Is("<") || !tokens[k + 2].IsWord || !tokens[k + 3].Is(">") || !tokens[k + 4].Is("("))
            return false;
        lookup = tokens[k].Text;
        type = tokens[k + 2].Text;
        return true;
    }

    /// <summary>
    /// <paramref name="ir"/> with the index sources something reads listed in <see cref="SpineIr.Indexes"/> and a build
    /// step for each inserted right after the CPU components step (before every authored system). An index no body or
    /// filter names is left out entirely. A plan with none is returned unchanged.
    /// </summary>
    internal static SpineIr Prepare(SpineIr ir)
    {
        List<SpineIndexSource> sources = Declared(ir);
        HashSet<string> used = Used(ir);
        List<SpineIndexSource> active = [.. sources.Where(source => used.Contains(source.Name))
            .Select(source => SpineScene.Authored(ir, source.Name) == SpineScene.SceneComponent && source.Capacity == 0
                ? source with { Capacity = Math.Max(Capacity, ir.WorldEntities) }
                : source)];
        if (active.Count == 0)
            return ir.Indexes.Count == 0 ? ir : ir with { Indexes = [] };
        if (ir.Row is { } row)
            return ir with { Indexes = active, Doll1Systems = SpineIndexSites.Place(ir, active, row) };

        List<SpineDoll1System> systems = [.. ir.Doll1Systems];
        int at = 0;
        while (at < systems.Count && systems[at].Name == SpineCpuComponents.Step)
            at++;
        List<SpineDoll1System> added = [];
        foreach (SpineIndexSource source in active)
            added.AddRange(Systems(source, 0));
        systems.InsertRange(at, added);
        return ir with { Indexes = active, Doll1Systems = systems };
    }

    /// <summary>The generated step's name for a phase of index <paramref name="name"/>'s build pipeline.</summary>
    /// <summary>Which of the builds of index <paramref name="name"/> a step is of (its site); null for any other step.</summary>
    public static int? SiteOf(string step, string name)
    {
        string first = BuildStep(name) + "_";
        if (!step.StartsWith(first, StringComparison.Ordinal))
            return null;
        string[] rest = step[first.Length..].Split('_');
        return rest.Length == 1 ? 0 : rest is ["", var site, _] && int.TryParse(site, out int at) ? at : null;
    }

    internal static string PhaseStep(string name, string phase, int site = 0) => $"{BuildStep(name, site)}_{phase}";

    /// <summary>The build pipeline's phases for an index source: its suffix and the body call for that step.</summary>
    internal static List<(string Phase, string Call)> Phases(SpineIndexSource source, int site = 0)
    {
        string n = source.Name;
        List<(string, string)> phases = [];
        if (source.Component is null)
            phases.Add(("g", $"{SpineIndexBuild.GatherFn(n)}(_gid.x, {site}u);"));
        else
        {
            phases.Add(("g0", $"{SpineIndexBuild.GatherHistFn(n)}(_gid.x, _wg.x);"));
            phases.Add(("g1", $"{SpineIndexBuild.GatherScanFn(n)}(_gid.x);"));
            phases.Add(("g2", $"{SpineIndexBuild.GatherScatterFn(n)}(_gid.x, _wg.x);"));
            phases.Add(("g3", $"{SpineIndexBuild.GatherDoneFn(n)}(_gid.x, {site}u);"));
        }
        for (int p = 0; p < RadixPasses; p++)
        {
            phases.Add(($"h{p}", $"{SpineIndexBuild.HistFn(n)}(_gid.x, _wg.x, {p}u);"));
            phases.Add(($"s{p}", $"{SpineIndexBuild.ScanFn(n)}(_gid.x, {p}u);"));
            phases.Add(($"w{p}", $"{SpineIndexBuild.ScatterFn(n)}(_gid.x, _wg.x, {p}u);"));
        }
        phases.Add(("v", $"{SpineIndexBuild.ValuesFn(n)}(_gid.x, {site}u);"));
        return phases;
    }

    /// <summary>The gate step then every phase of a source's build pipeline; phase steps take their args from the args table.</summary>
    internal static IEnumerable<SpineDoll1System> Systems(SpineIndexSource source, int site)
    {
        string gate = GateFn(source.Name);
        yield return new SpineDoll1System(BuildStep(source.Name, site), IsPublic: false, new GroupsDomain("1", "1"),
            [], [], [], null, null, null, $"{gate}(_tid.x, {site}u);", [], [], 0, "spine-index");
        foreach ((string phase, string call) in Phases(source, site))
            yield return new SpineDoll1System(PhaseStep(source.Name, phase, site), IsPublic: false, new GroupsDomain("0", Threads.ToString()),
                [], [], [], null, null, null, call, [], [], 0, "spine-index") { Prewritten = true };
    }

    internal static string GateFn(string name) => $"_spineIndexGate_{name}";

    /// <summary>The index sources the plan declares: its indexed and link components, then any another feature adds.</summary>
    private static List<SpineIndexSource> Declared(SpineIr ir)
    {
        List<SpineIndexSource> sources = [];
        foreach (SpineComponent component in ir.Components)
        {
            if (component.Index == ComponentIndexKind.None)
                continue;
            string valueType = component.IndexValueType ?? throw new XsError(component.SourceLabel, component.Line,
                $"{component.Name} is an indexed or link component, so its body is one field declaration");
            sources.Add(new SpineIndexSource(component.Name, component.Index, valueType, component.Name, component.IndexField));
        }
        foreach (SpineIndexSource extra in ir.IndexSources)
            if (!sources.Any(source => source.Name == extra.Name))
                sources.Add(extra);
        return sources;
    }

    /// <summary>Every index name that a system body, a helper, or a query's <c>where</c> filter reads.</summary>
    private static HashSet<string> Used(SpineIr ir)
    {
        HashSet<string> used = new(StringComparer.Ordinal);
        void Scan(string text)
        {
            List<XsToken> tokens = Lexer.Read(text, "<spine-index>");
            for (int k = 0; k < tokens.Count; k++)
                if (IsLookup(tokens, k, out _, out string type))
                    used.Add(type);
        }
        foreach (SpineDoll1System sys in ir.Doll1Systems)
        {
            Scan(sys.BodyText);
            if (sys.Domain is EntityDomain { Where: { } filter })
                used.Add(filter.Name);
            if (sys.Domain is IndexDomain { Count: var threads })
                Scan(threads);
            else if (sys.Domain is GroupsDomain { Count: var groups })
                Scan(groups);
        }
        foreach (SpineGeometrySystem sys in ir.GeometrySystems)
            Scan(sys.BodyText);
        foreach (SpineCornerSystem sys in ir.CornerSystems)
            Scan(sys.BodyText);
        foreach (SpineFragmentSystem sys in ir.FragmentSystems)
            Scan(sys.BodyText);
        foreach (SpineHelper helper in ir.Helpers)
            Scan(helper.Text);
        return used;
    }

    /// <summary>The slot of the index named <paramref name="name"/> in a prepared plan's slots, or null.</summary>
    internal static SpineIndexSlot? Slot(IReadOnlyList<SpineIndexSlot>? indexes, string name) =>
        indexes?.FirstOrDefault(slot => slot.Name == name);

    /// <summary>The dispatch count expression of a filtered entity query: how many entities the index has for its key.</summary>
    internal static string CountExpr(SpineIndexSlot slot, ValueFilter filter, SpineSlots slots, SpineNames names)
    {
        string Lower(string expression) => SpineBodyLowerer.LowerExpression(expression, names, slots.Components, slots.BareNames, slots.Indexes);
        if (filter.IsRange)
            return $"{Helper("IndexRangeCount", slot.Name)}({Lower(filter.Min!)}, {Lower(filter.Max!)})";
        string value = Lower(filter.Value!);
        return slot.Kind == ComponentIndexKind.Link
            ? $"{Helper("IncomingCount", slot.Name)}({value})"
            : $"{Helper("IndexCount", slot.Name)}({value})";
    }

    /// <summary>The expression for the i-th entity of a filtered entity query (<paramref name="index"/> is its thread).</summary>
    internal static string EntityExpr(SpineIndexSlot slot, ValueFilter filter, SpineSlots slots, SpineNames names, string index)
    {
        string Lower(string expression) => SpineBodyLowerer.LowerExpression(expression, names, slots.Components, slots.BareNames, slots.Indexes);
        if (filter.IsRange)
            return $"{Helper("IndexRangeEntity", slot.Name)}({Lower(filter.Min!)}, {Lower(filter.Max!)}, {index})";
        string value = Lower(filter.Value!);
        return slot.Kind == ComponentIndexKind.Link
            ? $"{Helper("IncomingEntity", slot.Name)}({value}, {index})"
            : $"{Helper("IndexEntity", slot.Name)}({value}, {index})";
    }

    /// <summary>The slots of every index the plan builds: its entries, its distinct values and its sort scratch.</summary>
    internal static List<SpineIndexSlot> Slots(SpineIr ir, IReadOnlyList<SpineComponentSlot> components, ref int next)
    {
        List<SpineIndexSlot> indexes = [];
        foreach (SpineIndexSource source in ir.Indexes)
        {
            int kind = source.Component is { } componentName ? components.First(c => c.Name == componentName).Kind : -1;
            int capacity = source.Capacity > 0 ? source.Capacity : Capacity;
            indexes.Add(new SpineIndexSlot(source.Name, source.Kind, source.ValueType, kind, next++, next++, next++,
                capacity, next++, next++));
        }
        return indexes;
    }
}
