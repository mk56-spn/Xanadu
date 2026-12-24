using System;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>Doll 2 (meshlet) and Doll 3 (fragment) entries over the plan's ABI.</summary>
internal static class SpineDrawCodegen
{
    /// <summary>The interface every Doll 2 stage hands the rasterizer and every Doll 3 stage reads (explicit locations).</summary>
    private const string Interface = """
            [[vk::location(0)]] nointerpolation uint entityId : ENTITY_ID;
            [[vk::location(1)]] nointerpolation uint primId : PRIM_ID;
            [[vk::location(2)]] float2 uv : TEXCOORD0;
            [[vk::location(3)]] float2 local : TEXCOORD1;
            [[vk::location(4)]] float2 rectSize : TEXCOORD2;
            [[vk::location(5)]] float3 worldPos : TEXCOORD3;
            [[vk::location(6)]] float3 normal : TEXCOORD4;
            [[vk::location(7)]] nointerpolation uint4 home : ENTITY_HOME;
        """;

    /// <summary>
    /// A mesh pair's meshlet entry: a workgroup a meshlet, its <c>(entity, part)</c> record the one draw prep wrote at the
    /// pair's place (<paramref name="pair"/>). The body reads which part it is (<c>m.part</c>, also each corner's
    /// <c>primId</c>) and its thread (<c>m.thread</c>).
    /// </summary>
    public static string Doll2(SpineGeometrySystem sys, string entry, int pair, SpineSlots slots, SpineNames names, SpineConstants constants)
    {
        int maxVerts = MeshletCap(sys, sys.Meshlet.Corners, "corners", 64, 3, 256, constants);
        int maxTris = MeshletCap(sys, sys.Meshlet.Triangles, "triangles", 96, 1, 256, constants);
        string vType = $"_Vert_{sys.Name}_{pair}";
        string part = sys.Meshlet.Part;
        var sb = new StringBuilder();

        sb.AppendLine($"struct {vType} {{");
        sb.AppendLine("    float4 pos : SV_Position;");
        sb.AppendLine(Interface);
        if (sys.Meshlet.Emits is { } varyingType)
            sb.AppendLine($"    {varyingType} custom;");
        sb.AppendLine("};");

        sb.AppendLine("[shader(\"mesh\")] [outputtopology(\"triangle\")] [numthreads(32, 1, 1)]");
        sb.AppendLine($"void {entry}(uint3 _tid : SV_GroupThreadID, uint3 _wg : SV_GroupID, OutputVertices<{vType}, {maxVerts}> _verts, OutputIndices<uint3, {maxTris}> _tris)");
        sb.AppendLine("{");
        sb.AppendLine(SpineAbi.Enter);
        sb.AppendLine($"    if (_wg.x >= _spineFrame.meshlets) {{ SetMeshOutputCounts(0, 0); return; }}");
        sb.AppendLine($"    uint2 _rec = _spineMeshlets()[{pair}u * _spineFrame.meshlets + _wg.x];");
        sb.AppendLine("    uint _eid = _rec.x;");
        if (!sys.BodyText.Contains("setCounts", StringComparison.Ordinal) &&
            !sys.BodyText.Contains("SetMeshOutputCounts", StringComparison.Ordinal))
            sb.AppendLine($"    SetMeshOutputCounts({Math.Min(maxVerts, 4)}, {Math.Min(maxTris, 2)});");

        if (sys.Meshlet.Entity is { } entName)
        {
            sb.AppendLine($"    Entity {entName} = {{ _eid, _spineNodes()[_eid].rev }};");
            foreach (Column col in sys.Meshlet.Columns ?? [])
                if (slots.Components.Any(c => c.Name == col.Type))
                    sb.AppendLine($"    {col.Type} {col.Name} = _spineRead_{col.Type}({entName});");
        }

        sb.AppendLine($"    struct _MeshHelper_{sys.Name} {{");
        sb.AppendLine("        uint entityId;");
        sb.AppendLine("        uint part;");
        sb.AppendLine("        uint thread;");
        sb.AppendLine($"        {vType} makeCorner(float4 clipPos, float2 uv) {{");
        sb.AppendLine($"            {vType} o = ({vType})0; o.pos = clipPos; o.entityId = entityId; o.home = _spineHomeOf(entityId); o.primId = part; o.uv = uv; o.local = uv * screenSize; o.rectSize = screenSize; o.worldPos = float3(o.local, 0.0); o.normal = float3(0.0, 0.0, 1.0); return o;");
        sb.AppendLine("        }");
        sb.AppendLine($"        {vType} makeCorner(float4 clipPos, float2 uv, float2 local, float2 rectSize, float3 worldPos, float3 normal) {{");
        sb.AppendLine($"            {vType} o = ({vType})0; o.pos = clipPos; o.entityId = entityId; o.home = _spineHomeOf(entityId); o.primId = part; o.uv = uv; o.local = local; o.rectSize = rectSize; o.worldPos = worldPos; o.normal = normal; return o;");
        sb.AppendLine("        }");
        sb.AppendLine("    };");
        sb.AppendLine($"    _MeshHelper_{sys.Name} {part} = {{ _eid, _rec.y, _tid.x }};");
        sb.AppendLine(SpineLines.Mark(sys.SourceLabel, sys.BodyLine, SpineBodyLowerer.Lower(sys.BodyText, slots.Components, slots.BareNames, isFragment: false, isMeshlet: true, meshPartName: part, names: names, indexes: slots.Indexes, label: sys.SourceLabel, startLine: sys.BodyLine)));
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>
    /// A corner system's vertex entry. The draw's first instance is the entity (DrawPrep sets it), each instance one
    /// of its <c>DynamicMesh</c> primitives and each vertex one corner, which the body places through <c>c.place(…)</c>.
    /// </summary>
    public static string Corner(SpineCornerSystem sys, string entry, SpineSlots slots, SpineNames names)
    {
        CornerDomain d = sys.Corner;
        var sb = new StringBuilder();
        sb.AppendLine("[shader(\"vertex\")]");
        sb.AppendLine($"SpineCornerOut {entry}(uint _vid : SV_VertexID, uint _iid : SV_InstanceID, uint _base : SV_StartInstanceLocation)");
        sb.AppendLine("{");
        sb.AppendLine(SpineAbi.Enter);
        sb.AppendLine(SpineLaps.Begin(sys.Name + " corners"));
        sb.AppendLine($"    Entity {d.Entity} = {{ _base, _spineNodes()[_base].rev }};");
        if (d.PrimitiveType is not null)
            sb.AppendLine($"    {d.PrimitiveType} {d.Primitive} = _spineAt_{DynamicMesh.Name}(_base)->at<{d.PrimitiveType}>(_iid);");
        sb.AppendLine($"    SpineCorner {d.Corner} = SpineCorner(_vid, _base, _iid);");
        foreach (Column col in d.Columns)
            if (slots.Components.Any(c => c.Name == col.Type))
                sb.AppendLine($"    {col.Type} {col.Name} = _spineRead_{col.Type}({d.Entity});");
        sb.AppendLine(SpineLines.Mark(sys.SourceLabel, sys.BodyLine, SpineBodyLowerer.Lower(sys.BodyText, slots.Components, slots.BareNames, isFragment: false, names: names, indexes: slots.Indexes, label: sys.SourceLabel, startLine: sys.BodyLine)));
        sb.AppendLine($"    return {d.Corner}.o;");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>A look's component where it is, beside the copy its column is named for (<c>XSlang.Frames.FrameLooks</c> hands big ones on so).</summary>
    private static string Seen(string column) => $"_spineSeen{column}";

    public static string Doll3(SpineFragmentSystem sys, string entry, SpineSlots slots, SpineNames names, SpineInstrumentation? inst = null)
    {
        int targetCount = Math.Max(1, sys.Merges.Count);
        string pixel = sys.Domain.Pixel;
        bool cost = inst is { Kind: SpineMapKind.Cost } && inst.AppliesTo(sys.Name);
        bool value = inst is { Kind: SpineMapKind.Value, ValueExpr: { Length: > 0 } } && inst.AppliesTo(sys.Name);
        var sb = new StringBuilder();
        sb.AppendLine($"struct _FragOut_{sys.Name} {{");
        for (int i = 0; i < targetCount; i++)
            sb.AppendLine($"    float4 target{i} : SV_Target{i};");
        sb.AppendLine("};");
        sb.AppendLine($"struct _FragIn_{sys.Name} {{");
        sb.AppendLine("    float4 svPos : SV_Position;");
        sb.AppendLine(Interface);
        sb.AppendLine("    bool frontFacing : SV_IsFrontFace;");
        sb.AppendLine("};");
        sb.AppendLine("[shader(\"fragment\")]");
        sb.AppendLine($"_FragOut_{sys.Name} {entry}(_FragIn_{sys.Name} _in)");
        sb.AppendLine("{");
        sb.AppendLine(SpineAbi.Enter);
        sb.AppendLine(SpineLaps.Begin(sys.Name));
        if (cost)
            sb.AppendLine("    uint _spineCostBegan = _spineCycleCount();");
        sb.AppendLine($"    _FragOut_{sys.Name} _out = (_FragOut_{sys.Name})0;");
        sb.AppendLine($"    Entity {sys.Domain.Entity} = {{ _in.entityId, _spineNodes()[_in.entityId].rev }};");
        sb.AppendLine(SpineVertexSources.PixelTurned);
        sb.AppendLine($"    SpineFragmentInput {pixel};");
        sb.AppendLine($"    {pixel}.screenUv = _in.svPos.xy / max(screenSize, float2(1.0, 1.0));");
        sb.AppendLine($"    {pixel}.uv = _in.uv; {pixel}.local = _in.local; {pixel}.rectSize = _in.rectSize;");
        sb.AppendLine($"    {pixel}.worldPos = _in.worldPos; {pixel}.normal = _in.normal;");
        sb.AppendLine($"    {pixel}.entityId = _in.entityId; {pixel}.primId = _in.primId; {pixel}.frontFacing = _in.frontFacing;");

        foreach (Column col in sys.Domain.Columns)
            if (slots.Components.Any(c => c.Name == col.Type))
                sb.AppendLine($"    {col.Type}* {Seen(col.Name)} = _spineSeen_{col.Type}({sys.Domain.Entity}, _in.home); {col.Type} {col.Name} = *{Seen(col.Name)};");

        sb.AppendLine(SpineLines.Mark(sys.SourceLabel, sys.BodyLine, SpineBodyLowerer.Lower(sys.BodyText, slots.Components, slots.BareNames, isFragment: true, names: names, indexes: slots.Indexes, label: sys.SourceLabel, startLine: sys.BodyLine)));
        if (cost)
            sb.AppendLine("    _out.target0 = _spineCostPaint(_spineCostBegan, _out.target0);");
        else if (value)
        {
            sb.AppendLine("    float4 _spineValHeld; uint _spineValWidth; bool _spineValHere;");
            sb.AppendLine($"    _spineValSet({inst!.ValueExpr}, _spineValHeld, _spineValWidth, _spineValHere);");
            sb.AppendLine("    _out.target0 = _spineValPaint(_spineValHeld, _spineValWidth, _spineValHere, _out.target0);");
        }
        sb.AppendLine(SpineBoundsHits.Paint(slots, targetCount));
        sb.AppendLine(SpinePick.Fragment(slots, sys.Opaque));
        sb.AppendLine("    return _out;");
        sb.AppendLine("}");
        return sb.ToString();
    }

    internal static int MeshletCap(SpineGeometrySystem sys, string? expr, string option, int fallback, int min, int max, SpineConstants constants)
    {
        if (string.IsNullOrWhiteSpace(expr))
            return fallback;
        long value = constants.Evaluate(expr)
            ?? throw new XsError(sys.SourceLabel, sys.Line, $"meshlet {sys.Name}: {option} '{expr}' isn't a whole-number constant");
        return (int)Math.Clamp(value, min, max);
    }
}
