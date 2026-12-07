using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xanadu.Core.Rendering;

namespace Xanadu.Slang;

/// <summary>Entry-point wrapper bodies for batched graph draws (vertex and fragment stages).</summary>
internal static class DrawWrap
{
    public const string DrawQuadStruct = "struct XanaduDrawQuad { float2 corner; float2 xAxis; float2 yAxis; float2 slice; uint firstCopy; uint copies; uint pad0; uint pad1; uint4 args[2]; };";
    public const string DrawBoxStruct = "struct XanaduDrawBox { float2 shift; float2 origin; float2 slice; float2 corner; float2 xAxis; float2 yAxis; float2 pad; float2 pad2; uint4 args[2]; };";

    public static string ScalarArgs(BuildParameter[] parameters, string block, bool leadingComma = true)
    {
        if (parameters.Length == 0)
            return "";
        string joined = string.Join(", ", parameters.Select((parameter, k) => parameter.Scalar switch
        {
            "float" => $"asfloat({block}.args[{k / 4}][{k % 4}])",
            "int" => $"int({block}.args[{k / 4}][{k % 4}])",
            _ => $"{block}.args[{k / 4}][{k % 4}]",
        }));
        return leadingComma ? ", " + joined : joined;
    }

    public static bool TakesArgs(string code, string fn) =>
        Regex.Match(code, $@"\b\w+\s+{Regex.Escape(fn)}\s*\(([^)]*)\)") is { Success: true } m && !string.IsNullOrWhiteSpace(m.Groups[1].Value);

    public static string ShadeArgs(string paramText, BuildParameter[] parameters, out string problem)
    {
        problem = "";
        string[] parts = string.IsNullOrWhiteSpace(paramText) ? [] : paramText.Split(',', System.StringSplitOptions.TrimEntries | System.StringSplitOptions.RemoveEmptyEntries);
        var baseParts = new List<string>();
        int scalarIndex = 0;
        var scalarArgs = new List<string>();
        foreach (string part in parts)
        {
            Match m = Regex.Match(part, @"^\s*(?:in\s+)?(\w+)\s+\w+\s*$");
            if (m.Success && m.Groups[1].Value is "ItemInput" or "Canvas")
                baseParts.Add(part);
            else if (m.Success && m.Groups[1].Value is "uint" or "int" or "float" && scalarIndex < parameters.Length)
            {
                string scalar = m.Groups[1].Value;
                scalarArgs.Add(scalar switch
                {
                    "float" => $"asfloat(xanaduDrawBox.args[{scalarIndex / 4}][{scalarIndex % 4}])",
                    "int" => $"int(xanaduDrawBox.args[{scalarIndex / 4}][{scalarIndex % 4}])",
                    _ => $"xanaduDrawBox.args[{scalarIndex / 4}][{scalarIndex % 4}]",
                });
                scalarIndex++;
            }
            else
            {
                problem = $"shade can take Canvas, ItemInput and the draw's scalar arguments, not \"{part}\".";
                return "";
            }
        }
        string? baseArgs = ShadeSignature.Arguments("float4 shade(" + string.Join(", ", baseParts) + ")", out problem);
        if (baseArgs is null)
            return "";
        return string.Join(", ", new[] { baseArgs }.Concat(scalarArgs).Where(s => s.Length > 0));
    }

    public static string VertexEntry(string entry, string placed, string deform, int across, int down, bool orderDepth, bool exits, string timeline, BuildParameter[]? parameters = null)
    {
        string z = orderDepth ? "d.depth" : "(0.5 + 0.5 * d.depth / (abs(d.depth) + 1024.0))";
        string drawArgs = ScalarArgs(parameters ?? [], "xanaduDrawQuad");
        return $$"""
            [shader("vertex")]
            XanaduDrawVaryings {{entry}}(uint index : SV_VertexID, uint instance : SV_InstanceID)
            {
                vertexClock();
                {{PreviewCamera.Set(placed, exits)}}
                copy = xanaduDrawQuad.firstCopy + instance + index / {{across * down * 6}};
                index %= {{across * down * 6}};
                {{timeline}}
                uint cell = index / 6, k = index % 6;
                float2 corner = float2((0x1A >> k) & 1, (0x34 >> k) & 1);
                float2 uv = (float2(cell % {{across}}, cell / {{across}}) + corner) / float2({{across}}, {{down}});
                XanaduDrawQuad q = xanaduDrawQuad;
                float2 position = q.corner + uv.x * q.xAxis + uv.y * q.yAxis;
                float2 size = float2(length(q.xAxis), length(q.yAxis));
                boxSize = size;
                ItemVertex v = { position, uv, float4(1.0), uv * size, canvasFrom(q.xAxis, q.yAxis, q.corner, uv), index, 0.0, float3(0.0), float3(0.0) };
                ItemVertex d = effect0::{{deform}}(v{{drawArgs}});
                ItemVaryings o = varyings(d);
                o.position.z = q.slice.x + q.slice.y * {{z}};
                o.rest = position;
                o.instance = copy;
                XanaduDrawVaryings drawn = { o, d.world, d.normal, index / 3 };
                return drawn;
            }
            """;
    }

    public static string FragmentEntry(string entry, string structName, string source, string shade, string arguments,
        DrawOutput[] outputs, string? depth, BlendMode? blend, bool opaque, bool orderDepth, bool mesh, bool exits, string timeline)
    {
        string unsquash = orderDepth ? "i.depth = r * 0.5 + 0.5;" : "i.depth = r * 1024.0 / max(1.0 - abs(r), 1e-6);";
        string empty = blend == BlendMode.Premultiplied ? "all(shown == 0.0)" : "shown.a <= 0.0";
        DrawLayout layout = DrawLayout.Of(outputs);
        bool voidReturn = outputs.Length == 0 && depth is null;
        string fields = string.Join(" ", layout.Targets.Select((type, t) => $"{type} o{t} : SV_Target{t};"))
                        + (depth is null ? "" : " float xanaduDepth : SV_Depth;");
        string written = voidReturn
            ? "effect0::SHADE(ARGUMENTS);"
            : layout.Packs
            ? "let made = effect0::SHADE(ARGUMENTS);\n"
              + string.Join("\n", layout.Targets.Select((type, t) => $"    o.o{t} = ({type})0;"))
              + "\n" + string.Join("\n", outputs.Select((output, k) =>
                  $"    o.o{layout.Slots[k].Target}{Channels(layout, k, output)} = made.{output.Field};"))
              + (depth is null ? "" : $"\n    o.xanaduDepth = xanaduDrawBox.slice.x + xanaduDrawBox.slice.y * (0.5 + 0.5 * made.{depth} / (abs(made.{depth}) + 1024.0));")
            : outputs[0] is { Field: null, Type: not "float4" }
            ? "o.o0 = effect0::SHADE(ARGUMENTS);"
            : outputs[0].Field is null && opaque
            ? "o.o0 = effect0::SHADE(ARGUMENTS);"
            : outputs[0].Field is null
            ? """
              float4 shown = effect0::SHADE(ARGUMENTS);
                  if (EMPTY)
                      discard;
                  o.o0 = shown;
              """
            : "let made = effect0::SHADE(ARGUMENTS);\n" + string.Join("\n", outputs.Select((output, k) => $"    o.o{k} = made.{output.Field};"))
              + (depth is null ? "" : $"\n    o.xanaduDepth = xanaduDrawBox.slice.x + xanaduDrawBox.slice.y * (0.5 + 0.5 * made.{depth} / (abs(made.{depth}) + 1024.0));");
        written = written.Replace("SHADE", shade).Replace("ARGUMENTS", arguments).Replace("EMPTY", empty);
        string returnStruct = voidReturn ? "" : $"struct {structName} {{ {fields} }};";
        string returnType = voidReturn ? "void" : structName;
        string bodyTail = voidReturn ? written : $"{structName} o;\n    {written}\n    return o;";
        return $$"""
            {{returnStruct}}
            [shader("fragment")]
            {{returnType}} {{entry}}(XanaduDrawVaryings drawn, bool front : SV_IsFrontFace{{(mesh ? ", uint primitive : SV_PrimitiveID" : "")}})
            {
                {{PreviewCamera.Set(source, exits)}}
                ItemVaryings v = drawn.item;
                copy = v.instance;
                drawnTriangle = {{(mesh ? "primitive" : "drawn.triangle")}};
                frontFacing = !front;
                v.position.xy += xanaduDrawBox.shift;
                group.pixel = uint2(max(unviewed(v.position.xy) - xanaduDrawBox.origin, 0.0));
                boxSize = float2(length(xanaduDrawBox.xAxis), length(xanaduDrawBox.yAxis));
                ItemInput i = input(v);
                float r = (v.position.z - xanaduDrawBox.slice.x) / max(xanaduDrawBox.slice.y, 1e-9) * 2.0 - 1.0;
                {{unsquash}}
                Canvas quad = canvasFrom(xanaduDrawBox.xAxis, xanaduDrawBox.yAxis, xanaduDrawBox.corner, float2(0.0));
                i.rest = canvasFrom(quad.xAxis, quad.yAxis, quad.corner, quad.uvAt(i.pixel));
                i.world = drawn.world;
                i.normal = drawn.normal;
                shading = i;
                {{timeline}}
                {{bodyTail}}
            }
            """;
    }

    public static string ShadeEntry(string name, string source, string timeline)
    {
        string shade = "effect0::shade(" + (ShadeSignature.Arguments(source, out string problem)
                                            ?? throw new InvalidOperationException($"{name}: {problem}")) + ")";
        string keepOut = SlangShaders.Deforms(source) ? "if (i.colour.a <= 0.0) discard;" : "";
        return $$"""
            [shader("fragment")]
            float4 xanaduFragment(ItemVaryings v, bool front : SV_IsFrontFace) : SV_Target
            {
                {{PreviewCamera.Set(source)}}
                copy = v.instance;
                frontFacing = !front;
                ItemInput i = input(v);
                {{timeline}}
                i.colour = {{shade}};
                {{keepOut}}
                return i.colour;
            }
            """;
    }

    public static string PassEntry(string entry, StackBuild build, BuildPass pass, string timeline, string lap = "")
    {
        string guard = pass.OverBuffer >= 0 ? $"if (id.x >= effect0::{build.Buffers[pass.OverBuffer].Name}[0]) return;"
            : pass.Over is null ? "" : "if (id.x >= xanaduPassFrame.over) return;";
        int number = 0, lent = 0, block = 0;
        string arguments = string.Concat(pass.Parameters.Select(parameter => parameter switch
        {
            { IsBuffer: true } => $", effect0::{build.Buffers[pass.Bound[lent++]].Name}",
            { Block: not null } => $", effect0::{pass.Blocks[block++].Name}",
            { Scalar: "float" } => $", asfloat(xanaduPassFrame.args[{number / 4}][{number++ % 4}])",
            { Scalar: "int" } => $", int(xanaduPassFrame.args[{number / 4}][{number++ % 4}])",
            _ => $", xanaduPassFrame.args[{number / 4}][{number++ % 4}]",
        }));
        string called = pass.Library is { } library ? $"{library.Name}.{pass.Name}" : $"effect0::{pass.Name}";
        return $$"""
            [shader("compute")]
            [numthreads({{pass.Threads}}, 1, 1)]
            void {{entry}}(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint3 local : SV_GroupThreadID)
            {
                time = xanaduPassFrame.time; beat = xanaduPassFrame.beat; dt = xanaduPassFrame.dt;
                {{timeline}}
                dispatch.thread = local.x;
                dispatch.group = group.x;
                {{guard}}
                {{lap}}
                {{called}}(id.x{{arguments}});
            }
            """;
    }

    private static string Channels(DrawLayout layout, int k, DrawOutput output) =>
        layout.In(layout.Slots[k].Target).Count() == 1 ? "" : "." + DrawLayout.Swizzle(layout.Slots[k].Channel, output.Texel.Channels);
}
