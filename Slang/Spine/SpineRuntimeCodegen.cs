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
            if (DefaultOf(u.Attributes) is { } value)
                sb.AppendLine($"    _spineScalars()->{u.Name} = {u.Type}({value});");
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

    /// <summary>Columns past the first, and tags past its key, a look's draw checks the entity wears.</summary>
    private const int PrepAlso = 4;
    /// <summary>Tags a look's draw checks the entity does not wear (<c>without</c>).</summary>
    private const int PrepNone = 2;

    /// <summary>
    /// Walks live entities aiming at this pass's target and, for every fragment whose component (or, reading none, whose
    /// tag) the entity (or its material, or its theme) has, appends a DGC draw to the opaque or ordered stream (or counts it into a meshlet
    /// system's launch). Epochs follow the paint order: epoch 0 draws what paints before the first backdrop reader (its
    /// prep finds that reader's DrawOrder, and the sort cuts the ordered stream there), epoch 1 the readers and every
    /// ordered draw from that order on. Opaque draws all go in epoch 0.
    /// </summary>
    public static string Prep(SpineIr ir, SpineSlots slots, SpineQuery query)
    {
        int count = ir.FragmentSystems.Count;
        var kinds = new List<string>();
        var also = new List<string>();
        var none = new List<string>();
        var flags = new List<string>();
        for (int i = 0; i < count; i++)
        {
            SpineFragmentSystem f = ir.FragmentSystems[i];
            string? component = f.Domain.Columns.Count > 0 ? f.Domain.Columns[0].Type : null;
            // Keyed by its first component, or by its first tag when it reads none (`each fragment px of entity e with T`).
            int kind = component is not null ? IndexOf(slots, component)
                : f.Domain.With.Count > 0 && slots.Tags.FirstOrDefault(t => t.Name == f.Domain.With[0]) is { } tag ? tag.Kind
                : -1;
            int meshIdx = -1;
            for (int g = 0; g < ir.GeometrySystems.Count; g++)
                if (ir.GeometrySystems[g].Meshlet.Columns is { Count: > 0 } cols && cols[0].Type == component)
                    meshIdx = g;
            uint flag = (f.Opaque ? 1u : 0u) | (f.ReadsBackdrop ? 2u : 0u) | (meshIdx >= 0 ? 4u | ((uint)meshIdx << 8) : 0u);
            kinds.Add(kind < 0 ? "0xFFFFFFFFu" : $"{kind}u");
            flags.Add($"{flag}u");
            // The rest of what it reads and the tags it asks for: an entity missing any of them (a DynamicMesh not made
            // yet) is not drawn by it; one wearing a tag it is `without` is not either.
            var more = new List<int>();
            for (int c = 1; c < f.Domain.Columns.Count; c++)
                if (IndexOf(slots, f.Domain.Columns[c].Type) is var k and >= 0)
                    more.Add(k);
            foreach (string with in f.Domain.With.Skip(component is null ? 1 : 0))
                more.Add(TagKind(slots, with, f.Name));
            List<int> without = [.. f.Domain.Without.Select(t => TagKind(slots, t, f.Name))];
            if (more.Count > PrepAlso || without.Count > PrepNone)
                throw new XsError("spine", 0, $"look {f.Name} asks for {more.Count} more columns and tags and {without.Count} absent tags; " +
                    $"draw prep checks {PrepAlso} and {PrepNone}");
            for (int c = 0; c < PrepAlso; c++)
                also.Add(c < more.Count ? $"{more[c]}u" : "0xFFFFFFFFu");
            for (int c = 0; c < PrepNone; c++)
                none.Add(c < without.Count ? $"{without[c]}u" : "0xFFFFFFFFu");
        }

        if (count == 0)
        {
            kinds.Add("0xFFFFFFFFu");
            flags.Add("0u");
            for (int c = 0; c < PrepAlso; c++)
                also.Add("0xFFFFFFFFu");
            for (int c = 0; c < PrepNone; c++)
                none.Add("0xFFFFFFFFu");
        }

        // Each source's pipeline with each look, or none where they make no pair.
        int sources = ir.CornerSystems.Count + 1;
        var pipes = Enumerable.Repeat("0xFFFFFFFFu", sources * Math.Max(1, count)).ToArray();
        IReadOnlyList<SpinePair> pairs = SpinePairs.Of(ir);
        for (int p = 0; p < pairs.Count; p++)
            pipes[pairs[p].Source * count + pairs[p].Fragment] = $"{p}u";

        return VertexSource(ir, slots) + $$"""
            static const uint _spinePrepCount = {{count}}u;
            static const uint _spinePrepKinds[{{kinds.Count}}] = { {{string.Join(", ", kinds)}} };
            static const uint _spinePrepFlags[{{flags.Count}}] = { {{string.Join(", ", flags)}} };
            static const uint _spinePrepAlso[{{also.Count}}] = { {{string.Join(", ", also)}} };
            static const uint _spinePrepNone[{{none.Count}}] = { {{string.Join(", ", none)}} };
            static const uint _spinePrepPipes[{{pipes.Length}}] = { {{string.Join(", ", pipes)}} };

            [shader("compute")] [numthreads(64, 1, 1)]
            void {{SpineSlangCodegen.PrepEntry}}(uint3 _tid : SV_DispatchThreadID)
            {
            {{SpineLaps.Begin("draw prep")}}
            {{query.Locate("_tid.x", "_pe")}}
                uint e = _eid;
                SpineWorldMeta* world = _spineWorld();
                uint target = _spineHas_{{SpineLinks.Target}}(e) ? _spineAt_{{SpineLinks.Target}}(e)->id : 0u;
                if (target != _spineFrame.target) return;
                uint order = _spineHas_{{SpineLinks.Order}}(e) ? _spineAt_{{SpineLinks.Order}}(e)->order : e;
                uint* counts = _spineDrawCounts();
                for (uint s = 0u; s < _spinePrepCount; s++)
                {
                    uint kind = _spinePrepKinds[s];
                    if (kind == 0xFFFFFFFFu || !_spineWears(e, kind)) continue;
                    bool wearsAll = true;
                    for (uint c = 0u; c < {{PrepAlso}}u; c++)
                    {
                        uint more = _spinePrepAlso[s * {{PrepAlso}}u + c];
                        if (more != 0xFFFFFFFFu && !_spineWears(e, more)) wearsAll = false;
                    }
                    for (uint c = 0u; c < {{PrepNone}}u; c++)
                    {
                        uint absent = _spinePrepNone[s * {{PrepNone}}u + c];
                        if (absent != 0xFFFFFFFFu && _spineWears(e, absent)) wearsAll = false;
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
                    if ((flags & 4u) != 0u)
                    {
                        uint mesh = (flags >> 8u) & 31u;
                        SpineDrawCmd* meshCmds = _spineCmds(opaque ? {{SpinePlan.OpaqueMeshCommandsSlot}}u : {{SpinePlan.OrderedMeshCommandsSlot}}u);
                        uint slot;
                        InterlockedAdd(meshCmds[mesh].vertexCount, 1u, slot);
                        if (slot < {{SpinePlan.MeshEntitiesPerShader}}u)
                            world->meshEntities[mesh * {{SpinePlan.MeshEntitiesPerShader}}u + slot] = e;
                        else
                            _spineFail(SPINE_ERR_MESHENTITIES, slot + 1u);
                        continue;
                    }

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

    /// <summary>Six corners over the entity's <c>DrawRect</c>: the vertex stage of fragments drawn without a corner system (first instance = the entity).</summary>
    public static string QuadVertex(bool boxed) => $$"""
        [shader("vertex")]
        SpineCornerOut {{SpineSlangCodegen.QuadEntry}}(uint vid : SV_VertexID, uint baseInstance : SV_StartInstanceLocation)
        {
            static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
            float2 uv = corners[vid % 6u];
            float4 box = {{(boxed ? $"_spineAt_{DrawBounds.Rect}(baseInstance)->rect" : "float4(0.0, 0.0, 0.0, 0.0)")}};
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
        int box = IndexOf(slots, DrawBounds.Rect);
        sb.AppendLine($"    corners = 6u; primitives = {(box >= 0 ? $"_spineHasKind(id, {box}u) ? 1u : 0u" : "0u")}; return 0u;");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static int TagKind(SpineSlots slots, string tag, string look) => slots.Tags.FirstOrDefault(t => t.Name == tag)?.Kind
        ?? throw new XsError("spine", 0, $"look {look} asks for tag {tag}, which the plan does not declare");

    private static int IndexOf(SpineSlots slots, string component)
    {
        foreach (SpineComponentSlot c in slots.Components)
            if (c.Name == component)
                return c.Kind;
        return -1;
    }

    /// <summary>What <c>[Default(v)]</c> in a uniform's attributes says; null without one.</summary>
    private static string? DefaultOf(string attributes)
    {
        int at = attributes.IndexOf("Default(", StringComparison.Ordinal);
        if (at < 0)
            return null;
        int start = at + 8, depth = 1;
        for (int i = start; i < attributes.Length; i++)
        {
            if (attributes[i] == '(') depth++;
            else if (attributes[i] == ')' && --depth == 0)
                return attributes[start..i];
        }

        return null;
    }
}
