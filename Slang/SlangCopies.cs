using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Lowers a shade-only stack into a 1-draw graph stack that draws many copies of a mesh in one
/// <c>[Draw(..., copies: xanaduTotalCopies)]</c> exit (Docs/render-graph.md): each copy has its own
/// placement, tint, unit and shader values in <c>[Host]</c> lists (<c>xanaduCopies</c>, <c>xanaduCopyValues</c>,
/// <c>xanaduCorners</c>). A copy may take its corners instead from <c>xanaduPlacedCorners</c>, a shared list another
/// graph placed on the GPU this frame (<c>IRectCanvas.DrawPlaced</c>), and some of its values from words that graph
/// wrote to <c>xanaduPlacedWords</c> (<c>xanaduCopyPatches</c>: a value's word, then where it was written), clipped to
/// triangles it wrote to <c>xanaduPlacedMasks</c> in the item's space. Runs through <c>GraphRunner</c> and
/// <c>ImageDraws</c> with no dedicated pipeline.
/// </summary>
public static partial class SlangCopies
{
    /// <summary>Bytes in one <c>XanaduCopy</c>: origin, x and y axes, unit, uv shift, modulate, flash, values offset, placed corners, patches and mask.</summary>
    public const int CopyBytes = 96;

    /// <summary>Corners <c>xanaduPlacedCorners</c> holds: what all graphs may place for common shaders in one frame.</summary>
    public const int PlacedCorners = 98304;

    /// <summary>Words <c>xanaduPlacedWords</c> holds: the values all graphs may place for common shaders in one frame.</summary>
    public const int PlacedWords = 16384;

    /// <summary>Corners <c>xanaduPlacedMasks</c> holds: the triangles all graphs may clip placed draws to in one frame.</summary>
    public const int PlacedMaskCorners = 32768;

    /// <summary>Why a stack has no copied form; null when it has one.</summary>
    public static string? Refusal(CompiledShader effect) =>
        effect.CopiedSource is null ? "a graph draws its own copies"
        : effect.StackBuffers.Length > 0 || effect.Vertex?.StackBuffers.Length > 0 ? "it reads a stack's buffers"
        : effect.Vertex?.ReadsDepth == true ? "its deform reads depth"
        : effect.Vertex?.Grid is { } grid && grid.Columns * grid.Rows > 1 ? "its deform cuts a [Grid]"
        : null;

    /// <summary>Why a stack's source has no copied form, without invoking Slang; null when it needs compiling to tell.</summary>
    public static string? SourceRefusal(string name, string source)
    {
        string lowered = StackLowering.Lower(name, source, overlay: false, out _, out _, out StackBuild? planned);
        if (planned is not null)
            return "a graph draws its own copies";
        if (SlangShaders.Deforms(lowered) && DeformGrid.Of(lowered) is { } grid && grid.Columns * grid.Rows > 1)
            return "its deform cuts a [Grid]";
        return null;
    }

    /// <summary>
    /// Lowers <paramref name="effect"/> (compiled as <paramref name="name"/>) into a graph stack source that draws
    /// its mesh copies via a single <c>[Draw]</c> exit.
    /// </summary>
    public static string Lower(string name, CompiledShader effect)
    {
        if (Refusal(effect) is { } why)
            throw new InvalidOperationException($"{name}: has no copied form: {why}.");

        string source = effect.CopiedSource!;
        string shadeArgs = ShadeSignature.Arguments(source, out string problem)
                           ?? throw new InvalidOperationException($"{name}: {problem}");
        bool deforms = SlangShaders.Deforms(source);
        string code = Unshared(source, effect.Params);
        code = RenameFunction(code, "shade", "xanaduUserShade");
        if (deforms)
            code = RenameFunction(code, "deform", "xanaduUserDeform");

        string loads = Loads(effect.Params);
        string patches = Patches(effect.Params);
        string placed = deforms ? "xanaduUserDeform(v)" : "v";
        string drawAttrs = deforms ? "" : "[OrderDepth]";
        string keepOut = deforms ? "if (c.a <= 0.0) discard;" : "";

        return $$"""
            {{code}}

            // --- generated copy graph (SlangCopies) ---
            struct XanaduCopy
            {
                float2 origin;
                float2 xAxis;
                float2 yAxis;
                float unit;
                float uvShift;
                float4 modulate;
                float4 flash;
                uint valuesAt;
                uint placedAt;
                uint placed;
                uint patches;
                uint maskAt;
                uint masks;
                uint pad0, pad1;
            };

            /// A corner of a triangle a placed copy is clipped to, in the item's space; `curve` is its triangle's curve
            /// tag (CanvasCurves): 0 plain, 1 kept between chord and curve, 2 between curve and control.
            struct XanaduMaskCorner
            {
                float2 point;
                uint curve;
                uint pad;
            };

            struct XanaduCopyCorner
            {
                float2 position;
                float2 uv;
                float4 colour;
                float2 local;
                float2 restCorner;
                float2 restX;
                float2 restY;
                uint index;
                uint pad0, pad1, pad2;
            };

            uniform float xanaduTriCount;
            uniform float xanaduTotalCopies;

            void xanaduLoadCopy(uint at) { {{loads}} }

            void xanaduSetWord(uint word, uint bits) { switch (word) { {{patches}} default: break; } }

            /// A placed copy's values taken from the GPU, over the run's own.
            void xanaduPatchCopy(XanaduCopy inst)
            {
                for (uint p = 0; p < inst.patches; p++)
                {
                    uint2 patch = xanaduCopyPatches[p];
                    xanaduSetWord(patch.x, xanaduPlacedWords[patch.y]);
                }
            }

            float2 xanaduCopyPlace(XanaduCopy k, float2 p) { return k.origin + k.xAxis * p.x + k.yAxis * p.y; }
            float2 xanaduCopyTurn(XanaduCopy k, float2 d) { return k.xAxis * d.x + k.yAxis * d.y; }

            /// Whether `p`, in the item's space, is inside the triangles a placed copy is clipped to, trimmed to their curves.
            bool xanaduInsideMask(XanaduCopy inst, float2 p)
            {
                for (uint t = 0; t < inst.masks; t++)
                {
                    uint at = inst.maskAt + t * 3;
                    XanaduMaskCorner a = xanaduPlacedMasks[at], b = xanaduPlacedMasks[at + 1], c = xanaduPlacedMasks[at + 2];
                    float2 e1 = b.point - a.point, e2 = c.point - a.point, d = p - a.point;
                    float det = e1.x * e2.y - e1.y * e2.x;
                    if (abs(det) < 1e-12)
                        continue;
                    float wb = (d.x * e2.y - d.y * e2.x) / det, wc = (e1.x * d.y - e1.y * d.x) / det;
                    if (wb < 0.0 || wc < 0.0 || wb + wc > 1.0)
                        continue;
                    if (a.curve == 0)
                        return true;
                    float2 uv = float2(0.5 * wb + wc, wc);
                    float f = uv.x * uv.x - uv.y;
                    if (a.curve == 2 ? f >= 0.0 : f <= 0.0)
                        return true;
                }
                return false;
            }

            float4 shade(ItemInput i) { return float4(0.0); }

            #line 1 "copies (generated).xs"
            inbox XanaduCopy xanaduCopies;
            inbox uint xanaduCopyValues;
            inbox XanaduCopyCorner xanaduCorners;
            inbox uint2 xanaduCopyPatches;
            [Shared] list XanaduCopyCorner xanaduPlacedCorners[{{PlacedCorners}}];
            [Shared] list uint xanaduPlacedWords[{{PlacedWords}}];
            [Shared] list XanaduMaskCorner xanaduPlacedMasks[{{PlacedMaskCorners}}];

            {{drawAttrs}}
            system xanaduCopyDraw each xanaduAt < xanaduTotalCopies
            {
                // A copy is one triangle: the quad's fourth corner sits on its third, so the second triangle is empty.
                ItemVertex corner(uint n)
                {
                    ItemVertex v = item.corner(n);
                    uint tris = max(uint(xanaduTriCount), 1u);
                    uint copyIdx = xanaduAt / tris;
                    uint tri = xanaduAt % tris;
                    uint at = min(n, 2u);
                    XanaduCopy inst = xanaduCopies[copyIdx];
                    XanaduCopyCorner c = inst.placed != 0 ? xanaduPlacedCorners[inst.placedAt + tri * 3 + at] : xanaduCorners[tri * 3 + at];
                    xanaduLoadCopy(inst.valuesAt);
                    xanaduPatchCopy(inst);
                    unit = max(inst.unit, 1e-4);
                    float2 p = xanaduCopyPlace(inst, c.position);
                    float4 tinted = c.colour * inst.modulate;
                    tinted.rgb = lerp(tinted.rgb, inst.flash.rgb, saturate(inst.flash.a));
                    float2 uv = float2(c.uv.x + inst.uvShift, c.uv.y);
                    Canvas rest = canvasFrom(xanaduCopyTurn(inst, c.restX), xanaduCopyTurn(inst, c.restY), xanaduCopyPlace(inst, c.restCorner), c.uv);
                    v.position = p;
                    v.uv = uv;
                    v.colour = tinted;
                    v.local = c.local;
                    v.rest = rest;
                    v.index = c.index;
                    v.depth = 0.0;
                    return {{placed}};
                }
                raster 4 corners of corner as strip

                each fragment ItemInput i
                {
                    uint tris = max(uint(xanaduTriCount), 1u);
                    XanaduCopy inst = xanaduCopies[xanaduAt / tris];
                    xanaduLoadCopy(inst.valuesAt);
                    xanaduPatchCopy(inst);
                    unit = max(inst.unit, 1e-4);
                    i.unit = unit;
                    shading.unit = unit;
                    if (inst.masks > 0 && !xanaduInsideMask(inst, i.local))
                        discard;
                    float4 c = xanaduUserShade({{shadeArgs}});
                    {{keepOut}}
                    merge c into frame;
                }
            }
            """;
    }

    private static string RenameFunction(string code, string from, string to) =>
        Regex.Replace(code, $@"(?<=\b(?:float4|colour|ItemVertex)\s+){Regex.Escape(from)}(?=\s*\()", to);

    [GeneratedRegex(@"(?:\[[^\[\]]*\]\s*)*\buniform\s+([^;{}()]+?)\s+([A-Za-z_]\w*)\s*;")]
    private static partial Regex UniformDeclaration();

    /// <summary>The body with each value's <c>uniform</c> declaration made a plain variable the entries fill per copy.</summary>
    private static string Unshared(string code, ShaderParam[] values)
    {
        var names = new HashSet<string>();
        foreach (ShaderParam value in values)
            names.Add(value.Name);
        return UniformDeclaration().Replace(code, match => names.Contains(match.Groups[2].Value)
            ? new string('\n', match.Value.Split('\n').Length - 1) + $"static {match.Groups[1].Value} {match.Groups[2].Value};"
            : match.Value);
    }

    /// <summary>Each value read from a copy's uint words at its place in <c>xanaduCopyValues</c>.</summary>
    private static string Loads(ShaderParam[] values)
    {
        var loads = new StringBuilder();
        foreach (ShaderParam value in values)
            loads.Append($"{value.Name} = {Load(value)}; ");
        return loads.ToString();
    }

    /// <summary>
    /// Each scalar or vector value's words as cases of <c>xanaduSetWord</c>, which sets one word of a value from its
    /// bits; matrices and bools are left to the run.
    /// </summary>
    private static string Patches(ShaderParam[] values)
    {
        var cases = new StringBuilder();
        string[] lanes = ["x", "y", "z", "w"];
        foreach (ShaderParam value in values)
        {
            if (value.IsMatrix || value.IsBool)
                continue;
            int count = Math.Clamp(value.Size / 4, 1, 4);
            string cast = value.IsUnsigned ? "bits" : value.IsInt ? "asint(bits)" : "asfloat(bits)";
            for (int k = 0; k < count; k++)
            {
                string target = count == 1 ? value.Name : $"{value.Name}.{lanes[k]}";
                cases.Append($"case {value.Offset / 4 + k}: {target} = {cast}; break; ");
            }
        }
        return cases.ToString();
    }

    private static string Load(ShaderParam value)
    {
        int word = value.Offset / 4;
        if (value.IsMatrix)
        {
            var rows = new List<string>();
            for (int row = 0; row < value.Rows; row++)
                rows.Add(Words(value with { Rows = 1, Size = value.Columns * 4 }, $"at + {word + row * 4}"));
            return $"float{value.Rows}x{value.Columns}({string.Join(", ", rows)})";
        }

        return value.IsBool ? $"xanaduCopyValues[at + {word}] != 0" : Words(value, $"at + {word}");
    }

    /// <summary>A scalar or vector's uint words at <paramref name="at"/>, cast to its type.</summary>
    private static string Words(ShaderParam value, string at)
    {
        int count = Math.Clamp(value.Size / 4, 1, 4);
        string load = count switch
        {
            1 => $"xanaduCopyValues[{at}]",
            2 => $"uint2(xanaduCopyValues[{at}], xanaduCopyValues[{at} + 1])",
            3 => $"uint3(xanaduCopyValues[{at}], xanaduCopyValues[{at} + 1], xanaduCopyValues[{at} + 2])",
            _ => $"uint4(xanaduCopyValues[{at}], xanaduCopyValues[{at} + 1], xanaduCopyValues[{at} + 2], xanaduCopyValues[{at} + 3])",
        };
        return value.IsUnsigned ? load : value.IsInt ? $"asint({load})" : $"asfloat({load})";
    }
}
