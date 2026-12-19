using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The Spine's own passes, generated against each plan's ABI so they see its world size, presence kinds and shaders:
/// world init, the layout probe, GPU draw prep and the quad vertex stage (the streams' reset and sort: <see cref="SpineDrawStreamsCodegen"/>).
/// </summary>
internal static class SpineRuntimeCodegen
{
    /// <summary>
    /// An empty world: every id dead at revision 1, no archetypes, an empty hash, fold, free lists and queries, GPU
    /// spawns starting past the CPU's ids, the pool's cursor past its void; every list and the frame arena's data
    /// zeroed; then each scalar's default (zero without one). Threads cover <see cref="InitThreads"/>.
    /// </summary>
    public static string Init(SpineIr ir, SpineWorldLayout world, SpineSlots slots)
    {
        long threads = InitThreads(world, slots.Lists, ir.FrameArenaBytes);
        long stride = ((threads + 63) / 64) * 64;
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
                if (i < SPINE_META_HEADER_WORDS) ((uint*)_spineWorld())[i] = 0u;
            """);
        sb.AppendLine(SpineTree.Init);
        sb.AppendLine(ClearLists(slots.Lists, stride));
        sb.AppendLine(ClearFrameArena(ir.FrameArenaBytes, stride));
        sb.AppendLine("    DeviceMemoryBarrierWithGroupSync();");
        sb.AppendLine("""
                if (i != 0u) return;
                _spineWorld()->sequenceId = SPINE_CPU_ENTITIES;
                _spineWorld()->poolCursor = SPINE_VOID_BYTES;
                _spineWorld()->poolBytes = uint(SPINE_POOL_BYTES);
                _spineRelationsClear();
            """);
        if (slots.Indexes.Count > 0)
            sb.AppendLine("    _spineIndexMarkAll();");
        foreach (SpineUniform u in ir.Uniforms)
        {
            string value = SpineDefaults.Text(u.Attributes) is { } text ? $"{u.Type}({text})" : $"({u.Type})0";
            sb.AppendLine($"    if (_spineFrame.step != {SpineCarryCodegen.KeepScalars}u) *_spineScalarPtr_{u.Name}() = {value};");
        }
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>Most threads the init pass launches: past this, its loops stride over the lists.</summary>
    private const long MaxInitThreads = 1L << 20;

    /// <summary>Most init threads spent clearing the frame arena (its own strided loop, not its byte count, sizes the pass).</summary>
    private const long MaxArenaThreads = 1L << 14;

    /// <summary>Every system-local list starts zeroed (a reused device allocation holds the last world's rows).</summary>
    private static string ClearLists(IReadOnlyList<SpineListSlot> lists, long stride)
    {
        if (lists.Count == 0)
            return "";
        var sb = new StringBuilder();
        long start = 0, rows = 0;
        foreach (SpineListSlot list in lists)
            rows += Math.Max(1, list.Capacity);
        sb.AppendLine($"    for (uint li = i; li < {rows}u; li += {stride}u) {{");
        for (int k = 0; k < lists.Count; k++)
        {
            SpineListSlot list = lists[k];
            long end = start + Math.Max(1, list.Capacity);
            string index = start == 0 ? "li" : $"li - {start}u";
            sb.Append(k == 0 ? "        " : "        else ");
            sb.AppendLine($"if (li < {end}u) _spineList_{list.Name}()[{index}] = ({list.Type})0;");
            start = end;
        }
        sb.AppendLine("    }");
        return sb.ToString();
    }

    /// <summary>The frame arena's data starts zeroed at world creation (its header is restaged every frame).</summary>
    private static string ClearFrameArena(int frameArenaBytes, long stride)
    {
        long words = Math.Max(4096, frameArenaBytes) / 4L;
        return $"    if (_spineFrame.step != {SpineCarryCodegen.KeepScalars}u)\n"
            + $"        for (uint a = i; a < {words}u; a += {stride}u) ((uint*)_spineArena())[a + 4u] = 0u;";
    }

    /// <summary>Threads the init pass runs over: the tables it clears, the list rows, or the frame arena (strided past the caps).</summary>
    public static long InitThreads(SpineWorldLayout w, IReadOnlyList<SpineListSlot> lists, int frameArenaBytes)
    {
        long tables = Math.Max(Math.Max(w.Ids, 2L * w.Commands), Math.Max(2L * w.Archetypes, (long)w.QueryWords * w.Queries));
        long rows = 0;
        foreach (SpineListSlot list in lists)
            rows += Math.Max(1, list.Capacity);
        long arena = Math.Max(4096, frameArenaBytes) / 4L;
        long work = Math.Max(Math.Max(tables, Math.Min(rows, MaxInitThreads)), Math.Min(arena, MaxArenaThreads));
        return Math.Max(1, work);
    }

    /// <summary>Whether an entity wears a kind, or its material or theme does: in the base unit's module (it reads their links).</summary>
    public const string Wears = $$"""
        bool _spineWears(uint id, uint kind)
        {
            if (_spineHasKind(id, kind)) return true;
            if (_spineHas_{{SpineLinks.Material}}(id) && _spineHasKind(_spineAt_{{SpineLinks.Material}}(id)->target.id, kind)) return true;
            return _spineHas_{{SpineLinks.Theme}}(id) && _spineHasKind(_spineAt_{{SpineLinks.Theme}}(id)->target.id, kind);
        }
        """;

    /// <summary>The draw streams' types and reach, in the runtime module: prep and sort both use them.</summary>
    public static string Shared() => $$"""
        struct SpineDrawCmd { uint pipeline; uint vertexCount; uint instanceCount; uint firstVertex; uint firstInstance; uint order; uint pad1; uint pad2; };
        SpineDrawCmd* _spineCmds(uint slot) { uint2 _p = xanaduLists.at[slot / 2u].xy; if ((slot & 1u) == 1u) _p = xanaduLists.at[slot / 2u].zw; return (SpineDrawCmd*)(uint64_t(_p.x) | (uint64_t(_p.y) << 32)); }
        uint* _spineDrawCounts() { {{SpineAbi.SlotAddr(SpinePlan.DrawCountsSlot)}} return (uint*)_a; }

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
    /// An entry that is never run: it copies one row of each probed type through a device pointer, so its SPIR-V
    /// carries every stride the plan sizes buffers by.
    /// </summary>
    public static string LayoutProbe(SpineSlots slots)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[shader(\"compute\")] [numthreads(1, 1, 1)]");
        sb.AppendLine($"void {SpineSlangCodegen.LayoutEntry}(uint3 _tid : SV_DispatchThreadID)");
        sb.AppendLine("{");
        sb.AppendLine($"    {SpineAbi.SlotAddr(SpinePlan.ArgsSlot)}");
        foreach ((string probe, string _) in SpineAbi.ProbedTypes(slots))
            sb.AppendLine($"    (({probe}*)_a)[1] = (({probe}*)_a)[0];");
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
                uint target = _spineHas_{{SpineLinks.Target}}(e) ? _spineAt_{{SpineLinks.Target}}(e)->target.id : 0u;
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
    /// Six corners over the entity's <c>DrawRect</c> (its part inside <c>cut</c>), or over the whole target when it wears <c>FillsTarget</c>: the
    /// vertex stage of fragments drawn without a corner system (first instance = the entity).
    /// </summary>
    public static string QuadVertex(SpineSlots slots) => $$"""
        [shader("vertex")]
        SpineCornerOut {{SpineSlangCodegen.QuadEntry}}(uint vid : SV_VertexID, uint baseInstance : SV_StartInstanceLocation)
        {
            static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
            float2 uv = corners[vid % 6u];
            float4 box = {{QuadBox(slots)}};
            float4 cut = {{QuadCut(slots)}};
            float2 at = box.xy + uv * box.zw, kept = min(max(at, cut.xy), cut.zw);
            if (any(kept != at)) uv = (kept - box.xy) / max(box.zw, 1e-6);
            SpineCorner c = SpineCorner(vid, baseInstance, 0u);
            c.place(kept, uv, (uv - 0.5) * box.zw, box.zw);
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

    /// <summary>What the quad is cut to: the <c>DrawRect</c>'s <c>cut</c>; nothing cuts <c>FillsTarget</c>.</summary>
    private static string QuadCut(SpineSlots slots)
    {
        const string everything = "float4(-1e9, -1e9, 1e9, 1e9)";
        string cut = IndexOf(slots, DrawBounds.Rect) >= 0 ? $"_spineAt_{DrawBounds.Rect}(baseInstance)->cut" : everything;
        int fill = KindOf(slots, DrawBounds.Fill);
        return fill >= 0 ? $"_spineHasKind(baseInstance, {fill}u) ? {everything} : {cut}" : cut;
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
