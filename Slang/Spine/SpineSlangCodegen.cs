using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Emits unified Slang source from typed <see cref="SpineIr"/> using <see cref="SpineAbi"/>,
/// <see cref="SpineBodyLowerer"/> and <see cref="SpineDispatch"/> (zero regex passes).
/// </summary>
internal static class SpineSlangCodegen
{
    /// <summary>An entry's source, and the unit whose batch compiles it (<see cref="SpineLink.Plan"/>: the plan's).</summary>
    public sealed record EmittedEntry(string EntryPoint, string Stage, string Suffix, string Name, int Index, int Unit = SpineLink.Plan);

    /// <summary>
    /// A plan's Slang: its modules' texts (the runtime, two a unit, the tools; Docs/xslang/spine.md §2.1), the plan's
    /// own declarations its plan-wide passes compile against, the link's numbers, and every entry by stage.
    /// </summary>
    public sealed record EmittedModule(
        string Runtime,
        IReadOnlyList<SpineUnitHeader.Text> Units,
        string Tools,
        string Plan,
        SpineLink Link,
        SpineSlots Slots,
        IReadOnlyList<EmittedEntry> ComputeEntries,
        IReadOnlyList<EmittedEntry> MeshEntries,
        IReadOnlyList<EmittedEntry> FragmentEntries,
        IReadOnlyList<EmittedEntry> VertexEntries,
        IReadOnlyList<SpineDispatch> Dispatches,
        SpineWorldLayout World,
        SpineFusedCodegen.Sources Fuse)
    {
        /// <summary>Every module's text and the plan's as one, to read (as the tests do), not to compile.</summary>
        public string Text => Runtime + string.Concat(Units.Select(u => u.Declarations + u.Functions)) + Tools + Plan;
    }

    public const string InitEntry = "_spine_init";
    public const string LayoutEntry = "_spine_layout";
    public const string PrepEntry = "_spine_prep";
    public const string SortEntry = "_spine_sort";
    public const string PrepArgsEntry = "_spine_prep_args";
    public const string QuadEntry = "_spine_quad";

    public static string MainEntry(string system) => $"_spine_d1_{system}";
    public static string ArgsEntry(string system) => $"_spine_args_{system}";

    /// <summary>Every batched system's args (<see cref="SpineDispatch.Batched"/>), a thread each.</summary>
    public const string ArgsAllEntry = "_spine_args_all";

    /// <summary>The batched systems' args functions and <c>_spineArgsAll(t)</c> running the t-th.</summary>
    private static string ArgsAllFunctions(SpineIr ir, IReadOnlyList<SpineDispatch> batched)
    {
        var sb = new System.Text.StringBuilder();
        foreach (SpineDispatch d in batched)
            sb.AppendLine(d.ArgsFunction);
        sb.AppendLine("void _spineArgsAll(uint t)\n{\n    switch (t)\n    {");
        for (int k = 0; k < batched.Count; k++)
            sb.AppendLine($"    case {k}u: {SpineDispatch.ArgsOf(ir.Doll1Systems[batched[k].Index].Name)}(); break;");
        sb.AppendLine("    default: break;\n    }\n}");
        return sb.ToString();
    }


    /// <summary>The entry over every batched system's args, a thread each.</summary>
    private static string ArgsAll(string functions) => functions +
        $"[shader(\"compute\")] [numthreads({SpinePlan.ArgsAllThreads}, 1, 1)]\nvoid {ArgsAllEntry}(uint3 _tid : SV_GroupThreadID, uint3 _wg : SV_GroupID)\n{{\n{SpineAbi.Enter}\n    if (_spineHeld()) return;\n    if (_tid.x == 0u) _spineArgsAll(_wg.x);\n}}\n";

    public static string CornerEntry(string system) => $"_spine_d2c_{system}";

    /// <param name="ir">The program, its declarations in unit order (<see cref="SpineUnitNumbers.Order"/>).</param>
    public static EmittedModule EmitAll(SpineIr ir, SpineOwners owners, SpineInstrumentation? instrumentation = null, bool ambient = false)
    {
        SpineSlots slots = SpineUnitNumbers.Renumber(AssignSlots(ir), ir, owners);
        // A query per unfiltered `each entity` system, unit by unit, then draw prep's over the archetypes wearing some look's key kind,
        // or a link to a material or theme that may.
        var queries = new SpineQuery?[ir.Doll1Systems.Count];
        int q = 0;
        foreach (int i in Enumerable.Range(0, ir.Doll1Systems.Count).OrderBy(i => owners.Rank(owners.System(ir.Doll1Systems[i].Name))))
            if (ir.Doll1Systems[i].Domain is EntityDomain ed && ed.Where is null)
                queries[i] = QueryOf(q++, ed, slots);
        var prep = new SpineQuery(q++, [], [], [.. ir.FragmentSystems.Select(f => SpineRuntimeCodegen.LookKey(f, slots))
            .Concat([SpineVertexSources.IndexOf(slots, SpineLinks.Material), SpineVertexSources.IndexOf(slots, SpineLinks.Theme)]).Where(k => k >= 0).Distinct()]);
        var layout = WorldLayout(ir, slots, q);
        var link = new SpineLink();
        SpineUnitNumbers.Link(link, ir, slots, owners);
        string runtime = SpineAbi.Runtime(layout, slots.BdaSlotCount, link, ambient);
        List<SpineUnitHeader.Text> units = SpineUnitHeader.EmitAll(ir, slots, owners, link);
        string tools = link.Externs(SpineLink.Tools) + SpineUnitHeader.Tools(instrumentation, ir, slots, owners);
        // The base unit's systems compile in the plan's batch; every other unit's compile in its own.
        int Unit(string label, string _) =>
            owners.Of(label) is 0 ? SpineLink.Plan : owners.Of(label);
        var names = new SpineNames(slots);
        int prepArgs = ir.Doll1Systems.Count;

        List<EmittedEntry> compute =
        [
            new(InitEntry, "compute", SpineRuntimeCodegen.Init(ir, layout, slots), InitEntry, -1),
            new(SpineCarryCodegen.Entry, "compute", SpineCarryCodegen.Source(), SpineCarryCodegen.Entry, -1),
            new(LayoutEntry, "compute", SpineRuntimeCodegen.LayoutProbe(slots), LayoutEntry, -1),
            new(PrepArgsEntry, "compute", SpineDrawStreamsCodegen.PrepArgs(prep, prepArgs, layout.KeyWords, SpinePairs.Mesh(ir).Count), PrepArgsEntry, -1),
            new(PrepEntry, "compute", SpineRuntimeCodegen.Prep(ir, slots, prep, names), PrepEntry, -1),
            new(SortEntry, "compute", SpineDrawStreamsCodegen.Sort(prepArgs + 1, SpinePairs.Mesh(ir).Count), SortEntry, -1),
            new(SpineBackdropCodegen.FirstEntry, "compute", SpineBackdropCodegen.First(), SpineBackdropCodegen.FirstEntry, -1),
            new(SpineBackdropCodegen.DownEntry, "compute", SpineBackdropCodegen.Down(), SpineBackdropCodegen.DownEntry, -1),
            new(SpineUploadCodegen.Entry, "compute", SpineUploadCodegen.Source(), SpineUploadCodegen.Entry, -1),
        ];
        List<SpineDispatch> dispatches = [];
        var statics = new SpineStatics(ir);
        for (int i = 0; i < ir.Doll1Systems.Count; i++)
            dispatches.Add(SpineDispatch.Of(ir.Doll1Systems[i], i, names, queries[i], layout.KeyWords, statics, slots) with { Query = queries[i]?.Index ?? 0 });
        // The framed first: a frame's start works out only those (SpinePlan.FramedArgs), playback every one.
        List<SpineDispatch> batched = [.. dispatches.Where(d => d.Batched).OrderBy(d => d.Framed ? 0 : 1)];
        string plan = link.Externs(SpineLink.Plan) + SpineWorldAbi.Tables(slots) + SpineRelations.Playback(slots) + SpinePick.Header(slots) + SpineWorldListCode.Header(ir) + SpineKindRows.Header(slots) + SpineTimeline.Header(slots) + SpineWatch.Header(slots)
            + SpineIndexHeader.Plan(ir, slots) + SpineSceneHeader.Emit(slots) + SpineDrawStreamsCodegen.Keep + ArgsAllFunctions(ir, batched) + string.Concat(SpineAbi.ProbedTypes(slots).Select(p => $"struct {p.Probe} {{ {p.Type} v; }};\n"));
        compute.Add(new EmittedEntry(ArgsAllEntry, "compute", ArgsAll(""), ArgsAllEntry, -1));
        compute.Add(new EmittedEntry(SpinePlaybackCodegen.Entry, "compute", SpinePlaybackCodegen.Source(batched.Count, slots), SpinePlaybackCodegen.Entry, -1));

        var bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < ir.Doll1Systems.Count; i++)
        {
            SpineDoll1System sys = ir.Doll1Systems[i];
            (string function, string entry) = EmitDoll1Entry(sys, dispatches[i], slots, names, queries[i], i);
            // The edit step's helpers are its own: in the shared header every entry would parse them (~0.6 s a build).
            if (sys.Name == SpineEdits.Step)
                (function, entry) = (SpineEditHeader.Emit(slots) + function, SpineEditHeader.Emit(slots) + entry);
            if (sys.Test is { } test)
                (function, entry) = (SpineGateCodegen.Args(ir, dispatches, test) + function, SpineGateCodegen.Args(ir, dispatches, test) + entry);
            bodies[sys.Name] = function;
            compute.Add(new EmittedEntry(MainEntry(sys.Name), "compute", entry, sys.Name, i, Unit(sys.SourceLabel, function)));
            if (dispatches[i].ArgsSuffix is { } args)
                compute.Add(new EmittedEntry(ArgsEntry(sys.Name), "compute", args, sys.Name, i, Unit(sys.SourceLabel, function)));
        }

        // A mesh shader a mesh pair: its meshlet system, reading its records at the pair's place.
        List<EmittedEntry> mesh = [];
        IReadOnlyList<SpineMeshPair> meshPairs = SpinePairs.Mesh(ir);
        for (int p = 0; p < meshPairs.Count; p++)
        {
            SpineGeometrySystem sys = ir.GeometrySystems[meshPairs[p].Geometry];
            string entry = $"_spine_d2_{sys.Name}_{p}";
            string source = SpineDrawCodegen.Doll2(sys, entry, p, slots, names);
            mesh.Add(new EmittedEntry(entry, "mesh", source, sys.Name, meshPairs[p].Geometry, Unit(sys.SourceLabel, source)));
        }

        List<EmittedEntry> fragment = [];
        for (int i = 0; i < ir.FragmentSystems.Count; i++)
        {
            SpineFragmentSystem sys = ir.FragmentSystems[i];
            string entry = $"_spine_d3_{sys.Name}";
            string source = SpineDrawCodegen.Doll3(sys, entry, slots, names, instrumentation);
            fragment.Add(new EmittedEntry(entry, "fragment", source, sys.Name, i, Unit(sys.SourceLabel, source)));
        }

        List<EmittedEntry> vertex = [new(QuadEntry, "vertex", SpineVertexSources.QuadVertex(slots), QuadEntry, -1)];
        for (int i = 0; i < ir.CornerSystems.Count; i++)
        {
            SpineCornerSystem sys = ir.CornerSystems[i];
            string entry = CornerEntry(sys.Name);
            string source = SpineDrawCodegen.Corner(sys, entry, slots, names);
            vertex.Add(new EmittedEntry(entry, "vertex", source, sys.Name, i, Unit(sys.SourceLabel, source)));
        }
        return new EmittedModule(runtime, units, tools, plan, link, slots, compute, mesh, fragment, vertex, dispatches, layout,
            new SpineFusedCodegen.Sources(bodies, "", SpinePlaybackCodegen.Functions(batched.Count, slots)));
    }

    /// <summary>The world's layout, its caps the largest any module's <c>world { … }</c> asks for, else the defaults.</summary>
    private static SpineWorldLayout WorldLayout(SpineIr ir, SpineSlots slots, int queries)
    {
        var constants = new SpineConstants(ir.Helpers);
        long? Cap(string key)
        {
            List<long> requested = [.. (ir.WorldCaps ?? []).Where(caps => caps.ContainsKey(key)).Select(caps => constants.Evaluate(caps[key])
                ?? throw new XsError("spine", 0, $"world {key}: '{caps[key]}' isn't a whole-number constant"))];
            return requested.Count == 0 ? null : requested.Max();
        }
        var defaults = new SpineWorldLayout(ir.WorldEntities, ir.CpuEntities, slots.Components.Count, slots.Tags.Count, queries);
        return new SpineWorldLayout(ir.WorldEntities, ir.CpuEntities, slots.Components.Count, slots.Tags.Count, queries,
            archetypes: (int)(Cap("archetypes") ?? defaults.Archetypes),
            commands: (int)(Cap("commands") ?? defaults.Commands),
            valueBytes: (int)(Cap("values") ?? defaults.ValueBytes),
            poolBytes: Cap("pool") ?? defaults.PoolBytes);
    }

    /// <summary>An <c>each entity</c> system's query: its <c>in</c> and <c>inout</c> columns and <c>with</c> kinds required, <c>without</c> excluded.</summary>
    private static SpineQuery QueryOf(int index, EntityDomain domain, SpineSlots slots)
    {
        int KindOf(string name) =>
            slots.Components.FirstOrDefault(c => c.Name == name)?.Kind ?? slots.Tags.FirstOrDefault(t => t.Name == name)?.Kind ?? -1;
        List<int> all = [.. domain.Columns.Where(c => c.Access != Access.Out).Select(c => KindOf(c.Type)), .. domain.With.Select(KindOf)];
        List<int> none = [.. domain.Without.Select(KindOf)];
        return new SpineQuery(index, [.. all.Where(k => k >= 0).Distinct()], [.. none.Where(k => k >= 0).Distinct()]);
    }

    /// <summary>BDA slots, presence kinds and CPU-known capacities; strides stay 0 until reflection reads them.</summary>
    private static SpineSlots AssignSlots(SpineIr ir)
    {
        var constants = new SpineConstants(ir.Helpers);
        int next = SpinePlan.FirstUserSlot;

        List<SpineComponentSlot> components = [];
        for (int i = 0; i < ir.Components.Count; i++)
            components.Add(new SpineComponentSlot(ir.Components[i].Name, i, 0, new Dictionary<string, SpineFieldSlot>(), ir.Components[i].Module,
                ir.Components[i].Index, ir.Components[i].IndexField, ir.Components[i].IndexValueType));

        List<SpineTagBit> tags = [];
        for (int i = 0; i < ir.Tags.Count; i++)
            tags.Add(new SpineTagBit(ir.Tags[i].Name, components.Count + i, ir.Tags[i].Module, ir.Tags[i].Prefab));

        List<SpineInboxSlot> inboxes = [];
        for (int i = 0; i < ir.Inboxes.Count; i++)
            inboxes.Add(new SpineInboxSlot(ir.Inboxes[i].Name, ir.Inboxes[i].Type, next++, 0, i));

        List<SpineOutboxSlot> outboxes = [];
        foreach (SpineOutbox ob in ir.Outboxes)
        {
            int rows = (int)Math.Clamp(constants.Evaluate(ob.CapacityExpr) ?? SpineOutbox.DefaultRows, 1, int.MaxValue);
            outboxes.Add(new SpineOutboxSlot(ob.Name, ob.Type, next++, 0, rows, ob.HostSized));
        }

        List<SpineListSlot> lists = [];
        foreach (SpineLocalList list in ir.Lists)
        {
            long rows = constants.Evaluate(list.Capacity)
                ?? throw new XsError(list.System, 0, $"system {list.System}: list {list.Name}'s capacity '{list.Capacity}' isn't a whole-number constant");
            rows += list.PerIds?.For(ir.WorldEntities) ?? 0;
            lists.Add(new SpineListSlot(list.Global, list.Type, next++, 0, (int)Math.Clamp(rows, 1, int.MaxValue)) { PerIds = list.PerIds });
        }

        List<SpineBufferSlot> buffers = [];
        foreach (SpineBufferPool pool in ir.BufferPools)
        {
            long rows = constants.Evaluate(pool.Rows)
                ?? throw new XsError(pool.SourceLabel, pool.Line, $"pool Buffer {pool.Name}: rows '{pool.Rows}' isn't a whole-number constant");
            buffers.Add(new SpineBufferSlot(pool.Name, pool.ElementType, next++, 0, pool.Count, (int)Math.Clamp(rows, 1, int.MaxValue),
                pool.File, pool.Asset) { Scratch = pool.Scratch });
        }

        List<SpineEventSlot> events = [];
        foreach (SpineEvent evt in ir.Events)
        {
            long capacity = evt.CapacityExpr is null ? SpineEvents.DefaultCapacity : constants.Evaluate(evt.CapacityExpr)
                ?? throw new XsError(evt.SourceLabel, evt.Line, $"event {evt.Name}: capacity '{evt.CapacityExpr}' isn't a whole-number constant");
            if (capacity < 1 || capacity > SpineEvents.MaxCapacity)
                throw new XsError(evt.SourceLabel, evt.Line, capacity < 1
                    ? $"event {evt.Name}: capacity {capacity} must be at least 1"
                    : $"event {evt.Name}: capacity {capacity} is above {SpineEvents.MaxCapacity}, the most one sort workgroup handles; a larger event stream is not supported yet");
            int cap = (int)capacity, sortSize = 1;
            while (sortSize < cap) sortSize <<= 1;
            bool consumed = ir.Doll1Systems.Any(s => s.Consumes(evt.Name));
            events.Add(new SpineEventSlot(evt.Name, next++, next++, next++, 0, cap, sortSize, consumed) { Module = evt.Module });
        }
        foreach (SpineChangeStream stream in SpineChangeEvents.Streams(ir))
        {
            int cap = SpineEvents.DefaultCapacity, sortSize = 1;
            while (sortSize < cap) sortSize <<= 1;
            int subjectKind = SpineChangeEvents.Subject(ir, stream, components, tags);
            events.Add(new SpineEventSlot(stream.Display, next++, next++, next++, 0, cap, sortSize, true,
                stream.Code, stream.Kind, subjectKind, stream.Subject));
        }

        List<SpineRelationSlot> relations = SpineRelations.Slots(ir, constants, ref next);
        List<SpineIndexSlot> indexes = SpineIndex.Slots(ir, components, ref next);
        int scratch = SpineScene.Present(ir) ? next++ : -1;
        var slots = new SpineSlots(components, tags, inboxes, outboxes, lists, buffers, events, relations, indexes, Math.Max(next, SpinePlan.FirstUserSlot))
        {
            SceneScratchSlot = scratch,
        };
        slots = slots with { Scene = SpineSceneCode.Create(ir, slots) };
        return slots with { Edit = SpineEditCode.Create(ir, slots) };
    }

    private static (string Function, string Entry) EmitDoll1Entry(SpineDoll1System sys, SpineDispatch dispatch, SpineSlots slots, SpineNames names, SpineQuery? query, int systemIndex)
    {
        var sb = new StringBuilder();
        (string hoisted, string body) = HoistGroupShared(sys.BodyText);
        if (hoisted.Length > 0)
            sb.AppendLine(hoisted);

        // The body is a function of its thread, so a fused run (SpineFusedCodegen) calls it as the entry does.
        sb.AppendLine($"void {BodyOf(sys.Name)}(uint3 _tid, uint3 _gid, uint3 _wg)");
        sb.AppendLine("{");
        sb.AppendLine(SpineLaps.Begin(sys.Name));
        sb.AppendLine("    _spineSeqStart(_tid.x + (_tid.y << 12u));");

        if (sys.Repeat is { } rep)
            sb.AppendLine($"    uint {rep.Round} = _spineRound;");
        foreach (SpineLocalList list in sys.Lists)
            sb.AppendLine($"    {list.Type}* {list.Name} = _spineList_{list.Global}();");
        if (sys.EventsSent.Count > 0 || slots.Events.Any(evt => evt.Consumed && SpineEvents.Emits(body, evt.Name)))
            sb.AppendLine($"    _spineEmitStart({systemIndex}u, _tid.x + (_tid.y << 20u));");

        switch (sys.Domain)
        {
            case OnceDomain:
                sb.AppendLine("    if (_tid.x != 0u) return;");
                break;
            case EntityDomain ed:
                if (ed.Where is null)
                {
                    sb.AppendLine(query!.Locate("_tid.x", ed.Entity, "_spineQueryAt"));
                    sb.AppendLine(SpineAssertHits.Enter(body));
                    foreach (Column col in ed.Columns)
                    {
                        if (slots.Components.FirstOrDefault(c => c.Name == col.Type) is not { } slot)
                            continue;
                        sb.AppendLine(col.Access == Access.Out
                            ? $"    {col.Type} {col.Name} = ({col.Type})0;"
                            : $"    {col.Type} {col.Name} = *({col.Type}*)(_spineColumn(_arch, {slot.Kind}u) + uint64_t(_row) * _spineStride_{col.Type});");
                    }
                }
                else
                {
                    SpineIndexFilter.Enter(sb, ed, slots, names, body);
                }
                break;
            case IndexDomain idx:
                sb.AppendLine($"    uint {idx.Index} = _tid.x;");
                if (!idx.Groups)
                    sb.AppendLine($"    if ({idx.Index} >= uint({SpineBodyLowerer.LowerExpression(idx.Count, names, slots.Components, slots.Tags, slots.Indexes)})) return;");
                break;
            case EventDomain evt:
                sb.AppendLine($"    if (_tid.x >= {SpineEvents.CountFn(evt.Type)}()) return;");
                sb.AppendLine($"    {evt.Type} {evt.Row} = {SpineEvents.GetFn(evt.Type)}(_tid.x);");
                break;
            case ChangeEventDomain change:
                SpineEventSlot changeSlot = names.ChangeEvent(change);
                sb.AppendLine($"    if (_tid.x >= {SpineEvents.CountFn(changeSlot.Identifier)}()) return;");
                sb.AppendLine($"    {changeSlot.RowType} {change.Row} = {SpineEvents.GetFn(changeSlot.Identifier)}(_tid.x);");
                break;
            case RelationDomain rel:
                sb.Append(SpineRelations.Enter(rel));
                break;
            case PixelDomain px:
                sb.AppendLine($"    if (any(float2(_tid.xy) >= screenSize)) return;");
                sb.AppendLine($"    SpinePixelInput {px.Pixel}; {px.Pixel}.at = _tid.xy; {px.Pixel}.value = float4(0.0, 0.0, 0.0, 1.0);");
                break;
        }

        string writeBack = SpineWriteBack.Of(sys, slots);
        string lowered = SpineBodyLowerer.Lower(body, slots.Components, slots.Tags, isFragment: false, names: names,
            events: slots.Events, indexes: slots.Indexes, label: sys.SourceLabel, startLine: sys.BodyLine);
        sb.AppendLine(SpineLines.Mark(sys.SourceLabel, sys.BodyLine, SpineReturns.Rewrite(lowered, writeBack)));
        if (writeBack.Length > 0)
            sb.AppendLine("    " + writeBack);

        sb.AppendLine("}");
        string function = sb.ToString();
        sb.AppendLine($"[shader(\"compute\")] [numthreads({dispatch.GroupSizeX}, {dispatch.GroupSizeY}, 1)]");
        sb.AppendLine($"void {MainEntry(sys.Name)}(uint3 _tid : SV_DispatchThreadID, uint3 _gid : SV_GroupThreadID, uint3 _wg : SV_GroupID)");
        sb.AppendLine($"{{\n{SpineAbi.Enter}\n    if (_spineHeld()) return;\n    {BodyOf(sys.Name)}(_tid, _gid, _wg);\n}}");
        return (function, sb.ToString());
    }

    /// <summary>A system's body as a function of its thread (<c>_tid</c>, <c>_gid</c>, <c>_wg</c>).</summary>
    public static string BodyOf(string system) => $"_spineBody_{system}";

    private static (string Hoisted, string Body) HoistGroupShared(string raw)
    {
        if (!raw.Contains("groupshared", StringComparison.Ordinal))
            return ("", raw);

        var hoisted = new StringBuilder();
        var body = new StringBuilder(raw.Length);
        int pos = 0;
        while (pos < raw.Length)
        {
            int idx = raw.IndexOf("groupshared ", pos, StringComparison.Ordinal);
            if (idx < 0)
            {
                body.Append(raw.AsSpan(pos));
                break;
            }
            body.Append(raw.AsSpan(pos, idx - pos));
            int semi = raw.IndexOf(';', idx);
            if (semi < 0)
            {
                body.Append(raw.AsSpan(idx));
                break;
            }
            hoisted.AppendLine(raw.Substring(idx, semi - idx + 1));
            pos = semi + 1;
        }
        return (hoisted.ToString(), body.ToString());
    }
}
