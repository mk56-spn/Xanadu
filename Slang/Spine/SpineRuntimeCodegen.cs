using System;
using System.Collections.Generic;
using System.Text;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The Spine's own passes, generated against each plan's ABI so they see its world size, presence kinds and shaders:
/// world init, the layout probe, GPU draw prep, the ordered sort and the quad vertex stage.
/// </summary>
internal static class SpineRuntimeCodegen
{
    /// <summary>Clears every link and presence word, starts GPU spawns past the CPU's range and sets each scalar's default.</summary>
    public static string Init(SpineIr ir)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[shader(\"compute\")] [numthreads(64, 1, 1)]");
        sb.AppendLine($"void {SpineSlangCodegen.InitEntry}(uint3 _tid : SV_DispatchThreadID)");
        sb.AppendLine("{");
        sb.AppendLine("    uint i = _tid.x;");
        sb.AppendLine("    if (i < SPINE_ENTITIES) _spineResetLinks(i);");
        sb.AppendLine("    if (i < SPINE_KINDS * SPINE_WORDS) _spinePresence()[i] = 0u;");
        sb.AppendLine("    if (i != 0u) return;");
        sb.AppendLine("    _spineWorld()->gpuCursor = SPINE_CPU_ENTITIES;");
        foreach (SpineUniform u in ir.Uniforms)
            if (DefaultOf(u.Attributes) is { } value)
                sb.AppendLine($"    _spineScalars()->{u.Name} = ({u.Type})({value});");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>The draw streams' types and reach, in the shared header: prep and sort both use them.</summary>
    public static string Shared() => $$"""
        struct SpineDrawCmd { uint pipeline; uint vertexCount; uint instanceCount; uint firstVertex; uint firstInstance; uint order; uint pad1; uint pad2; };
        SpineDrawCmd* _spineCmds(uint slot) { uint2 _p = xanaduLists.at[slot / 2u].xy; if ((slot & 1u) == 1u) _p = xanaduLists.at[slot / 2u].zw; return (SpineDrawCmd*)(uint64_t(_p.x) | (uint64_t(_p.y) << 32)); }
        uint* _spineDrawCounts() { {{SpineAbi.SlotAddr(SpinePlan.DrawCountsSlot)}} return (uint*)_a; }
        bool _spineWears(uint id, uint kind)
        {
            Entity e = { id, 1u };
            if (_spineHasBit(e, kind)) return true;
            uint m = _spineWorld()->materials[id];
            if (m != 0xFFFFFFFFu) { Entity me = { m, 1u }; if (_spineHasBit(me, kind)) return true; }
            uint t = _spineWorld()->themes[id];
            if (t != 0xFFFFFFFFu) { Entity te = { t, 1u }; if (_spineHasBit(te, kind)) return true; }
            return false;
        }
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
    /// Walks live entities aiming at this pass's target and, for every fragment whose component the entity (or its
    /// material, or its theme) has, appends a DGC draw to the opaque or ordered stream (or counts it into a meshlet
    /// system's launch). Pass Epoch 0 skips backdrop readers; later epochs draw only them.
    /// </summary>
    public static string Prep(SpineIr ir, SpineSlots slots)
    {
        int count = Math.Min(ir.FragmentSystems.Count, SpinePlan.MaxShaders);
        var kinds = new List<string>();
        var flags = new List<string>();
        for (int i = 0; i < count; i++)
        {
            SpineFragmentSystem f = ir.FragmentSystems[i];
            string? component = f.Domain.Columns.Count > 0 ? f.Domain.Columns[0].Type : null;
            int kind = component is null ? -1 : IndexOf(slots, component);
            int meshIdx = -1;
            for (int g = 0; g < ir.GeometrySystems.Count && g < SpinePlan.MaxShaders; g++)
                if (ir.GeometrySystems[g].Meshlet.Columns is { Count: > 0 } cols && cols[0].Type == component)
                    meshIdx = g;
            uint flag = (f.Opaque ? 1u : 0u) | (f.ReadsBackdrop ? 2u : 0u) | (meshIdx >= 0 ? 4u | ((uint)meshIdx << 8) : 0u);
            kinds.Add(kind < 0 ? "0xFFFFFFFFu" : $"{kind}u");
            flags.Add($"{flag}u");
        }

        if (count == 0)
        {
            kinds.Add("0xFFFFFFFFu");
            flags.Add("0u");
        }

        return $$"""
            static const uint _spinePrepCount = {{count}}u;
            static const uint _spinePrepKinds[{{kinds.Count}}] = { {{string.Join(", ", kinds)}} };
            static const uint _spinePrepFlags[{{flags.Count}}] = { {{string.Join(", ", flags)}} };

            [shader("compute")] [numthreads(64, 1, 1)]
            void {{SpineSlangCodegen.PrepEntry}}(uint3 _tid : SV_DispatchThreadID)
            {
                uint e = _tid.x;
                if (e >= _spineLiveEnd()) return;
                SpineWorldMeta* world = _spineWorld();
                if (world->targets[e] != _spineFrame.target) return;
                uint* counts = _spineDrawCounts();
                for (uint s = 0u; s < _spinePrepCount; s++)
                {
                    uint kind = _spinePrepKinds[s];
                    if (kind == 0xFFFFFFFFu || !_spineWears(e, kind)) continue;
                    uint flags = _spinePrepFlags[s];
                    bool readsBackdrop = (flags & 2u) != 0u;
                    if ((_spineFrame.epoch == 0u) == readsBackdrop) continue;
                    bool opaque = (flags & 1u) != 0u;
                    if ((flags & 4u) != 0u)
                    {
                        uint mesh = (flags >> 8u) & 31u;
                        SpineDrawCmd* meshCmds = _spineCmds(opaque ? {{SpinePlan.OpaqueMeshCommandsSlot}}u : {{SpinePlan.OrderedMeshCommandsSlot}}u);
                        uint slot;
                        InterlockedAdd(meshCmds[mesh].vertexCount, 1u, slot);
                        if (slot < {{SpinePlan.MeshEntitiesPerShader}}u)
                            world->meshEntities[mesh * {{SpinePlan.MeshEntitiesPerShader}}u + slot] = e;
                        continue;
                    }

                    uint idx;
                    InterlockedAdd(counts[opaque ? 0u : 1u], 1u, idx);
                    if (idx >= {{SpinePlan.MaxDraws}}u) continue;
                    SpineDrawCmd cmd = { s, 6u, 1u, e * 6u, 0u, world->drawOrder[e], 0u, 0u };
                    _spineCmds(opaque ? {{SpinePlan.OpaqueCommandsSlot}}u : {{SpinePlan.OrderedCommandsSlot}}u)[idx] = cmd;
                }
            }
            """;
    }

    /// <summary>Puts the ordered stream in draw order. One thread: to be replaced by a GPU radix sort before the canvas lands on it.</summary>
    public static string Sort() => $$"""
        [shader("compute")] [numthreads(1, 1, 1)]
        void {{SpineSlangCodegen.SortEntry}}(uint3 _tid : SV_DispatchThreadID)
        {
            uint n = min(_spineDrawCounts()[1], {{SpinePlan.MaxDraws}}u);
            SpineDrawCmd* buf = _spineCmds({{SpinePlan.OrderedCommandsSlot}}u);
            for (uint i = 1u; i < n; i++)
            {
                SpineDrawCmd key = buf[i];
                uint j = i;
                while (j > 0u && buf[j - 1u].order > key.order) { buf[j] = buf[j - 1u]; j--; }
                buf[j] = key;
            }
        }
        """;

    /// <summary>Six corners an entity, a full-target quad: the vertex stage of fragment systems drawn without a Doll 2 system.</summary>
    public static string QuadVertex() => $$"""
        struct _SpineQuadOut {
            float4 pos : SV_Position;
            [[vk::location(0)]] nointerpolation uint entityId : ENTITY_ID;
            [[vk::location(1)]] nointerpolation uint primId : PRIM_ID;
            [[vk::location(2)]] float2 uv : TEXCOORD0;
            [[vk::location(3)]] float2 local : TEXCOORD1;
            [[vk::location(4)]] float2 rectSize : TEXCOORD2;
            [[vk::location(5)]] float3 worldPos : TEXCOORD3;
            [[vk::location(6)]] float3 normal : TEXCOORD4;
        };
        [shader("vertex")]
        _SpineQuadOut {{SpineSlangCodegen.QuadEntry}}(uint vid : SV_VertexID, uint baseVert : SV_StartVertexLocation)
        {
            static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
            float2 uv = corners[vid % 6u];
            float2 ndc = uv * 2.0 - 1.0;
            _SpineQuadOut o;
            o.pos = float4(ndc.x, -ndc.y, 0.0, 1.0);
            o.entityId = (baseVert + vid) / 6u;
            o.primId = 0u;
            o.uv = uv;
            o.local = uv * screenSize;
            o.rectSize = screenSize;
            o.worldPos = float3(o.local, 0.0);
            o.normal = float3(0.0, 0.0, 1.0);
            return o;
        }
        """;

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
