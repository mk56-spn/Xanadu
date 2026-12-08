using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Emits unified Slang source modules directly from typed <see cref="SpineIr"/> using
/// <see cref="SpineAbi"/> and <see cref="SpineBodyLowerer"/> (zero regex passes).
/// </summary>
internal static class SpineSlangCodegen
{
    public sealed record EmittedEntry(string EntryPoint, string Stage, string Suffix, string Name, int Index);

    public sealed record EmittedModule(
        string SharedHeader,
        IReadOnlyList<EmittedEntry> ComputeEntries,
        IReadOnlyList<EmittedEntry> MeshEntries,
        IReadOnlyList<EmittedEntry> FragmentEntries,
        IReadOnlyList<SpineComponentSlot> Components,
        IReadOnlyList<SpineTagBit> Tags,
        IReadOnlyList<SpineInboxSlot> Inboxes,
        IReadOnlyList<SpineOutboxSlot> Outboxes,
        int BdaSlotCount);

    public static EmittedModule EmitAll(SpineIr ir)
    {
        int nextSlot = SpinePlan.FirstUserSlot;
        List<SpineComponentSlot> components = [];
        for (int i = 0; i < ir.Components.Count; i++)
            components.Add(new SpineComponentSlot(ir.Components[i].Name, i, nextSlot++));

        List<SpineTagBit> tags = [];
        for (int i = 0; i < ir.Tags.Count; i++)
            tags.Add(new SpineTagBit(ir.Tags[i].Name, i));

        List<SpineInboxSlot> inboxes = [];
        foreach (SpineInbox ib in ir.Inboxes)
        {
            int cap = int.TryParse(ib.CapacityExpr?.Trim(), out int c) ? Math.Max(1, c) : 1024;
            inboxes.Add(new SpineInboxSlot(ib.Name, ib.Type, nextSlot++, cap));
        }

        List<SpineOutboxSlot> outboxes = [];
        foreach (SpineOutbox ob in ir.Outboxes)
        {
            int cap = int.TryParse(ob.CapacityExpr?.Trim(), out int c) ? Math.Max(1, c) : 1024;
            outboxes.Add(new SpineOutboxSlot(ob.Name, ob.Type, nextSlot++, cap, ob.HostSized));
        }

        int bdaSlotCount = Math.Max(nextSlot, 2);
        string header = SpineAbi.BuildHeader(ir, components, tags, inboxes, outboxes, bdaSlotCount);

        List<EmittedEntry> compute = [];
        for (int i = 0; i < ir.Doll1Systems.Count; i++)
        {
            SpineDoll1System sys = ir.Doll1Systems[i];
            string entry = $"_spine_d1_{sys.Name}";
            compute.Add(new EmittedEntry(entry, "compute", EmitDoll1Entry(sys, entry, components, tags), sys.Name, i));
        }

        List<EmittedEntry> mesh = [];
        for (int i = 0; i < ir.GeometrySystems.Count; i++)
        {
            SpineGeometrySystem sys = ir.GeometrySystems[i];
            string entry = $"_spine_d2_{sys.Name}";
            mesh.Add(new EmittedEntry(entry, "mesh", EmitDoll2Entry(sys, entry, i, components, tags), sys.Name, i));
        }

        List<EmittedEntry> fragment = [];
        for (int i = 0; i < ir.FragmentSystems.Count; i++)
        {
            SpineFragmentSystem sys = ir.FragmentSystems[i];
            string entry = $"_spine_d3_{sys.Name}";
            fragment.Add(new EmittedEntry(entry, "fragment", EmitDoll3Entry(sys, entry, components, tags), sys.Name, i));
        }

        return new EmittedModule(header, compute, mesh, fragment, components, tags, inboxes, outboxes, bdaSlotCount);
    }

    private static string EmitDoll1Entry(
        SpineDoll1System sys,
        string entry,
        List<SpineComponentSlot> components,
        List<SpineTagBit> tags)
    {
        var sb = new StringBuilder();
        (string hoisted, string body) = HoistGroupShared(sys.BodyText);
        if (hoisted.Length > 0)
            sb.AppendLine(hoisted);

        (int gx, int gy) = GroupSizeOf(sys.Domain);
        sb.AppendLine($"[shader(\"compute\")] [numthreads({gx}, {gy}, 1)]");
        sb.AppendLine($"void {entry}(uint3 _tid : SV_DispatchThreadID, uint3 _gid : SV_GroupThreadID, uint3 _wg : SV_GroupID)");
        sb.AppendLine("{");

        if (sys.Repeat is { } rep)
            sb.AppendLine($"    uint {rep.Round} = _spineFrame.round;");

        switch (sys.Domain)
        {
            case OnceDomain:
                sb.AppendLine("    if (_tid.x != 0u) return;");
                break;
            case EntityDomain ed:
                sb.AppendLine("    if (_tid.x >= entityCount) return;");
                sb.AppendLine($"    Entity {ed.Entity} = {{ _tid.x, 1u }};");
                foreach (Column col in ed.Columns)
                {
                    if (components.FirstOrDefault(c => c.Name == col.Type) is { } slot)
                    {
                        sb.AppendLine($"    if (!_spineHasBit({ed.Entity}, {slot.ComponentId}u)) return;");
                        sb.AppendLine(col.Access == Access.In
                            ? $"    {col.Type} {col.Name} = _spineRead_{col.Type}({ed.Entity});"
                            : $"    {col.Type} {col.Name} = _spineComp_{col.Type}()[{ed.Entity}.id];");
                    }
                }
                foreach (string w in ed.With)
                {
                    if (tags.FirstOrDefault(t => t.Name == w) is { } tag)
                        sb.AppendLine($"    if (!_spineHasBit({ed.Entity}, _spineTagBit_{tag.Name})) return;");
                }
                foreach (string wo in ed.Without)
                {
                    if (tags.FirstOrDefault(t => t.Name == wo) is { } tag)
                        sb.AppendLine($"    if (_spineHasBit({ed.Entity}, _spineTagBit_{tag.Name})) return;");
                }
                break;
            case IndexDomain idx:
                sb.AppendLine($"    uint {idx.Index} = _tid.x;");
                break;
            case PixelDomain px:
                sb.AppendLine($"    uint2 {px.Pixel}_at = _tid.xy;");
                sb.AppendLine($"    SpinePixelInput {px.Pixel}; {px.Pixel}.at = _tid.xy; {px.Pixel}.value = float4(0.0, 0.0, 0.0, 1.0);");
                break;
        }

        sb.AppendLine(SpineBodyLowerer.Lower(body, components, tags, isFragment: false));

        if (sys.Domain is EntityDomain edOut)
        {
            foreach (Column col in edOut.Columns)
            {
                if (col.Access is Access.Out or Access.InOut && components.Any(c => c.Name == col.Type))
                    sb.AppendLine($"    _spineComp_{col.Type}()[{edOut.Entity}.id] = {col.Name};");
            }
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string EmitDoll2Entry(
        SpineGeometrySystem sys,
        string entry,
        int meshIndex,
        List<SpineComponentSlot> components,
        List<SpineTagBit> tags)
    {
        int maxVerts = int.TryParse(sys.Meshlet.Corners?.Trim(), out int v) ? Math.Clamp(v, 3, 256) : 64;
        int maxTris = int.TryParse(sys.Meshlet.Triangles?.Trim(), out int t) ? Math.Clamp(t, 1, 256) : 96;
        string vType = $"_Vert_{sys.Name}";
        string part = sys.Meshlet.Part;
        var sb = new StringBuilder();

        sb.AppendLine($"struct {vType} {{");
        sb.AppendLine("    float4 pos : SV_Position;");
        sb.AppendLine("    [[vk::location(0)]] nointerpolation uint entityId : ENTITY_ID;");
        sb.AppendLine("    [[vk::location(1)]] nointerpolation uint primId : PRIM_ID;");
        sb.AppendLine("    [[vk::location(2)]] float2 uv : TEXCOORD0;");
        sb.AppendLine("    [[vk::location(3)]] float2 local : TEXCOORD1;");
        sb.AppendLine("    [[vk::location(4)]] float2 rectSize : TEXCOORD2;");
        sb.AppendLine("    [[vk::location(5)]] float3 worldPos : TEXCOORD3;");
        sb.AppendLine("    [[vk::location(6)]] float3 normal : TEXCOORD4;");
        if (sys.Meshlet.Emits is { } varyingType)
            sb.AppendLine($"    {varyingType} custom;");
        sb.AppendLine("};");

        sb.AppendLine($"[shader(\"mesh\")] [outputtopology(\"triangle\")] [numthreads(32, 1, 1)]");
        sb.AppendLine($"void {entry}(uint3 _tid : SV_GroupThreadID, uint3 _wg : SV_GroupID, OutputVertices<{vType}, {maxVerts}> _verts, OutputIndices<uint3, {maxTris}> _tris)");
        sb.AppendLine("{");
        sb.AppendLine($"    uint _eid = _spineWorld()->meshEntities[{meshIndex}u * 512u + _wg.x];");
        if (!sys.BodyText.Contains("setCounts", StringComparison.Ordinal) &&
            !sys.BodyText.Contains("SetMeshOutputCounts", StringComparison.Ordinal))
            sb.AppendLine($"    SetMeshOutputCounts({Math.Min(maxVerts, 4)}, {Math.Min(maxTris, 2)});");

        if (sys.Meshlet.Entity is { } entName)
        {
            sb.AppendLine($"    Entity {entName} = {{ _eid, 1u }};");
            if (sys.Meshlet.Columns is { } cols)
            {
                foreach (Column col in cols)
                {
                    if (components.Any(c => c.Name == col.Type))
                        sb.AppendLine($"    {col.Type} {col.Name} = _spineRead_{col.Type}({entName});");
                }
            }
        }

        // Provide meshlet helper object `m` for user body
        sb.AppendLine($"    struct _MeshHelper_{sys.Name} {{");
        sb.AppendLine($"        uint entityId;");
        sb.AppendLine($"        {vType} makeCorner(float4 clipPos, float2 uv) {{");
        sb.AppendLine($"            {vType} o = ({vType})0; o.pos = clipPos; o.entityId = entityId; o.primId = 0u; o.uv = uv; o.local = uv * screenSize; o.rectSize = screenSize; o.worldPos = float3(o.local, 0.0); o.normal = float3(0.0, 0.0, 1.0); return o;");
        sb.AppendLine("        }");
        sb.AppendLine($"        {vType} makeCorner(float4 clipPos, float2 uv, float2 local, float2 rectSize, float3 worldPos, float3 normal) {{");
        sb.AppendLine($"            {vType} o = ({vType})0; o.pos = clipPos; o.entityId = entityId; o.primId = 0u; o.uv = uv; o.local = local; o.rectSize = rectSize; o.worldPos = worldPos; o.normal = normal; return o;");
        sb.AppendLine("        }");
        sb.AppendLine("    };");
        sb.AppendLine($"    _MeshHelper_{sys.Name} {part} = {{ _eid }};");
        sb.AppendLine(SpineBodyLowerer.Lower(sys.BodyText, components, tags, isFragment: false, isMeshlet: true, meshPartName: part));
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string EmitDoll3Entry(
        SpineFragmentSystem sys,
        string entry,
        List<SpineComponentSlot> components,
        List<SpineTagBit> tags)
    {
        int targetCount = Math.Max(1, sys.Merges.Count);
        var sb = new StringBuilder();
        sb.AppendLine($"struct _FragOut_{sys.Name} {{");
        for (int i = 0; i < targetCount; i++)
            sb.AppendLine($"    float4 target{i} : SV_Target{i};");
        sb.AppendLine("};");
        sb.AppendLine($"struct _FragIn_{sys.Name} {{");
        sb.AppendLine("    float4 svPos : SV_Position;");
        sb.AppendLine("    [[vk::location(0)]] nointerpolation uint entityId : ENTITY_ID;");
        sb.AppendLine("    [[vk::location(1)]] nointerpolation uint primId : PRIM_ID;");
        sb.AppendLine("    [[vk::location(2)]] float2 uv : TEXCOORD0;");
        sb.AppendLine("    [[vk::location(3)]] float2 local : TEXCOORD1;");
        sb.AppendLine("    [[vk::location(4)]] float2 rectSize : TEXCOORD2;");
        sb.AppendLine("    [[vk::location(5)]] float3 worldPos : TEXCOORD3;");
        sb.AppendLine("    [[vk::location(6)]] float3 normal : TEXCOORD4;");
        sb.AppendLine("    bool frontFacing : SV_IsFrontFace;");
        sb.AppendLine("};");
        sb.AppendLine("[shader(\"fragment\")]");
        sb.AppendLine($"_FragOut_{sys.Name} {entry}(_FragIn_{sys.Name} _in)");
        sb.AppendLine("{");
        sb.AppendLine($"    _FragOut_{sys.Name} _out = (_FragOut_{sys.Name})0;");
        sb.AppendLine($"    Entity {sys.Domain.Entity} = {{ _in.entityId, 1u }};");
        sb.AppendLine($"    SpineFragmentInput {sys.Domain.Pixel};");
        sb.AppendLine($"    {sys.Domain.Pixel}.screenUv = _in.svPos.xy / max(screenSize, float2(1.0, 1.0));");
        sb.AppendLine($"    {sys.Domain.Pixel}.uv = _in.uv;");
        sb.AppendLine($"    {sys.Domain.Pixel}.local = _in.local;");
        sb.AppendLine($"    {sys.Domain.Pixel}.rectSize = _in.rectSize;");
        sb.AppendLine($"    {sys.Domain.Pixel}.worldPos = _in.worldPos;");
        sb.AppendLine($"    {sys.Domain.Pixel}.normal = _in.normal;");
        sb.AppendLine($"    {sys.Domain.Pixel}.entityId = _in.entityId;");
        sb.AppendLine($"    {sys.Domain.Pixel}.primId = _in.primId;");
        sb.AppendLine($"    {sys.Domain.Pixel}.frontFacing = _in.frontFacing;");

        foreach (Column col in sys.Domain.Columns)
        {
            if (components.Any(c => c.Name == col.Type))
                sb.AppendLine($"    {col.Type} {col.Name} = _spineRead_{col.Type}({sys.Domain.Entity});");
        }

        sb.AppendLine(SpineBodyLowerer.Lower(sys.BodyText, components, tags, isFragment: true));
        sb.AppendLine("    return _out;");
        sb.AppendLine("}");
        return sb.ToString();
    }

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

    private static (int X, int Y) GroupSizeOf(Domain domain) => domain switch
    {
        OnceDomain => (1, 1),
        PixelDomain => (8, 8),
        GroupsDomain g when int.TryParse(g.GroupSize.Trim(), out int s) => (Math.Clamp(s, 1, 1024), 1),
        _ => (64, 1),
    };
}
