using System;
using System.Collections.Generic;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The types a <c>[Saved]</c> field may have. A scene file knows the leaves: <c>bool</c>, <c>uint</c>, <c>int</c>,
/// <c>float</c> and <c>half</c>, their 2..4 vectors, the <c>floatRxC</c> matrices and <c>Entity</c>. A program's own
/// structs are read here so their fields can be saved as leaves, and its enums so they are saved as their number.
/// </summary>
internal sealed class SpineSavedTypes
{
    private static readonly string[] Scalars = ["bool", "uint", "int", "float", "half"];

    private readonly Dictionary<string, string> _structs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _enums = new(StringComparer.Ordinal);

    /// <summary>The leaf types and their word counts, as a scene file names them.</summary>
    public static IReadOnlyList<(string Name, int Words)> Leaves { get; } = MakeLeaves();

    /// <summary>The structs and enums <paramref name="ir"/>'s plain Slang declares.</summary>
    public static SpineSavedTypes Of(SpineIr ir)
    {
        var types = new SpineSavedTypes();
        foreach (SpineHelper helper in ir.Helpers)
            types.Add(helper);
        return types;
    }

    /// <summary>The words one leaf of <paramref name="type"/> takes in a scene file; 0 when it isn't a leaf type.</summary>
    public static int Words(string type)
    {
        foreach ((string name, int words) in Leaves)
            if (name == type)
                return words;
        return 0;
    }

    /// <summary>The body of the struct named <paramref name="name"/>, or null.</summary>
    public string? Struct(string name) => _structs.GetValueOrDefault(name);

    public bool IsEnum(string name) => _enums.Contains(name);

    private void Add(SpineHelper helper)
    {
        if (!helper.Text.Contains("struct ", StringComparison.Ordinal) && !helper.Text.Contains("enum ", StringComparison.Ordinal))
            return;
        List<XsToken> tokens = Lexer.Read(helper.Text, helper.SourceLabel);
        for (int i = 0; i + 2 < tokens.Count; i++)
        {
            if (tokens[i].Text is not ("struct" or "enum") || !tokens[i + 1].IsWord)
                continue;
            int open = i + 2;
            while (open < tokens.Count && !tokens[open].Is("{") && !tokens[open].Is(";")) open++;
            if (open >= tokens.Count || tokens[open].Is(";"))
                continue;
            int close = open, depth = 0;
            for (; close < tokens.Count; close++)
            {
                depth += tokens[close].Is("{") ? 1 : tokens[close].Is("}") ? -1 : 0;
                if (depth == 0) break;
            }
            if (close >= tokens.Count)
                return;
            if (tokens[i].Is("enum"))
                _enums.Add(tokens[i + 1].Text);
            else
                _structs[tokens[i + 1].Text] = helper.Text[tokens[open].End..tokens[close].Start];
            i = close;
        }
    }

    private static List<(string, int)> MakeLeaves()
    {
        List<(string, int)> leaves = [("Entity", 1)];
        foreach (string scalar in Scalars)
        {
            leaves.Add((scalar, 1));
            for (int n = 2; n <= 4; n++)
                leaves.Add(($"{scalar}{n}", n));
        }
        for (int r = 2; r <= 4; r++)
            for (int c = 2; c <= 4; c++)
                leaves.Add(($"float{r}x{c}", r * c));
        return leaves;
    }
}
