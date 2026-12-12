using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The Spine's own passes, generated against each plan's ABI so they see its world size, presence kinds and shaders:
/// world init, the layout probe, GPU draw prep, the ordered sort and the quad vertex stage.
/// </summary>
internal static class SpineRuntimeCodegen
{
    /// <summary>
    /// An empty world: every id dead at revision 1, no archetypes, an empty hash, fold, free lists and queries, GPU
    /// spawns starting past the CPU's ids, the pool's cursor past its void; then each scalar's default. Threads cover
    /// <see cref="InitThreads"/>.
    /// </summary>
    public static string Init(SpineIr ir)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[shader(\"compute\")] [numthreads(64, 1, 1)]");
        sb.AppendLine($"void {SpineSlangCodegen.InitEntry}(uint3 _tid : SV_DispatchThreadID)");
        sb.AppendLine("{");
        sb.AppendLine("""
                uint i = _tid.x;
                if (i < SPINE_ENTITIES) { SpineNode n = { SPINE_NONE, 0u, 1u }; _spineNodes()[i] = n; _spineChangeOf()[i] = SPINE_NONE; }
                if (i < SPINE_HASH) _spineArchHash()[i] = 0u;
                if (i < SPINE_FOLD) _spineFold()[i] = (SpineFoldEntry)0;
                if (i < SPINE_QUERY_WORDS * SPINE_QUERIES) _spineQuery(0u)[i] = 0u;
                if (i < 32u) _spineFreeBlocks(i)[0] = 0u;
                if (i < SPINE_VOID_BYTES / 4u) ((uint*)_spinePoolAt())[i] = 0u;
                if (i < 32u) ((uint*)_spineWorld())[i] = 0u;
                if (i != 0u) return;
                _spineWorld()->sequenceId = SPINE_CPU_ENTITIES;
                _spineWorld()->poolCursor = SPINE_VOID_BYTES;
            """);
        foreach (SpineUniform u in ir.Uniforms)
            if (SpineDefaults.Text(u.Attributes) is { } value)
                sb.AppendLine($"    if (_spineFrame.step != {SpineCarryCodegen.KeepScalars}u) _spineScalars()->{u.Name} = {u.Type}({value});");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>Threads the init pass runs over: the largest table it clears.</summary>
    public static long InitThreads(SpineWorldLayout w) =>
        Math.Max(Math.Max(w.Ids, 2L * w.Commands), Math.Max(2L * w.Archetypes, (long)w.QueryWords * w.Queries));

    /// <summary>Draw prep's args: its query over every archetype brought up to date, a thread a row.</summary>
    public static string PrepArgs(SpineQuery prep, int argsIndex, int keyWords) => prep.Update(keyWords) + $$"""
        [shader("compute")] [numthreads(1, 1, 1)]
        void {{SpineSlangCodegen.PrepArgsEntry}}(uint3 _tid : SV_DispatchThreadID)
        {
            uint groups = (_spineQueryUpdate{{prep.Index}}() + 63u) / 64u;
            // A target's first epoch starts with no backdrop reader seen: its prep finds the lowest one's order.
            if (_spineFrame.epoch == 0u) _spineWorld()->backdropCut = 0xFFFFFFFFu;
            _spineArgs()[{{argsIndex}}u] = uint4(min(groups, 65535u), groups == 0u ? 0u : 1u, 1u, 0u);
        }
        """;

    /// <summary>The draw streams' types and reach, in the shared header: prep and sort both use them.</summary>
    public static string Shared() => $$"""
        struct SpineDrawCmd { uint pipeline; uint vertexCount; uint instanceCount; uint firstVertex; uint firstInstance; uint order; uint pad1; uint pad2; };
        SpineDrawCmd* _spineCmds(uint slot) { uint2 _p = xanaduLists.at[slot / 2u].xy; if ((slot & 1u) == 1u) _p = xanaduLists.at[slot / 2u].zw; return (SpineDrawCmd*)(uint64_t(_p.x) | (uint64_t(_p.y) << 32)); }
        uint* _spineDrawCounts() { {{SpineAbi.SlotAddr(SpinePlan.DrawCountsSlot)}} return (uint*)_a; }
        bool _spineWears(uint id, uint kind)
        {
            if (_spineHasKind(id, kind)) return true;
            if (_spineHas_{{SpineLinks.Material}}(id) && _spineHasKind(_spineAt_{{SpineLinks.Material}}(id)->id, kind)) return true;
            return _spineHas_{{SpineLinks.Theme}}(id) && _spineHasKind(_spineAt_{{SpineLinks.Theme}}(id)->id, kind);
        }

        struct SpineCornerOut {
            float4 pos : SV_Position;
            [[vk::location(0)]] nointerpolation uint entityId : ENTITY_ID;
            [[vk::location(1)]] nointerpolation uint primId : PRIM_ID;
            [[vk::location(2)]] float2 uv : TEXCOORD0;
            [[vk::location(3)]] float2 local : TEXCOORD1;
            [[vk::location(4)]] float2 rectSize : TEXCOORD2;
            [[vk::location(5)]] float3 worldPos : TEXCOORD3;
            [[vk::location(6)]] float3 normal : TEXCOORD4;
        };

        /// One corner a Doll 2 corner system places: its number in the primitive, and what it hands the rasterizer.
        struct SpineCorner
        {
            uint index;
            SpineCornerOut o;
            __init(uint corner, uint entity, uint primitive)
            {
                index = corner;
                o = (SpineCornerOut)0;
                o.entityId = entity;
                o.primId = primitive;
                o.normal = float3(0.0, 0.0, 1.0);
            }
            /// Places the corner at a pixel of the target; uv follows the primitive's own box, local measures from its centre.
            [mutating] void place(float2 pixel, float2 uv, float2 local, float2 size)
            {
                float2 ndc = pixel / max(screenSize, float2(1.0, 1.0)) * 2.0 - 1.0;
                o.pos = float4(ndc.x, -ndc.y, 0.0, 1.0);
                o.uv = uv; o.local = local; o.rectSize = size; o.worldPos = float3(pixel, 0.0);
            }
            /// Places the corner at a clip position, with every varying given.
            [mutating] void place(float4 clip, float2 uv, float2 local, float2 size, float3 worldPos, float3 normal)
            {
                o.pos = clip; o.uv = uv; o.local = local; o.rectSize = size; o.worldPos = worldPos; o.normal = normal;
            }
        };
        """;

    /// <summary>
    /// An entry that is never run: it copies one row of each probed type through a device pointer (and the scalar
    /// block, when there is one), so its SPIR-V carries every stride and offset the plan sizes buffers by.
    /// </summary>
    public static string LayoutProbe(SpineIr ir, SpineSlots slots)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[shader(\"compute\")] [numthreads(1, 1, 1)]");
        sb.AppendLine($"void {SpineSlangCodegen.LayoutEntry}(uint3 _tid : SV_DispatchThreadID)");
        sb.AppendLine("{");
        sb.AppendLine($"    {SpineAbi.SlotAddr(SpinePlan.ArgsSlot)}");
        foreach ((string probe, string _) in SpineAbi.ProbedTypes(slots))
            sb.AppendLine($"    (({probe}*)_a)[1] = (({probe}*)_a)[0];");
        if (ir.Uniforms.Count > 0)
            sb.AppendLine("    _spineScalars()[1] = _spineScalars()[0];");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>
    /// Walks live entities aiming at this pass's target and, for every fragment whose component (or, reading none, whose
    /// tag) the entity (or its material, or its theme) has, appends a DGC draw to the opaque or ordered stream (or counts it into a meshlet
    /// system's launch). Epochs follow the paint order: epoch 0 draws what paints before the first backdrop reader (its
    /// prep finds that reader's DrawOrder, and the sort cuts the ordered stream there), epoch 1 the readers and every
    /// ordered draw from that order on. Opaque draws all go in epoch 0.
    /// </summary>
    /// <summary>
    /// The kind a look is keyed by: its first component, or its first tag when it reads none (<c>each fragment px of
    /// entity e with T</c>); -1 for none. Draw prep walks only archetypes wearing one of these.
    /// </summary>
    internal static int LookKey(SpineFragmentSystem f, SpineSlots slots)
    {
        string? component = f.Domain.Columns.Count > 0 ? f.Domain.Columns[0].Type : null;
        return component is not null ? IndexOf(slots, component)
            : f.Domain.With.Count > 0 ? KindOf(slots, f.Domain.With[0])
            : -1;
    }

    public static string Prep(SpineIr ir, SpineSlots slots, SpineQuery query, SpineNames names)
    {
        int count = ir.FragmentSystems.Count;
        var kinds = new List<string>();
        var flags = new List<string>();
        // Beside the kind a look is keyed by, every other kind it reads or names `with` (the entity must wear them all)
        // and every kind it names `without` (the entity must wear none), as wide as the widest look asks.
        List<int>[] needs = new List<int>[count], bans = new List<int>[count];
        for (int i = 0; i < count; i++)
        {
            FragmentDomain d = ir.FragmentSystems[i].Domain;
            needs[i] = [.. d.Columns.Skip(1).Select(c => IndexOf(slots, c.Type)).Concat(d.With.Select(t => KindOf(slots, t))).Where(k => k >= 0)];
            bans[i] = [.. d.Without.Select(t => KindOf(slots, t)).Where(k => k >= 0)];
        }
        int needWidth = Math.Max(1, needs.Select(n => n.Count).DefaultIfEmpty(0).Max());
        int banWidth = Math.Max(1, bans.Select(n => n.Count).DefaultIfEmpty(0).Max());
        var also = new List<string>();
        var not = new List<string>();
        var into = new List<string>();
        for (int i = 0; i < count; i++)
        {
            SpineFragmentSystem f = ir.FragmentSystems[i];
            if (f.Domain.Into is { } pool)
            {
                (uint first, uint n) = SpineAbi.PoolRange(ir, pool)
                    ?? throw new XsError(f.SourceLabel, f.Line, $"{f.Name} draws into {pool}, which is no surface pool");
                into.Add($"{first}u, {first + n}u");
            }
            else
            {
                into.Add("0xFFFFFFFFu, 0u");
            }
            int kind = LookKey(f, slots);
            uint flag = (f.Opaque ? 1u : 0u) | (f.ReadsBackdrop ? 2u : 0u);
            kinds.Add(kind < 0 ? "0xFFFFFFFFu" : $"{kind}u");
            flags.Add($"{flag}u");
            // An entity missing any of the rest (a DynamicMesh not made yet, the kind's tag) is not drawn by it.
            for (int c = 0; c < needWidth; c++)
                also.Add(c < needs[i].Count && needs[i][c] != kind ? $"{needs[i][c]}u" : "0xFFFFFFFFu");
            for (int c = 0; c < banWidth; c++)
                not.Add(c < bans[i].Count ? $"{bans[i][c]}u" : "0xFFFFFFFFu");
        }

        if (count == 0)
        {
            kinds.Add("0xFFFFFFFFu");
            flags.Add("0u");
            also.Add("0xFFFFFFFFu");
            not.Add("0xFFFFFFFFu");
            into.Add("0xFFFFFFFFu, 0u");
        }

        // Each source's pipeline with each look, or none where they make no pair.
        int sources = ir.CornerSystems.Count + 1;
        var pipes = Enumerable.Repeat("0xFFFFFFFFu", sources * Math.Max(1, count)).ToArray();
        IReadOnlyList<SpinePair> pairs = SpinePairs.Of(ir);
        for (int p = 0; p < pairs.Count; p++)
            pipes[pairs[p].Source * count + pairs[p].Fragment] = $"{p}u";

        return VertexSource(ir, slots) + SpineMeshPrep.Tables(ir, slots, names) + $$"""
            static const uint _spinePrepCount = {{count}}u;
            static const uint _spinePrepKinds[{{kinds.Count}}] = { {{string.Join(", ", kinds)}} };
            static const uint _spinePrepFlags[{{flags.Count}}] = { {{string.Join(", ", flags)}} };
            static const uint _spinePrepAlso[{{also.Count}}] = { {{string.Join(", ", also)}} };
            static const uint _spinePrepNot[{{not.Count}}] = { {{string.Join(", ", not)}} };
            static const uint _spinePrepInto[{{into.Count * 2}}] = { {{string.Join(", ", into)}} };
            static const uint _spinePrepPipes[{{pipes.Length}}] = { {{string.Join(", ", pipes)}} };

            [shader("compute")] [numthreads(64, 1, 1)]
            void {{SpineSlangCodegen.PrepEntry}}(uint3 _tid : SV_DispatchThreadID)
            {
            {{SpineLaps.Begin("draw prep")}}
            {{query.Locate("_tid.x", "_pe")}}
                uint e = _eid;
                SpineWorldMeta* world = _spineWorld();
                uint target = _spineHas_{{SpineLinks.Target}}(e) ? _spineAt_{{SpineLinks.Target}}(e)->id : 0u;
                uint order = _spineHas_{{SpineLinks.Order}}(e) ? _spineAt_{{SpineLinks.Order}}(e)->order : e;
                uint* counts = _spineDrawCounts();
                for (uint s = 0u; s < _spinePrepCount; s++)
                {
                    uint kind = _spinePrepKinds[s];
                    if (kind == 0xFFFFFFFFu || !_spineWears(e, kind)) continue;
                    // A look drawn `into` a pool draws in that pool's passes; any other, into the entity's Target.
                    uint intoFirst = _spinePrepInto[s * 2u], intoEnd = _spinePrepInto[s * 2u + 1u];
                    bool here = intoFirst == 0xFFFFFFFFu ? target == _spineFrame.target
                        : _spineFrame.target >= intoFirst && _spineFrame.target < intoEnd;
                    if (!here) continue;
                    bool wearsAll = true;
                    for (uint c = 0u; c < {{needWidth}}u; c++)
                    {
                        uint more = _spinePrepAlso[s * {{needWidth}}u + c];
                        if (more != 0xFFFFFFFFu && !_spineWears(e, more)) wearsAll = false;
                    }
                    for (uint c = 0u; c < {{banWidth}}u; c++)
                    {
                        uint banned = _spinePrepNot[s * {{banWidth}}u + c];
                        if (banned != 0xFFFFFFFFu && _spineWears(e, banned)) wearsAll = false;
                    }
                    if (!wearsAll) continue;
                    uint flags = _spinePrepFlags[s];
                    bool readsBackdrop = (flags & 2u) != 0u;
                    bool opaque = (flags & 1u) != 0u;
                    if (_spineFrame.epoch == 0u && readsBackdrop)
                    {
                        uint was;
                        InterlockedMin(world->backdropCut, order, was);
                        continue;
                    }
                    if (_spineFrame.epoch != 0u && !readsBackdrop && (opaque || order < world->backdropCut)) continue;
                    if (_spineMeshDraw(s, e, opaque, world))
                        continue;

                    uint corners, primitives;
                    uint source = _spineVertexSource(e, corners, primitives);
                    uint pipeline = _spinePrepPipes[source * _spinePrepCount + s];
                    if (primitives == 0u || pipeline == 0xFFFFFFFFu) continue;
                    uint idx;
                    InterlockedAdd(counts[opaque ? 0u : 1u], 1u, idx);
                    if (idx >= {{SpinePlan.MaxDraws}}u) { _spineFail(SPINE_ERR_DRAWS, idx + 1u); continue; }
                    SpineDrawCmd cmd = { pipeline, corners, primitives, 0u, e, order, 0u, 0u };
                    _spineCmds(opaque ? {{SpinePlan.OpaqueCommandsSlot}}u : {{SpinePlan.OrderedCommandsSlot}}u)[idx] = cmd;
                }
            }
            """;
    }

    /// <summary>
    /// Sorts both streams on the GPU, a workgroup each: a bitonic sort in place over the stream padded to a power of
    /// two with sentinels (which sort last, past the count DGC runs). The ordered stream goes in draw order; the
    /// opaque one by pipeline, then front to back. Ties go by entity, then pipeline, so the order is the same every frame.
    /// </summary>
    public static string Sort() => $$"""
        bool _spineBefore(SpineDrawCmd a, SpineDrawCmd b, bool opaque)
        {
            if (opaque)
            {
                if (a.pipeline != b.pipeline) return a.pipeline < b.pipeline;
                if (a.order != b.order) return a.order > b.order;
            }
            else if (a.order != b.order) return a.order < b.order;
            if (a.firstInstance != b.firstInstance) return a.firstInstance < b.firstInstance;
            return a.pipeline < b.pipeline;
        }

        [shader("compute")] [numthreads({{SpinePlan.SortThreads}}, 1, 1)]
        void {{SpineSlangCodegen.SortEntry}}(uint3 _gid : SV_GroupThreadID, uint3 _wg : SV_GroupID)
        {
        {{SpineLaps.Begin("draw sort")}}
            bool opaque = _wg.x == 1u;
            uint n = min(_spineDrawCounts()[opaque ? 0u : 1u], {{SpinePlan.MaxDraws}}u);
            SpineDrawCmd* buf = _spineCmds(opaque ? {{SpinePlan.OpaqueCommandsSlot}}u : {{SpinePlan.OrderedCommandsSlot}}u);
            uint size = 1u;
            while (size < n) size <<= 1u;
            SpineDrawCmd sentinel = { 0xFFFFFFFFu, 0u, 0u, 0u, 0xFFFFFFFFu, opaque ? 0u : 0xFFFFFFFFu, 0u, 0u };
            for (uint i = n + _gid.x; i < size; i += {{SpinePlan.SortThreads}}u)
                buf[i] = sentinel;
            DeviceMemoryBarrierWithGroupSync();
            for (uint k = 2u; k <= size; k <<= 1u)
            {
                for (uint j = k >> 1u; j > 0u; j >>= 1u)
                {
                    for (uint i = _gid.x; i < size; i += {{SpinePlan.SortThreads}}u)
                    {
                        uint l = i ^ j;
                        if (l <= i) continue;
                        SpineDrawCmd x = buf[i], y = buf[l];
                        bool rising = (i & k) == 0u;
                        if (_spineBefore(y, x, opaque) == rising) { buf[i] = y; buf[l] = x; }
                    }
                    DeviceMemoryBarrierWithGroupSync();
                }
            }

            // Epoch 0 of a target with a backdrop reader draws only what paints before the first one.
            uint cut = _spineWorld()->backdropCut;
            if (opaque || _spineFrame.epoch != 0u || cut == 0xFFFFFFFFu)
                return;
            for (uint i = _gid.x; i < n; i += {{SpinePlan.SortThreads}}u)
                if (buf[i].order >= cut && (i == 0u || buf[i - 1u].order < cut))
                    _spineDrawCounts()[1] = i;
        }
        """;

    /// <summary>
    /// Six corners over the entity's <c>DrawRect</c>, or over the whole target when it wears <c>FillsTarget</c>: the
    /// vertex stage of fragments drawn without a corner system (first instance = the entity).
    /// </summary>
    public static string QuadVertex(SpineSlots slots) => $$"""
        [shader("vertex")]
        SpineCornerOut {{SpineSlangCodegen.QuadEntry}}(uint vid : SV_VertexID, uint baseInstance : SV_StartInstanceLocation)
        {
            static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
            float2 uv = corners[vid % 6u];
            float4 box = {{QuadBox(slots)}};
            SpineCorner c = SpineCorner(vid, baseInstance, 0u);
            c.place(box.xy + uv * box.zw, uv, (uv - 0.5) * box.zw, box.zw);
            return c.o;
        }
        """;

    /// <summary>
    /// Which vertex stage draws an entity: the first corner system whose columns it wears (with a <c>DynamicMesh</c>),
    /// an instance a primitive; else the full-target quad. Returns the source (0 = quad) and the draw's size.
    /// </summary>
    private static string VertexSource(SpineIr ir, SpineSlots slots)
    {
        var sb = new StringBuilder();
        sb.AppendLine("uint _spineVertexSource(uint id, out uint corners, out uint primitives)");
        sb.AppendLine("{");
        for (int c = 0; c < ir.CornerSystems.Count; c++)
        {
            CornerDomain d = ir.CornerSystems[c].Corner;
            var needs = new List<string> { $"_spineHasKind(id, {IndexOf(slots, DynamicMesh.Name)}u)" };
            foreach (Column col in d.Columns)
                if (IndexOf(slots, col.Type) is var kind and >= 0)
                    needs.Add($"_spineHasKind(id, {kind}u)");
            sb.AppendLine($"    if ({string.Join(" && ", needs)})");
            sb.AppendLine($"    {{ corners = uint({d.Count}); primitives = _spineAt_{DynamicMesh.Name}(id)->count; return {c + 1}u; }}");
        }

        // No geometry, nothing drawn: a DrawRect is the only way a fragment-only entity covers pixels.
        List<string> covers = [];
        if (IndexOf(slots, DrawBounds.Rect) is var box and >= 0)
            covers.Add($"_spineHasKind(id, {box}u)");
        if (KindOf(slots, DrawBounds.Fill) is var fill and >= 0)
            covers.Add($"_spineHasKind(id, {fill}u)");
        sb.AppendLine($"    corners = 6u; primitives = {(covers.Count > 0 ? $"({string.Join(" || ", covers)}) ? 1u : 0u" : "0u")}; return 0u;");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>The quad's rect: the whole target for <c>FillsTarget</c>, else the entity's <c>DrawRect</c>.</summary>
    private static string QuadBox(SpineSlots slots)
    {
        string rect = IndexOf(slots, DrawBounds.Rect) >= 0 ? $"_spineAt_{DrawBounds.Rect}(baseInstance)->rect" : "float4(0.0, 0.0, 0.0, 0.0)";
        int fill = KindOf(slots, DrawBounds.Fill);
        return fill >= 0 ? $"_spineHasKind(baseInstance, {fill}u) ? float4(0.0, 0.0, screenSize) : {rect}" : rect;
    }

    private static int IndexOf(SpineSlots slots, string component)
    {
        foreach (SpineComponentSlot c in slots.Components)
            if (c.Name == component)
                return c.Kind;
        return -1;
    }

    private static int KindOf(SpineSlots slots, string tag) => slots.Tags.FirstOrDefault(t => t.Name == tag) is { } found ? found.Kind : -1;
}
