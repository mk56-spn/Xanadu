using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Hover documentation for attributes in Slang and Xanadu shaders: library attributes read from
/// <c>attributes.slang</c> (<c>[Default]</c>, <c>[Global]</c>, …), Xanadu's render-graph and ECS
/// compiler attributes (<c>[Pass]</c>, <c>[Size]</c>, <c>[Draw]</c>, <c>[System]</c>, …), and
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
        // Xanadu graph & resource attributes
        ["Size"] = ("n | w, h",
            "Sets a resource's capacity: [Size(n)] gives a List<T>, Lives<T>, or library block n elements (kept across frames); [Size(w, h)] gives an Image<T> a fixed size of w × h texels (1 to 8192 each way)."),
        ["Scale"] = ("s",
            "Sizes an Image<T> as a multiple s (0 < s ≤ 4) of the item's box, rounded up — e.g. [Scale(0.5)] for a half-resolution pass."),
        ["Clear"] = ("value",
            "Clears an Image<T> to value before the graph runs each frame (default is 0)."),
        ["Kept"] = ("",
            "Keeps an Image<T>'s texels from frame to frame per item; cleared only when first created or when its box resizes."),
        ["Cached"] = ("",
            "Keeps a List<T>, Stored<T>, Image<T>, or block across frames and only refills it when inputs or uniforms change."),
        ["History"] = ("source",
            "Double-buffered previous frame's copy of source (an Image<T> or List<T> declared in the same graph). The two swap automatically at the end of each frame."),
        ["Host"] = ("",
            "Marks a List<T> or Stored<T> filled by the CPU host. Without [Size(n)], the host also sizes it at run time."),
        ["Reported"] = ("",
            "Marks a List<T> or Stored<T> whose GPU writes are read back by the host (or shaped by a [Typeset] glyph list)."),
        ["Shared"] = ("",
            "Makes an Image<T> or List<T> frame-wide rather than per-item or per-material: every graph declaring the same name and type shares it, and materials that write it run before materials that read it."),
        ["View"] = ("",
            "Marks a screen-sized rgba8 Image<float4> rendered by the host from the canvas subtree named on the material (CanvasMaterial.SetView); read-only in the graph."),
        ["Precise"] = ("",
            "Requests full 32-bit float channels for an Image<T> (e.g. rg32f / rgba32f) instead of the default 16-bit half-float format."),
        ["Compact"] = ("",
            "Requests compact 8-bit normalized texels (r8 / rgba8) for an Image<T> instead of floating-point."),
        ["Block"] = ("sizes...",
            "Declares a reusable resource bundle struct holding sized lists ([Size], [History], Stored<T>) and its own [Pass] functions, instantiated in a graph with [Size(...)] BlockName name;."),
        ["Copies"] = ("",
            "Marks the Stored<uint>, [Size(n)] List<uint>, or inner block inside a [Block] whose count drives a draw's copies: name argument."),

        // Xanadu pass, draw & schedule attributes
        ["Pass"] = ("threads = 64, over: n | groups: g",
            "Declares a compute pass dispatched over n items (or g workgroups) with threads per group. Called from graph() or a [Schedule] function."),
        ["Pixels"] = ("w = 8, h = 8, over: image",
            "Declares a pixel compute pass running in w × h tiles over the item's box (or over a declared image's texels with over: image)."),
        ["Each"] = ("list",
            "Shorthand for a [Pass] or [Draw] that runs once per element of a [Size(n)] List<T> or Lives<T> (automatically skipping dead Lives). The list name may be omitted if only one list holds the parameter's type."),
        ["Draw"] = ("shade: fn, blend: ..., copies: ..., grid: ...",
            "Declares a graphics draw step in a graph, pairing a vertex/deform function with its fragment shader (shade:), optional blending, instancing (copies:), and mesh subdivision (grid:)."),
        ["MeshDraw"] = ("verts, tris, shade: fn, ...",
            "Declares a mesh-shader draw step in a graph. Supports per-item/grid sugar (each:, count:), task shaders (task:), blending (blend:), and instancing (copies:)."),
        ["Fixture"] = ("list: n, ...",
            "Marks a schedule in a stack's fixture.slang that stands in for the host in the shader IDE: its uniform assignments become defaults, its passes fill the [Host] lists (sized list: n), and it runs only when picked. The game never compiles fixture files."),
        ["Schedule"] = ("",
            "Marks a reusable CPU-side schedule helper function that dispatches [Pass]es and can be called from graph()."),
        ["Opaque"] = ("",
            "On [Draw] or [MeshDraw]: writes to the depth buffer and overwrites colour without blending (cannot be combined with blend:)."),
        ["OneSided"] = ("",
            "On [MeshDraw]: enables back-face culling, dropping triangles facing away from the camera."),
        ["OrderDepth"] = ("",
            "On [Draw] or [MeshDraw]: tests depth by draw order rather than standard scene depth comparison."),

        // Xanadu GPU ECS attributes
        ["Rows"] = ("over: count, levels: ..., parent: ..., depth: ..., children: ..., next: ..., parents: ...",
            "Declares the row-lookup function (bool rowAt(uint index, out Row row)) and optional tree-traversal helpers used by GPU [System] functions."),
        ["System"] = ("downwards | upwards, parents",
            "Declares a GPU ECS system lowered to a [Pass] over [Rows]. Parameters read (in), write (out), or update (inout) matching List<T> columns by type; downwards/upwards walks tree levels in order, parents runs only on rows with children."),
        ["With"] = ("Tag",
            "Filters a [System] so it only runs on rows whose tag column Tag is non-zero."),
        ["Without"] = ("Tag",
            "Filters a [System] so it only runs on rows whose tag column Tag is zero."),
        ["Parent"] = ("",
            "On a [System] parameter ([Parent] T above): reads the parent row's component T, or a default T() for root rows."),

        // Xanadu host-literal attributes
        ["Words"] = ("\"text\", ..., size, ...",
            "Host-filled List<Glyph> shaped from literal strings at compile/load time at the given font size (optional bold and wrap width)."),
        ["Typeset"] = ("characters, size",
            "Host-filled List<Glyph> dynamically shaped from codepoints written by GPU passes into a [Reported] List<uint>."),
        ["Screen"] = ("width, height",
            "Host-filled List<Screen> mapping a width × height design space onto the item."),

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
