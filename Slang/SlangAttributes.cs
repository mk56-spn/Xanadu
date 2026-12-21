using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Hover documentation for attributes in Slang and Xanadu shaders: library attributes read from
/// <c>attributes.slang</c> (<c>[Default]</c>, <c>[Global]</c>, …), Xanadu's resource, draw-system and library-module
/// attributes (<c>[Cached]</c>, <c>[Shared]</c>, <c>[OrderDepth]</c>, <c>[Pass]</c>, …), and
/// Slang's built-in attributes (<c>[mutating]</c>, <c>[shader]</c>, <c>[unroll]</c>, <c>[vk::binding]</c>, …).
/// </summary>
internal static partial class SlangAttributes
{
    [GeneratedRegex(@"^\s*(?:public\s+)?([\w:<>]+\s+\w+(?:\s*=\s*[^;]+)?)\s*;", RegexOptions.Multiline)]
    private static partial Regex StructField();

    /// <summary>Builds a hover entry for a library <c>*Attribute</c> struct from its fields and <c>///</c> doc.</summary>
    public static Completion FromStruct(string shortName, string structSource, string? doc)
    {
        int open = structSource.IndexOf('{');
        string body = open >= 0 ? structSource[(open + 1)..] : "";
        var fields = new List<string>();
        foreach (Match match in StructField().Matches(body))
            fields.Add(Regex.Replace(match.Groups[1].Value.Trim(), @"\s+", " "));
        return new Completion(shortName, CompletionKind.Attribute, string.Join(", ", fields), Doc: doc);
    }

    /// <summary>
    /// If <paramref name="column"/> sits on an attribute name inside <c>[…]</c>, returns its hover entry
    /// (library attributes first, then Xanadu compiler and Slang built-in attributes); otherwise null.
    /// </summary>
    public static Completion? Describe(string line, int column, IReadOnlyDictionary<string, Completion> library, out int start)
    {
        static bool Word(char c) => char.IsLetterOrDigit(c) || c == '_';
        start = column;
        if (column < 0 || column >= line.Length)
            return null;

        int comment = line.IndexOf("//", StringComparison.Ordinal);
        if (comment >= 0 && comment <= column)
            return null;

        // Allow hovering right on '[' as well as any character of the attribute name.
        int at = line[column] == '[' && column + 1 < line.Length && Word(line[column + 1]) ? column + 1 : column;
        if (!Word(line[at]))
            return null;

        start = at;
        while (start > 0 && Word(line[start - 1]))
            start--;
        int end = at;
        while (end < line.Length && Word(line[end]))
            end++;

        // Support scoped attributes such as [vk::binding(0, 0)] whether hovering "vk" or "binding".
        if (start >= 2 && line[start - 1] == ':' && line[start - 2] == ':')
        {
            int prefix = start - 2;
            while (prefix > 0 && Word(line[prefix - 1]))
                prefix--;
            if (prefix < start - 2)
                start = prefix;
        }
        else if (end + 2 < line.Length && line[end] == ':' && line[end + 1] == ':' && Word(line[end + 2]))
        {
            end += 2;
            while (end < line.Length && Word(line[end]))
                end++;
        }

        int bracket = start - 1;
        while (bracket >= 0 && line[bracket] == ' ')
            bracket--;
        if (bracket < 0 || line[bracket] != '[' || !IsAttributeBracket(line, bracket))
            return null;

        string name = line[start..end];
        if (library.TryGetValue(name, out Completion lib))
            return lib;
        if (BuiltIns.TryGetValue(name, out (string Detail, string Doc) builtIn))
            return new Completion(name, CompletionKind.Attribute, builtIn.Detail, Doc: builtIn.Doc);
        return null;
    }

    /// <summary>True when the <c>[</c> at <paramref name="bracket"/> starts an attribute rather than an array subscript.</summary>
    internal static bool IsAttributeBracket(string line, int bracket)
    {
        int i = bracket - 1;
        while (i >= 0 && line[i] == ' ')
            i--;
        if (i < 0)
            return true;
        char prev = line[i];
        if (prev is '(' or ',' or ';' or '{')
            return true;
        if (prev == ']')
        {
            // Chained attributes like [Cached] [Size(64)]: walk back to the opening '[' of the previous bracket.
            int depth = 1;
            for (int j = i - 1; j >= 0; j--)
            {
                if (line[j] == ']') depth++;
                else if (line[j] == '[' && --depth == 0)
                    return IsAttributeBracket(line, j);
            }
        }

        return false;
    }

    internal static readonly Dictionary<string, (string Detail, string Doc)> BuiltIns = new(StringComparer.Ordinal)
    {
        // Xanadu resource attributes (on a list, image or block declaration)
        ["Size"] = ("n | w, h",
            "In a library [Block]: sizes a list n elements, or an image w × h texels. A stack sizes its own after the name: list float xs[n]; image float4 far[w, h];"),
        ["Scale"] = ("s",
            "Sizes an image as a multiple s (0 < s ≤ 4) of the item's box, rounded up — e.g. [Scale(0.5)] image float4 glow; for a half-resolution system."),
        ["Clear"] = ("value",
            "Clears an image to value before the stack's systems run each frame (default is 0)."),
        ["Kept"] = ("",
            "Keeps an image's texels from frame to frame per item; cleared only when first created or when its box resizes."),
        ["Cached"] = ("",
            "Keeps a list, image or block across frames and only refills it when what it is made from (uniforms, host lists) changes."),
        ["History"] = ("source",
            "Double-buffered previous frame's copy of source (an image or list of the same stack). The two swap at the end of each frame."),
        ["Host"] = ("",
            "Marks a list the CPU host fills. Without a size, the host also sizes it at run time."),
        ["Reported"] = ("",
            "In a library [Block]: a list whose GPU writes the host reads back."),
        ["Shared"] = ("",
            "Makes an image, list or resource frame-wide rather than per item: every stack declaring the same name and type shares it, and stacks that write it run before stacks that read it."),
        ["View"] = ("",
            "Marks a screen-sized float4 image the host renders from the canvas subtree named on the material (CanvasMaterial.SetView); no system writes it."),
        ["Precise"] = ("",
            "Requests full 32-bit float channels for an image (rg32f / rgba32f) instead of the default 16-bit half floats."),
        ["Compact"] = ("",
            "Requests compact 8-bit normalized texels (r8 / rgba8) for an image instead of floating point."),

        // Xanadu draw-system attributes
        ["Opaque"] = ("",
            "On a draw system with [OrderDepth]: writes the depth and overwrites colour without blending; it never discards, so what it covers is skipped."),
        ["OrderDepth"] = ("",
            "On a draw system: early depth, each corner's depth its z in the slice, kept exactly, so draws sort by their order."),

        // Frame-list settings (Docs/xslang/frame-lists.md §5.1)
        ["Threads"] = ("n",
            "On a system: runs n threads. Its first parameter is the thread's number, a uint."),
        ["Groups"] = ("n, k",
            "On a system: runs n workgroups of k threads. Its first two parameters are the group and the thread in it."),
        ["Where"] = ("Component == value",
            "On a system over entities: only those whose indexed component has the value."),
        ["LastFrame"] = ("",
            "On a system: it reads what the last frame left on purpose, so a later write gives no warning."),
        ["Blend"] = ("Mix",
            "On a look: how its colour joins what is behind it: Mix, Premultiplied, Add, Multiply, Max or Replace."),
        ["Meshlet"] = ("corners, triangles, meshlets",
            "On geometry over a Meshlet: the most corners and triangles a meshlet has, and how many meshlets an entity takes (1 when left out)."),
        ["Corners"] = ("n",
            "On geometry over a Corner: how many corners each primitive of the entity's DynamicMesh has."),
        ["Grid"] = ("across, down",
            "On geometry over a GridPoint: how many cells the grid has each way. The function returns where its point is."),
        ["Scratch"] = ("",
            "On a singleton: working memory, kept across frames but not saved, carried over an edit or shown."),

        // Xanadu library-module attributes (Assets/Shaders/Library)
        ["Block"] = ("sizes...",
            "In a library module: a struct bundling sized lists ([Size], [History], Stored<T>) with its own [Pass] functions; a stack declares one with block Type name[sizes];."),
        ["Copies"] = ("",
            "In a library [Block]: the Stored<uint>, [Size(n)] List<uint> or inner block whose count drives the copies of a draw over the block."),
        ["Pass"] = ("threads = 64, over: n | groups: g",
            "In a library module: a compute pass over n items (or g workgroups) with threads per group, run from a [Schedule] or as block.pass(...) in a stack."),
        ["Schedule"] = ("",
            "In a library module: a function that runs the module's [Pass]es in order; a stack runs it as block.schedule(...)."),

        // Xanadu host-literal attributes
        ["Words"] = ("\"text\", ..., size, ...",
            "On an inbox Glyph: the host fills it with literal strings shaped at load time at the given font size (optional bold and wrap width)."),
        ["Typeset"] = ("characters, size",
            "On an inbox Glyph: the host shapes the codepoints systems write into the named outbox uint, each frame."),
        ["Screen"] = ("width, height",
            "On an inbox Screen: the host maps a width × height design space onto the item."),

        // Standard Slang built-in attributes
        ["mutating"] = ("",
            "Allows a struct or interface method to modify this. In Slang, struct methods are non-mutating by default."),
        ["shader"] = ("\"stage\"",
            "Marks a Slang entry point for a specific pipeline stage (\"vertex\", \"fragment\", \"compute\", \"mesh\", \"amplification\")."),
        ["numthreads"] = ("x, y, z",
            "Specifies the workgroup dimensions (x × y × z threads) of a compute or mesh shader entry point."),
        ["unroll"] = ("count",
            "Instructs the compiler to unroll a loop (optionally up to count iterations)."),
        ["loop"] = ("",
            "Instructs the compiler to keep a loop rolled instead of unrolling it."),
        ["branch"] = ("",
            "Hints that an if or switch statement should use dynamic control-flow branching rather than evaluating both sides."),
        ["flatten"] = ("",
            "Hints that an if or switch statement should evaluate both branches and select the result without branching."),
        ["ForceInline"] = ("",
            "Forces the Slang compiler to inline the function at every call site."),
        ["earlydepthstencil"] = ("",
            "Forces depth and stencil testing to execute before the fragment shader runs."),
        ["Differentiable"] = ("",
            "Marks a function as differentiable for Slang automatic differentiation (fwd_diff / bwd_diff)."),
        ["NoDiffThis"] = ("",
            "Excludes the implicit this parameter from differentiation in a [Differentiable] method."),
        ["ForwardDerivative"] = ("fn",
            "Associates a custom forward-mode derivative function with a [Differentiable] function."),
        ["BackwardDerivative"] = ("fn",
            "Associates a custom reverse-mode derivative function with a [Differentiable] function."),
        ["outputtopology"] = ("\"triangle\" | \"line\" | \"point\"",
            "Declares the output primitive topology emitted by a mesh shader."),
        ["maxvertexcount"] = ("n",
            "Sets the maximum number of vertices a geometry shader can emit."),
        ["__AttributeUsage"] = ("targets",
            "Marks a struct as a user-defined Slang attribute and specifies which declaration targets it may be applied to."),
        ["vk::binding"] = ("binding, set = 0",
            "Assigns an explicit Vulkan SPIR-V descriptor binding and descriptor set index."),
        ["vk::location"] = ("index",
            "Assigns an explicit Vulkan SPIR-V stage input/output location index."),
        ["vk::push_constant"] = ("",
            "Places a uniform or struct parameter into the Vulkan push-constant block."),
    };
}
