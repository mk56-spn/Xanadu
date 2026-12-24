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
        SpineFusedCodegen.Sources Fuse, int TableWords)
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

    /// <summary>The entry over every batched system's args, a thread each.</summary>
    private static string ArgsAll =>
        $"[shader(\"compute\")] [numthreads({SpinePlan.ArgsAllThreads}, 1, 1)]\nvoid {ArgsAllEntry}(uint3 _tid : SV_GroupThreadID, uint3 _wg : SV_GroupID)\n{{\n{SpineAbi.Enter}\n    if (_spineHeld()) return;\n    if (_tid.x == 0u) _spineArgsAll(_wg.x);\n}}\n";

    public static string CornerEntry(string system) => $"_spine_d2c_{system}";

    /// <param name="ir">The program, its declarations in unit order (<see cref="SpineUnitNumbers.Order"/>).</param>
    public static EmittedModule EmitAll(SpineIr ir, SpineOwners owners, SpineInstrumentation? instrumentation = null)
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
            .Concat([SpineKinds.Of(slots, SpineLinks.Material), SpineKinds.Of(slots, SpineLinks.Theme)]).OfType<uint>().Distinct()]);
        var layout = WorldLayout(ir, slots, q);
        var link = new SpineLink(owners.IsEngine);
        SpineUnitNumbers.Link(link, ir, slots, owners);
        SpineWatchers.Link(link, ir, slots, owners, layout.Notes);
        string runtime = SpineAbi.Runtime(layout, link);
        List<SpineUnitHeader.Text> units = SpineUnitHeader.EmitAll(ir, slots, owners, link);
        string tools = link.Declared(SpineLink.Tools) + SpineUnitHeader.Tools(instrumentation, ir, slots, owners);
        // The base unit's systems compile in the plan's batch; every other unit's compile in its own.
        int Unit(string label, string _) =>
            owners.Of(label) is 0 ? SpineLink.Plan : owners.Of(label);
        var names = new SpineNames(slots, ir);
        // The dispatch sizes' table: a row a step, the draw prep's, then the backdrop's levels.
        for (int i = 0; i < ir.Doll1Systems.Count; i++)
            link.Uint(SpineLink.Plan, SpineLink.Args(ir.Doll1Systems[i].Name), i, owners.IsEngine(owners.System(ir.Doll1Systems[i].Name)));
        foreach (FrameNumber n in ir.FrameNumbers)
            link.Uint(SpineLink.Plan, n.Name, n.Value, owners.IsEngine(owners.System(n.Step)));
        string prepArgs = link.Uint(SpineLink.Plan, SpineLink.Args("_prep"), ir.Doll1Systems.Count, engine: true);
        string backdropArgs = link.Uint(SpineLink.Plan, SpineLink.Args("_backdrop"), ir.Doll1Systems.Count + 1, engine: true);

        List<SpineDispatch> dispatches = [];
        var statics = new SpineStatics(ir);
        for (int i = 0; i < ir.Doll1Systems.Count; i++)
            dispatches.Add(SpineDispatch.Of(ir.Doll1Systems[i], i, names, queries[i], statics, slots) with { Query = queries[i]?.Index ?? 0 });
        // The framed first: a frame's start works out only those (SpinePlan.FramedArgs), playback every row.
        List<SpineDispatch> batched = [.. dispatches.Where(d => d.Batched).OrderBy(d => d.Framed ? 0 : 1)];

        // What the engine's passes know of the game, as tables its setup pass writes: every other text is made first.
        var tables = new SpineTables(link);
        SpineQuery.Tables([.. queries.OfType<SpineQuery>(), prep], layout.KindWords, tables);
        tables.Number("_spinePrepQuery", prep.Index);
        SpineArgsRow.Tables(ir, batched, slots, tables);
        string prepSource = SpineRuntimeCodegen.Prep(ir, slots, names, statics, owners, link, tables);
        string shared = SpineWorldAbi.Tables(slots, tables) + layout.Notes.Tables(tables) + SpineWatchers.Due(ir, layout.Notes, slots) + SpineRelations.Playback(slots, tables) + SpinePick.Header(slots) + SpineWorldListCode.Header(ir) + SpineKindRows.Header(slots)
            + SpineTimeline.Header(slots, tables) + SpineWatch.Header(slots, tables) + SpineIndexHeader.Plan(ir, slots) + SpineSceneHeader.Emit(slots) + SpineDrawStreamsCodegen.Keep
            + SpineEditHeader.Emit(slots, tables) + SpineStepCode.Source(ir, slots) + SpineQuery.Update + SpineArgsRow.Source + SpineArgsRow.Functions(ir, batched) + SpineGateCodegen.Args(ir, batched, owners, link, tables)
            + string.Concat(SpineAbi.ProbedTypes(slots).Select(p => $"struct {p.Probe} {{ {p.Type} v; }};\n"));
        List<EmittedEntry> compute =
        [
            new(InitEntry, "compute", SpineRuntimeCodegen.Init(ir, layout, slots, tables), InitEntry, -1),
            new(SpineCarryCodegen.Entry, "compute", SpineCarryCodegen.Source(), SpineCarryCodegen.Entry, -1),
            new(LayoutEntry, "compute", SpineRuntimeCodegen.LayoutProbe(slots), LayoutEntry, -1),
            new(PrepArgsEntry, "compute", SpineDrawStreamsCodegen.PrepArgs(prepArgs), PrepArgsEntry, -1),
            new(PrepEntry, "compute", prepSource, PrepEntry, -1),
            new(SortEntry, "compute", SpineDrawStreamsCodegen.Sort(backdropArgs), SortEntry, -1),
            new(SpineBackdropCodegen.FirstEntry, "compute", SpineBackdropCodegen.First(), SpineBackdropCodegen.FirstEntry, -1),
            new(SpineBackdropCodegen.DownEntry, "compute", SpineBackdropCodegen.Down(), SpineBackdropCodegen.DownEntry, -1),
            new(SpineUploadCodegen.Entry, "compute", SpineUploadCodegen.Source(), SpineUploadCodegen.Entry, -1),
            new(ArgsAllEntry, "compute", ArgsAll, ArgsAllEntry, -1),
            new(SpinePlaybackCodegen.Entry, "compute", SpinePlaybackCodegen.Source(slots), SpinePlaybackCodegen.Entry, -1),
        ];
        string plan = link.Declared(SpineLink.Plan) + tables.Reach + shared;

        var bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        var room = new SpineRoomAhead(ir);
        for (int i = 0; i < ir.Doll1Systems.Count; i++)
        {
            SpineDoll1System sys = ir.Doll1Systems[i];
            (string function, string entry) = EmitDoll1Entry(ir, sys, dispatches[i], slots, names, room.Of(sys));
            bodies[sys.Name] = function;
            compute.Add(new EmittedEntry(MainEntry(sys.Name), "compute", entry, sys.Name, i, Unit(sys.SourceLabel, function)));
            if (dispatches[i].ArgsSuffix is { } args)
                compute.Add(new EmittedEntry(ArgsEntry(sys.Name), "compute", args, sys.Name, i, Unit(sys.SourceLabel, function)));
        }

        // A mesh shader a mesh pair: its meshlet system, reading its records at the pair's place.
        List<EmittedEntry> mesh = [];
        IReadOnlyList<SpineMeshPair> meshPairs = SpinePairs.Mesh(ir);
        var meshConstants = new SpineConstants(ir.Helpers);
        for (int p = 0; p < meshPairs.Count; p++)
        {
            SpineGeometrySystem sys = ir.GeometrySystems[meshPairs[p].Geometry];
            string entry = $"_spine_d2_{sys.Name}_{p}";
            string source = SpineDrawCodegen.Doll2(sys, entry, p, slots, names, meshConstants);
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

        List<EmittedEntry> vertex = [new(QuadEntry, "vertex", SpineVertexSources.QuadVertex, QuadEntry, -1)];
        for (int i = 0; i < ir.CornerSystems.Count; i++)
        {
            SpineCornerSystem sys = ir.CornerSystems[i];
            string entry = CornerEntry(sys.Name);
            string source = SpineDrawCodegen.Corner(sys, entry, slots, names);
            vertex.Add(new EmittedEntry(entry, "vertex", source, sys.Name, i, Unit(sys.SourceLabel, source)));
        }
        return new EmittedModule(runtime, units, tools, plan, link, slots, compute, mesh, fragment, vertex, dispatches, layout,
            new SpineFusedCodegen.Sources(bodies, SpinePlaybackCodegen.Functions(slots)), tables.Words);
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
            poolBytes: Cap("pool") ?? defaults.PoolBytes, notes: SpineRowNotes.Of(slots.Components, slots.Tags, ir.SwitchesEntities));
    }

    /// <summary>An <c>each entity</c> system's query: its <c>in</c> and <c>inout</c> columns and <c>with</c> kinds required, <c>without</c> excluded.</summary>
    private static SpineQuery QueryOf(int index, EntityDomain domain, SpineSlots slots)
    {
        List<uint> Kinds(IEnumerable<string> names) => [.. names.Select(name => SpineKinds.Of(slots, name)).OfType<uint>().Distinct()];
        return new SpineQuery(index, Kinds([.. domain.Columns.Where(c => c.Access != Access.Out).Select(c => c.Type), .. domain.With]), Kinds(domain.Without.Where(name => !SpineWatchers.CanSwitch(slots, name))));
    }

    /// <summary>BDA slots, presence kinds and CPU-known capacities; strides stay 0 until reflection reads them.</summary>
    private static SpineSlots AssignSlots(SpineIr ir)
    {
        var constants = new SpineConstants(ir.Helpers);
        int next = SpinePlan.FirstUserSlot;

        List<SpineComponentSlot> components = [];
        for (int i = 0; i < ir.Components.Count; i++)
            components.Add(new SpineComponentSlot(ir.Components[i].Name, i, 0, new Dictionary<string, SpineFieldSlot>(), ir.Components[i].Module,
                ir.Components[i].Index, ir.Components[i].IndexField, ir.Components[i].IndexValueType, ir.Components[i].Uncompared) { Watched = ir.Components[i].Watched, CanSwitch = ir.Components[i].CanSwitch });

        List<SpineTagBit> tags = [];
        for (int i = 0; i < ir.Tags.Count; i++)
            tags.Add(new SpineTagBit(ir.Tags[i].Name, components.Count + i, ir.Tags[i].Module, ir.Tags[i].CanSwitch));

        if (ir.Prefabs.Count > SpineKinds.MostPrefabs)
            throw new XsError("spine", 0, $"a program has at most {SpineKinds.MostPrefabs} prefabs and singletons built as one; this one has {ir.Prefabs.Count}");
        List<SpinePrefabSlot> prefabs = [.. ir.Prefabs.Select(p => new SpinePrefabSlot(p.Name, p.Number, p.Span, p.Module))];

        List<SpineInboxSlot> inboxes = [];
        for (int i = 0; i < ir.Inboxes.Count; i++)
            inboxes.Add(new SpineInboxSlot(ir.Inboxes[i].Name, ir.Inboxes[i].Type, next++, 0));

        List<SpineOutboxSlot> outboxes = [];
        foreach (SpineOutbox ob in ir.Outboxes)
        {
            long rows = ob.HostSized || ob.CapacityExpr is null ? SpineOutbox.DefaultRows : constants.Evaluate(ob.CapacityExpr)
                ?? throw new XsError(ob.SourceLabel, ob.Line, $"outbox {ob.Name}: size '{ob.CapacityExpr}' isn't a whole-number constant");
            outboxes.Add(new SpineOutboxSlot(ob.Name, ob.Type, next++, 0, (int)Math.Clamp(rows, 1, int.MaxValue), ob.HostSized));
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
            string kind = pool.IsList ? "List" : "Buffer";
            long rows = constants.Evaluate(pool.Rows)
                ?? throw new XsError(pool.SourceLabel, pool.Line, $"pool {kind} {pool.Name}: rows '{pool.Rows}' isn't a whole-number constant");
            long count = pool.CountExpr is null ? pool.Count : constants.Evaluate(pool.CountExpr)
                ?? throw new XsError(pool.SourceLabel, pool.Line, $"pool {kind} {pool.Name}: count '{pool.CountExpr}' isn't a whole-number constant");
            if (count < 1)
                throw new XsError(pool.SourceLabel, pool.Line, $"pool {kind} {pool.Name}: count must be at least 1, not {count}");
            buffers.Add(new SpineBufferSlot(pool.Name, pool.ElementType, next++, 0, (int)Math.Clamp(count, 1, int.MaxValue), (int)Math.Clamp(rows, 1, int.MaxValue),
                pool.File, pool.Asset) { Scratch = pool.Scratch, Uncompared = pool.Uncompared, CountBuffer = pool.CountBuffer });
        }

        List<SpineEventSlot> events = [];
        foreach (SpineEvent evt in ir.Events)
        {
            long capacity = evt.CapacityExpr is null ? SpineEvents.DefaultCapacity : constants.Evaluate(evt.CapacityExpr)
                ?? throw new XsError(evt.SourceLabel, evt.Line, $"event {evt.Name}: capacity '{evt.CapacityExpr}' isn't a whole-number constant");
            if (capacity < 1 || capacity > SpineEvents.MaxCapacity)
                throw new XsError(evt.SourceLabel, evt.Line, capacity < 1
                    ? $"event {evt.Name}: capacity {capacity} must be at least 1"
                    : $"event {evt.Name}: capacity {capacity} is above {SpineEvents.MaxCapacity}, the most a stream holds");
            int cap = (int)capacity, sortSize = 1;
            while (sortSize < cap) sortSize <<= 1;
            bool consumed = ir.Doll1Systems.Any(s => s.Consumes(evt.Name));
            events.Add(new SpineEventSlot(evt.Name, next++, next++, next++, 0, cap, sortSize, consumed) { Module = evt.Module });
        }
        foreach (SpineChangeStream stream in SpineChangeEvents.Streams(ir))
        {
            int cap = SpineEvents.DefaultCapacity, sortSize = 1;
            while (sortSize < cap) sortSize <<= 1;
            uint? subjectKind = SpineChangeEvents.Subject(ir, stream, components, tags, prefabs);
            events.Add(new SpineEventSlot(stream.Display, next++, next++, next++, 0, cap, sortSize, true,
                stream.Code, stream.Kind, subjectKind, stream.Subject));
        }

        List<SpineRelationSlot> relations = SpineRelations.Slots(ir, constants, ref next);
        List<SpineIndexSlot> indexes = SpineIndex.Slots(ir, components, ref next);
        int scratch = SpineScene.Present(ir) ? next++ : -1;
        var slots = new SpineSlots(components, tags, inboxes, outboxes, lists, buffers, events, relations, indexes, Math.Max(next, SpinePlan.FirstUserSlot))
        {
            SceneScratchSlot = scratch,
            Prefabs = prefabs,
            BareNames = [.. tags.Select(t => t.Name), .. prefabs.Select(p => p.Name)],
        };
        slots = slots with { Scene = SpineSceneCode.Create(ir, slots) };
        return slots with { Edit = SpineEditCode.Create(ir, slots) };
    }

    private static (string Function, string Entry) EmitDoll1Entry(SpineIr ir, SpineDoll1System sys, SpineDispatch dispatch, SpineSlots slots, SpineNames names, SpineRoomAhead.Needs needs)
    {
        var sb = new StringBuilder();
        (string hoisted, string body) = SpineGroupShared.Hoist(sys);
        if (hoisted.Length > 0)
            sb.AppendLine(hoisted);

        // The body is a function of its thread, so a fused run (SpineFusedCodegen) calls it as the entry does.
        sb.AppendLine($"void {BodyOf(sys.Name)}(uint3 _tid, uint3 _gid, uint3 _wg)");
        sb.AppendLine("{");
        sb.AppendLine(SpineLaps.Begin(sys.Name));
        sb.AppendLine("    threadIndex = _tid.x;");
        sb.AppendLine("    _spineSeqStart(_tid.x + (_tid.y << 12u));");

        foreach (SpineLocalList list in sys.Lists)
            sb.AppendLine($"    {list.Type}* {list.Name} = _spineList_{list.Global}();");
        if (sys.EventsSent.Count > 0 || slots.Events.Any(evt => evt.Emitted && SpineEvents.Emits(body, evt.Name)))
            sb.AppendLine($"    _spineEmitStart({SpineLink.Args(sys.Name)}, _tid.x + (_tid.y << 20u));");

        switch (sys.Domain)
        {
            case OnceDomain:
                sb.AppendLine("    if (_tid.x != 0u) return;");
                break;
            case EntityDomain ed:
                if (ed.Where is null)
                {
                    sb.AppendLine(SpineQuery.Locate("_tid.x", ed.Entity, "_spineQueryAt"));
                    sb.Append(SpineWatchers.Enter(sys, ed, slots, ir));
                    sb.AppendLine(SpineAssertHits.Enter(body));
                    foreach (Column col in ed.Columns)
                    {
                        if (slots.Components.FirstOrDefault(c => c.Name == col.Type) is not { } slot)
                            continue;
                        sb.AppendLine(col.Access == Access.Out
                            ? $"    {col.Type} {col.Name} = ({col.Type})0;"
                            : $"    {col.Type} {col.Name} = *({col.Type}*)(_spineColumn(_arch, {SpineLink.Component(slot.Name)}) + uint64_t(_row) * _spineStride_{col.Type});");
                    }
                }
                else
                {
                    SpineIndexFilter.Enter(sb, ed, slots, names, body, SpineWatchers.Enter(sys, ed, slots, ir, "_at.arch", "_at.row"));
                }
                break;
            case IndexDomain idx:
                sb.AppendLine($"    uint {idx.Index} = _tid.x;");
                if (!idx.Groups)
                    sb.AppendLine($"    if ({idx.Index} >= uint({SpineBodyLowerer.LowerExpression(idx.Count, names, slots.Components, slots.BareNames, slots.Indexes)})) return;");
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

        sb.Append(SpineRoomAhead.Start(sys, needs, names, slots));
        string writeBack = SpineWriteBack.Of(sys, slots);
        string lowered = SpineBodyLowerer.Lower(body, slots.Components, slots.BareNames, isFragment: false, names: names,
            events: slots.Events, indexes: slots.Indexes, label: sys.SourceLabel, startLine: sys.BodyLine);
        lowered = SpineLookups.Share(lowered, sys.Domain is EntityDomain { Entity: { } entity } ? new HashSet<string> { entity } : [], names.Writers);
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
}
