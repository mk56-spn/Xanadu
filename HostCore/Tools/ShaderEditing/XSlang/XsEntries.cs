using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>One program for the GPU: its stage and its whole Slang source.</summary>
internal sealed record XsEntry(XsStage Stage, string Source);

/// <summary>
/// The XSlang prototype's entries: the world's clear and flush, and one compute entry a system, or for a draw a vertex
/// entry (the corner function, once per corner of every live entity) and a fragment entry (the fragment block, once a
/// fragment row). Each is a whole Slang file, compiled on its own.
/// </summary>
internal static class XsEntries
{
    /// <summary>Zeroes the world: run once, before the first frame.</summary>
    public static XsEntry Clear(XsProgram program) => new(XsStage.Compute, XsEmit.Common(program, XsStage.Compute).Append("""
        [numthreads(64, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID)
        {
            if (id.x < XS_WORDS)
                xsWorld.Store(id.x * 4u, 0u);
        }
        """).ToString());

    /// <summary>A group's end: what was queued becomes live, and the slots of the dead go on the free list.</summary>
    public static XsEntry Flush(XsProgram program) => new(XsStage.Compute, XsEmit.Common(program, XsStage.Compute).Append("""
        [numthreads(64, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID)
        {
            uint e = id.x;
            if (e >= xsCount())
                return;
            uint now = xsMask(e), next = xsWorld.Load(XS_NEXT + e * 4u);
            if ((now & 1u) != 0u && (next & 1u) == 0u)
            {
                uint slot; xsWorld.InterlockedAdd(4u, 1u, slot);
                xsWorld.Store(XS_FREE + slot * 4u, e);
            }
            xsWorld.Store(XS_MASK + e * 4u, next);
        }
        """).ToString());

    /// <summary>The system's entries: one for a compute system, the vertex then the fragment for a draw.</summary>
    public static XsEntry[] Of(XsProgram program, XsSystem system) => system.Domain switch
    {
        XsDomain.Draw => [Vertex(program, system), Fragment(program, system)],
        XsDomain.Pixel => [Pixel(program, system)],
        _ => [Compute(program, system)],
    };

    private static XsEntry Compute(XsProgram program, XsSystem system)
    {
        StringBuilder text = XsEmit.Common(program, XsStage.Compute);
        string parameters = system.Domain switch
        {
            XsDomain.Once => "",
            XsDomain.Index => $"uint {system.Var}",
            XsDomain.Inbox => $"{system.Channel} {system.Var}",
            _ => string.Join(", ", [$"Entity {system.Var}", .. system.Params.Select(Declared)]),
        };
        Body(text, program, $"void xsBody({parameters})", system.Body, fragment: false);
        text.Append("#line 1 \"xslang (generated)\"\n[numthreads(64, 1, 1)]\nvoid main(uint3 id : SV_DispatchThreadID)\n{\n");
        switch (system.Domain)
        {
            case XsDomain.Once:
                text.Append("    if (id.x == 0u)\n        xsBody();\n");
                break;
            case XsDomain.Index:
                text.Append($"    if (id.x >= {system.Threads}u)\n        return;\n");
                if (system.Bound is { } bound)
                    text.Append($"    if (id.x >= uint({bound}))\n        return;\n");
                text.Append("    xsBody(id.x);\n");
                break;
            case XsDomain.Inbox:
                text.Append($"    if (id.x < xsCount_{system.Channel}())\n        xsBody(xsRow_{system.Channel}(id.x));\n");
                break;
            default:
                text.Append("    uint xsE = id.x;\n");
                Live(text, program, system, "return;");
                Loads(text, system);
                text.Append($"    xsBody({string.Join(", ", ["xsE", .. system.Params.Select(param => param.Name)])});\n");
                foreach (XsParam param in system.Params.Where(param => param.Mode != "in"))
                    text.Append($"    xsStore_{param.Type}(xsE, {param.Name});\n");
                break;
        }

        return new XsEntry(XsStage.Compute, text.Append("}\n").ToString());
    }

    private static XsEntry Pixel(XsProgram program, XsSystem system)
    {
        StringBuilder text = XsEmit.Common(program, XsStage.Pixel);
        Body(text, program, $"void xsBody(inout XsPixel {system.Var})", system.Body, fragment: false);
        text.Append("""
            #line 1 "xslang (generated)"
            [numthreads(8, 8, 1)]
            void main(uint3 id : SV_DispatchThreadID)
            {
                uint2 size;
                xsScreen.GetDimensions(size.x, size.y);
                if (id.x >= size.x || id.y >= size.y)
                    return;
                XsPixel xsP;
                xsP.xy = id.xy;
                xsP.value = float4(0.0, 0.0, 0.0, 0.0);
                xsBody(xsP);
                xsScreen[id.xy] = xsP.value;
            }
            """);
        return new XsEntry(XsStage.Pixel, text.ToString());
    }

    /// <summary>What travels from corner to fragment: the corner struct's fields, blended (whole numbers flat), and the entity, flat.</summary>
    private static void Varyings(StringBuilder text, XsProgram program, XsSystem system)
    {
        text.Append("struct XsVaryings\n{\n    float4 position : SV_Position;\n");
        int slot = 0;
        foreach (XsField field in program.Structs[system.CornerType].Where(field => field.Name != "position"))
            text.Append($"    {(field.Type.StartsWith('f') ? "" : "nointerpolation ")}{field.Type} {field.Name} : TEXCOORD{slot++};\n");
        text.Append("    nointerpolation uint xsEntity : TEXCOORD15;\n};\n");
    }

    private static XsEntry Vertex(XsProgram program, XsSystem system)
    {
        StringBuilder text = XsEmit.Common(program, XsStage.Vertex);
        Varyings(text, program, system);
        string parameters = string.Join(", ", [$"Entity {system.Var}", .. system.Params.Select(Declared), $"uint {system.CornerVar}"]);
        Body(text, program, $"{system.CornerType} xsCorner({parameters})", system.Corner, fragment: false);
        text.Append("#line 1 \"xslang (generated)\"\nXsVaryings main(uint xsK : SV_VertexID, uint xsE : SV_InstanceID)\n{\n");
        Loads(text, system);
        text.Append($"    {system.CornerType} xsC = xsCorner({string.Join(", ", ["xsE", .. system.Params.Select(param => param.Name), "xsK"])});\n");
        text.Append("    XsVaryings xsO;\n    xsO.position = xsC.position;\n");
        foreach (XsField field in program.Structs[system.CornerType].Where(field => field.Name != "position"))
            text.Append($"    xsO.{field.Name} = xsC.{field.Name};\n");
        text.Append("    xsO.xsEntity = xsE;\n");
        // A slot that is dead, or not one this draw asks for, folds to a point off screen: the rasterizer makes no rows of it.
        Live(text, program, system, "xsO.position = float4(2.0, 2.0, 2.0, 1.0);");
        return new XsEntry(XsStage.Vertex, text.Append("    return xsO;\n}\n").ToString());
    }

    private static XsEntry Fragment(XsProgram program, XsSystem system)
    {
        StringBuilder text = XsEmit.Common(program, XsStage.Fragment);
        Varyings(text, program, system);
        string parameters = string.Join(", ", [$"Entity {system.Var}", .. system.Params.Select(Declared), $"{system.CornerType} {system.FragmentVar}"]);
        Body(text, program, $"float4 xsFragment({parameters})", system.Fragment, fragment: true, tail: "return float4(0.0, 0.0, 0.0, 0.0);");
        text.Append($"#line 1 \"xslang (generated)\"\nfloat4 main(XsVaryings xsI) : SV_Target\n{{\n    {system.CornerType} xsF;\n");
        foreach (XsField field in program.Structs[system.CornerType])
            text.Append($"    xsF.{field.Name} = xsI.{field.Name};\n");
        text.Append("    uint xsE = xsI.xsEntity;\n");
        Loads(text, system);
        text.Append($"    return xsFragment({string.Join(", ", ["xsE", .. system.Params.Select(param => param.Name), "xsF"])});\n}}\n");
        return new XsEntry(XsStage.Fragment, text.ToString());
    }

    /// <summary>The user's body as a function, its lines where they are in the file.</summary>
    private static void Body(StringBuilder text, XsProgram program, string signature, XsCode body, bool fragment, string tail = "")
    {
        text.Append(signature).Append("\n{\n");
        XsEmit.Code(text, program.Label, body with { Text = XsEmit.Body(program, body.Text, fragment) });
        text.Append("#line 1 \"xslang (generated)\"\n").Append(tail).Append("\n}\n");
    }

    private static string Declared(XsParam param) => $"{(param.Mode == "in" ? "" : "inout ")}{param.Type} {param.Name}";

    private static void Loads(StringBuilder text, XsSystem system)
    {
        foreach (XsParam param in system.Params)
            text.Append($"    {param.Type} {param.Name} = xsLoad_{param.Type}(xsE);\n");
    }

    /// <summary>Does <paramref name="otherwise"/> unless slot xsE is live and holds what the system asks for.</summary>
    private static void Live(StringBuilder text, XsProgram program, XsSystem system, string otherwise)
    {
        uint need = 1u, refuse = 0u;
        foreach (XsParam param in system.Params)
            need |= program.BitOf(param.Type);
        foreach (string tag in system.With)
            need |= program.BitOf(tag);
        foreach (string tag in system.Without)
            refuse |= program.BitOf(tag);
        text.Append($"    if (xsE >= xsCount() || (xsMask(xsE) & {need}u) != {need}u || (xsMask(xsE) & {refuse}u) != 0u)\n        {otherwise}\n");
    }
}
