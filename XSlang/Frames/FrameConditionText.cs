namespace XSlang.Frames;

/// <summary>
/// What a condition or a thread count reads (§5.3), as Slang: each singleton its buffer's row, each loop counter its value
/// this round, <c>Count&lt;T&gt;()</c> how many entities have T, and the one system a condition calls its result word.
/// </summary>
internal static class FrameConditionText
{
    /// <param name="word">A call's result word.</param>
    public static string Of(FrameProgram program, FlatTest test, Func<FlatCall, string> word) =>
        Rewrite(program, test.List, test.Condition.Text, test.Line, (tokens, k) =>
        {
            if (test.Result is { } call && Called(tokens, k, call) is { } close)
                return (call.System.Item.Return == "bool" ? $"({word(call)} != 0u)" : word(call), close);
            return test.Counters.TryGetValue(tokens[k].Text, out uint value) ? ($"{value}u", k) : null;
        });

    /// <summary>The number of the case a switch's value opens, from 1: the <c>default</c>'s (or 0) when no label matches.</summary>
    public static string Case(FrameModule module, IReadOnlyList<SwitchCase> cases)
    {
        uint other = 0u;
        var sb = new System.Text.StringBuilder();
        foreach ((int i, SwitchCase c) in cases.Index())
        {
            if (c.Default)
                other = (uint)i + 1u;
            if (c.Labels.Count > 0)
                sb.Append($"{string.Join(" || ", c.Labels.Select(l => $"_v == uint({FrameAliases.Blanked(module, l).Trim()})"))} ? {i + 1}u : ");
        }

        return $"{sb}{other}u";
    }

    /// <summary>The n of <c>[Threads(n)]</c> or <c>[Groups(n, k)]</c>, over what any code may read.</summary>
    public static string Count(FrameProgram program, FrameFunction system, string text) => Rewrite(program, system, text, system.Item.Line, (_, _) => null);

    /// <summary>The text with each name <paramref name="own"/> knows, each singleton and each count in its place.</summary>
    private static string Rewrite(FrameProgram program, FrameFunction function, string text, int line, Func<List<Token>, int, (string, int)?> own)
    {
        FrameModule module = function.Module;
        List<Token> tokens = Lexer.Read(text, module.File.Label, []);
        var sb = new System.Text.StringBuilder();
        int at = 0;
        for (int k = 0; k < tokens.Count; k++)
        {
            Token token = tokens[k];
            if (!token.IsWord || k > 0 && (tokens[k - 1].Is(".") || tokens[k - 1].Is("->")))
                continue;
            (string Text, int Last)? with = IsCount(tokens, k) ? Counted(program, module, tokens, k, line)
                : own(tokens, k) ?? (SingletonUses.At(program, module, tokens, k) is { } single ? FrameSingletons.Access(program, single.Type, tokens, single.At, module.File.Label)
                    : FrameAliases.At(module, tokens, k) ? ("", k + 1) : null);
            if (with is not { } edit)
                continue;
            sb.Append(text, at, token.Start - at).Append(edit.Text);
            at = tokens[edit.Last].End;
            k = edit.Last;
        }

        return sb.Append(text, at, text.Length - at).ToString();
    }

    /// <summary>Whether <c>Count&lt;T&gt;(</c> starts at token <paramref name="k"/>: a count of entities, in a condition or in code.</summary>
    public static bool IsCount(IReadOnlyList<Token> tokens, int k)
    {
        if (!tokens[k].Is("Count") || k + 4 >= tokens.Count || !tokens[k + 1].Is("<") || !tokens[k + 2].IsWord)
            return false;
        int close = tokens[k + 3].Is(".") ? k + 5 : k + 3;
        return close + 1 < tokens.Count && tokens[close].Is(">") && tokens[close + 1].Is("(");
    }

    /// <summary><c>Count&lt;T&gt;()</c> from token <paramref name="k"/>, T a name or <c>alias.Name</c>: a prefab counts by its mark, all built on it too. Returns its Slang and its last token.</summary>
    public static (string, int) Counted(FrameProgram program, FrameModule module, IReadOnlyList<Token> tokens, int k, int line)
    {
        int close = k + 1;
        while (close < tokens.Count && !tokens[close].Is(">"))
            close++;
        string name = string.Concat(tokens.Skip(k + 2).Take(close - k - 2).Select(t => t.Text));
        FrameType? type = program.Type(module, name);
        if (type?.Kind is not (TypeKind.Component or TypeKind.Tag or TypeKind.Prefab or TypeKind.Relation) || close + 2 >= tokens.Count || !tokens[close + 1].Is("(") || !tokens[close + 2].Is(")"))
            throw new XsError(module.File.Label, line, $"Count<{name}>() counts entities with a component, tag or prefab, or the rows of a relation; {name} is none");
        if (type.Kind == TypeKind.Relation)
            return ($"_spineRelCount_{type.Name}()", close + 2);
        return ($"_spineCount({(type.Kind == TypeKind.Component ? "_spineCompBit_" : "_spineTagBit_")}{type.Name})", close + 2);
    }

    /// <summary>The closing parenthesis of the call of <paramref name="call"/>'s system that starts at token <paramref name="k"/> (<c>Name(…)</c> or <c>alias.Name(…)</c>); null when none does.</summary>
    private static int? Called(List<Token> tokens, int k, FlatCall call)
    {
        int name = k + 2 < tokens.Count && tokens[k + 1].Is(".") && tokens[k + 2].Text == call.System.Name ? k + 2 : k;
        if (tokens[name].Text != call.System.Name || name + 1 >= tokens.Count || !tokens[name + 1].Is("("))
            return null;
        int depth = 0;
        for (int j = name + 1; j < tokens.Count; j++)
        {
            depth += tokens[j].Is("(") ? 1 : tokens[j].Is(")") ? -1 : 0;
            if (depth == 0)
                return j;
        }

        return null;
    }
}
