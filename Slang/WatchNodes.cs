using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Watch lowering for the shader IDE: watching a resource adds a generated copy
/// pass at the end of <c>graph()</c>, leaving the stack's own code untouched and showing the copy on the GRAPH board.
/// <list type="bullet">
/// <item>A <c>uniform float4 xanaduWatchBuf_&lt;name&gt;;</c> watches a <c>List&lt;T&gt;</c> (windowed to
/// <see cref="WindowRows"/> rows starting at <c>.x</c>, count <c>.y</c>) or a <c>Stored&lt;T&gt;</c> into a
/// <c>[Reported]</c> buffer <c>xanaduWatchOut_&lt;name&gt;</c>.</item>
/// <item>A <c>uniform float4 xanaduWatchImg_&lt;name&gt;;</c> watches an <c>Image&lt;T&gt;</c> into the frame's
/// <c>[Shared]</c> <see cref="SharedImage"/> and <see cref="SharedImageInfo"/> so the editor's image viewer reads it
/// straight on the GPU.</item>
/// </list>
/// Without any watch uniform, the source is returned unchanged.
/// </summary>
public static partial class WatchNodes
{
    public const string BufPrefix = "xanaduWatchBuf_";
    public const string ImgPrefix = "xanaduWatchImg_";
    public const string OutPrefix = "xanaduWatchOut_";
    public const string CopyPrefix = "xanaduWatchCopy_";

    /// <summary>
    /// A watched list's second copy, made just before the node a run stops at: the runner leaves it out of whole frames, so it is only ever "before" a cut.
    /// </summary>
    public const string BeforePrefix = "xanaduWatchBefore_";
    public const string BeforeCopyPrefix = "xanaduWatchBeforeCopy_";
    public const string SharedImage = "xanaduWatchImage";
    public const string SharedImageInfo = "xanaduWatchImageInfo";

    /// <summary>Rows copied per frame for a watched <c>List&lt;T&gt;</c>.</summary>
    public const int WindowRows = 64;

    /// <summary>Maximum dimensions of <see cref="SharedImage"/>.</summary>
    public const int ImageMaxWidth = 1280, ImageMaxHeight = 720;

    /// <summary>The label the generated watch passes carry in Slang's errors.</summary>
    private const string Label = "watch (generated)";

    /// <summary>Appends watch trigger uniforms to <paramref name="source"/> for the requested buffers and image.</summary>
    public static string Ask(string source, IEnumerable<string> buffers, string? image)
    {
        var sb = new StringBuilder(source);
        foreach (string name in buffers)
            sb.Append($"\nuniform float4 {BufPrefix}{name};");
        if (image is not null)
            sb.Append($"\nuniform float4 {ImgPrefix}{image};");
        return sb.ToString();
    }

    /// <summary>Lowers every watch uniform in <paramref name="source"/> into a copy pass at the end of <c>graph()</c>.</summary>
    public static string Lower(string source)
    {
        string code = BuildText.Blank(source);
        MatchCollection matches = Asked().Matches(code);
        if (matches.Count == 0)
            return source;
        if (XsStack.Holds(source))
            return LowerXs(source, matches);

        StackBuild? build;
        try
        {
            build = StackBuild.Of(source);
        }
        catch (BuildProblem)
        {
            return source;
        }
        if (build is null)
            return source;

        Match entry = Entry().Match(code);
        if (!entry.Success)
            return source;
        int close = BuildText.Matching(code, code.IndexOf('{', entry.Index + entry.Length));
        if (close < 0)
            return source;

        var decls = new StringBuilder();
        var calls = new StringBuilder();
        var seenBuffers = new HashSet<string>(StringComparer.Ordinal);
        bool imageDone = false;

        foreach (Match match in matches)
        {
            string kind = match.Groups["kind"].Value;
            string name = match.Groups["name"].Value;
            if (kind == "Buf")
            {
                if (!seenBuffers.Add(name))
                    continue;
                BuildBuffer? buffer = build.Buffers.FirstOrDefault(b => b.Name == name);
                if (buffer is null)
                    continue;
                EmitBuffer(decls, calls, buffer);
            }
            else if (kind == "Img" && !imageDone)
            {
                BuildImage? image = build.Images.FirstOrDefault(im => im.Name == name);
                if (image is null)
                    continue;
                imageDone = true;
                EmitImage(decls, calls, image);
            }
        }

        if (calls.Length == 0)
            return source;

        string generated = $"\n#line 1 \"{Label}\"\n{decls}";
        return source[..close] + calls + source[close..] + generated;
    }

    private static void EmitBuffer(StringBuilder decls, StringBuilder calls, BuildBuffer buffer)
    {
        Copy(decls, calls, buffer, OutPrefix + buffer.Name, CopyPrefix + buffer.Name);
        Copy(decls, calls, buffer, BeforePrefix + buffer.Name, BeforeCopyPrefix + buffer.Name);
    }

    /// <summary>One copy of a watched buffer into <paramref name="outName"/> by the pass <paramref name="passName"/>.</summary>
    private static void Copy(StringBuilder decls, StringBuilder calls, BuildBuffer buffer, string outName, string passName)
    {
        string name = buffer.Name;
        if (buffer.Stored)
        {
            decls.Append($$"""
                [Reported] Stored<{{buffer.Type}}> {{outName}};
                [Pass(1, over: 1)]
                void {{passName}}(uint i)
                {
                    {{outName}} = {{name}};
                }

                """);
        }
        else
        {
            string guard = buffer.HostSized
                ? $"i < count"
                : $"i < count && src < {buffer.Count}u";
            decls.Append($$"""
                [Reported] [Size({{WindowRows}})] List<{{buffer.Type}}> {{outName}};
                [Pass(64, over: {{WindowRows}})]
                void {{passName}}(uint i)
                {
                    uint first = uint(max({{BufPrefix}}{{name}}.x, 0.0));
                    uint count = uint(max({{BufPrefix}}{{name}}.y, 0.0));
                    uint src = first + i;
                    if ({{guard}})
                        {{outName}}[i] = {{name}}[src];
                }

                """);
        }
        calls.Append($" {passName}();");
    }

    private static void EmitImage(StringBuilder decls, StringBuilder calls, BuildImage image)
    {
        string name = image.Name;
        string passName = CopyPrefix + name;
        int kind = ImageKind(image.Type);
        string convert = ToFloat4($"{name}[p]", image.Type);

        decls.Append($"[Shared] [Size({ImageMaxWidth}, {ImageMaxHeight})] Image<float4> {SharedImage};\n");
        decls.Append($"[Shared] Stored<uint4> {SharedImageInfo};\n");

        if (image.Size.Fixed)
        {
            int cw = Math.Min(image.Size.Width, ImageMaxWidth);
            int ch = Math.Min(image.Size.Height, ImageMaxHeight);
            decls.Append($$"""
                [Pass(64, over: {{cw * ch}})]
                void {{passName}}(uint i)
                {
                    uint2 p = uint2(i % {{cw}}u, i / {{cw}}u);
                    if (i == 0)
                        {{SharedImageInfo}} = uint4({{cw}}u, {{ch}}u, {{kind}}u, {{SharedImageInfo}}.w + 1u);
                    {{SharedImage}}[p] = {{convert}};
                }

                """);
        }
        else if (image.Screen)
        {
            decls.Append($$"""
                [Pixels]
                void {{passName}}(ItemInput i, Canvas canvas)
                {
                    uint2 p = uint2(i.pixel);
                    if (group.pixel.x == 0 && group.pixel.y == 0)
                        {{SharedImageInfo}} = uint4(min(uint(frame.screen.x), {{ImageMaxWidth}}u), min(uint(frame.screen.y), {{ImageMaxHeight}}u), {{kind}}u, {{SharedImageInfo}}.w + 1u);
                    if (p.x < {{ImageMaxWidth}}u && p.y < {{ImageMaxHeight}}u)
                        {{SharedImage}}[p] = {{convert}};
                }

                """);
        }
        else
        {
            float scale = image.Size.Scale > 0 ? image.Size.Scale : 1f;
            string scaleText = scale.ToString("G", CultureInfo.InvariantCulture);
            decls.Append($$"""
                [Pixels(over: {{name}})]
                void {{passName}}(ItemInput i, Canvas canvas)
                {
                    uint2 p = group.pixel;
                    if (p.x == 0 && p.y == 0)
                    {
                        uint2 ext = uint2(max(ceil(canvas.size * {{scaleText}}), 1.0));
                        {{SharedImageInfo}} = uint4(min(ext.x, {{ImageMaxWidth}}u), min(ext.y, {{ImageMaxHeight}}u), {{kind}}u, {{SharedImageInfo}}.w + 1u);
                    }
                    if (p.x < {{ImageMaxWidth}}u && p.y < {{ImageMaxHeight}}u)
                        {{SharedImage}}[p] = {{convert}};
                }

                """);
        }
        calls.Append($" {passName}();");
    }

    /// <summary>
    /// An XSlang stack's watches, in XSlang: outboxes and copy systems that read what they copy, so each runs after what
    /// writes it. An image is copied by a pixel system over the watch window, a texel each, as far as the image reaches.
    /// </summary>
    private static string LowerXs(string source, MatchCollection matches)
    {
        StackBuild? build;
        try
        {
            XsStack.Lower(source, out build, out _);
        }
        catch (System.InvalidOperationException)
        {
            return source;
        }

        if (build is null)
            return source;
        var text = new StringBuilder($"\n#line 1 \"{Label}.xs\"\n");
        bool imageDone = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in matches)
        {
            string name = match.Groups["name"].Value;
            if (match.Groups["kind"].Value == "Buf" && seen.Add(name) && build.Buffers.FirstOrDefault(b => b.Name == name) is { } buffer)
            {
                CopyXs(text, buffer, OutPrefix + name, CopyPrefix + name);
                CopyXs(text, buffer, BeforePrefix + name, BeforeCopyPrefix + name);
            }
            else if (match.Groups["kind"].Value == "Img" && !imageDone && build.Images.FirstOrDefault(im => im.Name == name) is { } image)
            {
                imageDone = true;
                text.Append($$"""
                    [Shared] image float4 {{SharedImage}}[{{ImageMaxWidth}}, {{ImageMaxHeight}}];
                    [Shared] resource uint4 {{SharedImageInfo}};
                    system {{CopyPrefix}}{{name}} each pixel texel in {{SharedImage}} reads {{name}}
                    {
                        uint w = 0, h = 0;
                        {{name}}.GetDimensions(w, h);
                        uint2 p = texel.at;
                        if (p.x == 0 && p.y == 0)
                            {{SharedImageInfo}} = uint4(min(w, {{ImageMaxWidth}}u), min(h, {{ImageMaxHeight}}u), {{ImageKind(image.Type)}}u, {{SharedImageInfo}}.w + 1u);
                        if (p.x < w && p.y < h)
                            texel.value = {{ToFloat4($"{name}[p]", image.Type)}};
                    }

                    """);
            }
        }

        return source + text;
    }

    /// <summary>One copy of a watched buffer into the outbox <paramref name="outName"/> by the system <paramref name="systemName"/>.</summary>
    private static void CopyXs(StringBuilder text, BuildBuffer buffer, string outName, string systemName)
    {
        string name = buffer.Name;
        // A block's part is read through its block; the world's parts need no reads: its groups run before any copy.
        string reads = buffer.Bundle switch
        {
            null => $" reads {name}",
            "world" => "",
            { } block => $" reads {block}",
        };
        if (buffer.Stored)
        {
            text.Append($"outbox {buffer.Type} {outName}[1];\nsystem {systemName} once{reads} {{ {outName}[0] = {name}; }}\n");
            return;
        }

        string guard = buffer.HostSized ? "i < count" : $"i < count && src < {buffer.Count}u";
        text.Append($$"""
            outbox {{buffer.Type}} {{outName}}[{{WindowRows}}];
            system {{systemName}} each i < {{WindowRows}}{{reads}}
            {
                uint first = uint(max({{BufPrefix}}{{name}}.x, 0.0));
                uint count = uint(max({{BufPrefix}}{{name}}.y, 0.0));
                uint src = first + i;
                if ({{guard}})
                    {{outName}}[i] = {{name}}[src];
            }

            """);
    }

    private static int ImageKind(string type) => type switch
    {
        "uint" or "int" or "uint2" or "int2" or "uint4" or "int4" => 1,
        "float" => 2,
        _ => 0,
    };

    private static string ToFloat4(string expr, string type) => type switch
    {
        "float4" => expr,
        "float3" => $"float4({expr}, 1.0)",
        "float2" => $"float4({expr}, 0.0, 1.0)",
        "float" => $"float4({expr}, {expr}, {expr}, 1.0)",
        "uint4" or "int4" => $"float4({expr})",
        "uint2" or "int2" => $"float4(float2({expr}), 0.0, 1.0)",
        "uint" or "int" => $"float4(float({expr}), 0.0, 0.0, 1.0)",
        _ => $"float4({expr})",
    };

    [GeneratedRegex(@"\buniform\s+float4\s+xanaduWatch(?<kind>Buf|Img)_(?<name>\w+)\s*;")]
    private static partial Regex Asked();

    [GeneratedRegex(@"\bvoid\s+(?:graph|build)\s*\(\s*\)")]
    private static partial Regex Entry();
}
