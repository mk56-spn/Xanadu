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

    /// <summary>The n of <c>[Threads(n)]</c> or <c>[Groups(n, k)]</c>, over the system's own singletons.</summary>
    public static string Count(FrameProgram program, FrameFunction system, string text) => Rewrite(program, system, text, system.Item.Line, (_, _) => null);

    /// <summary>The text with each name <paramref name="own"/> knows, each singleton the function takes and each count in its place.</summary>
    private static string Rewrite(FrameProgram program, FrameFunction function, string text, int line, Func<List<Token>, int, (string, int)?> own)
    {
        FrameModule module = function.Module;
        List<Token> tokens = Lexer.Read(text, module.File.Label, []);
        Dictionary<string, FrameType> singletons = new(StringComparer.Ordinal);
        foreach (Param p in function.Item.Params ?? [])
            if (p.Name is not null && program.Type(module, p.Type) is { Kind: TypeKind.Singleton } type)
                singletons[p.Name] = type;
        var sb = new System.Text.StringBuilder();
        int at = 0;
        for (int k = 0; k < tokens.Count; k++)
        {
            Token token = tokens[k];
            if (!token.IsWord || k > 0 && (tokens[k - 1].Is(".") || tokens[k - 1].Is("->")))
                continue;
            (string Text, int Last)? with = token.Is("Count") && k + 1 < tokens.Count && tokens[k + 1].Is("<") ? Counted(program, module, tokens, k, line)
                : own(tokens, k) ?? (singletons.TryGetValue(token.Text, out FrameType? single) ? FrameSingletons.Access(program, single, tokens, k, module.File.Label)
                    : FrameAliases.At(module, tokens, k) ? ("", k + 1) : null);
            if (with is not { } edit)
                continue;
            sb.Append(text, at, token.Start - at).Append(edit.Text);
            at = tokens[edit.Last].End;
            k = edit.Last;
        }

        return sb.Append(text, at, text.Length - at).ToString();
    }

    /// <summary><c>Count&lt;T&gt;()</c> from token <paramref name="k"/>, T a name or <c>alias.Name</c>: a prefab counts by its tag.</summary>
    private static (string, int) Counted(FrameProgram program, FrameModule module, List<Token> tokens, int k, int line)
    {
        int close = tokens.FindIndex(k, t => t.Is(">"));
        string name = close < 0 ? "" : string.Concat(tokens.Skip(k + 2).Take(close - k - 2).Select(t => t.Text));
        FrameType? type = program.Type(module, name);
        if (type?.Kind is not (TypeKind.Component or TypeKind.Tag or TypeKind.Prefab) || close + 2 >= tokens.Count || !tokens[close + 1].Is("(") || !tokens[close + 2].Is(")"))
            throw new XsError(module.File.Label, line, $"Count<{name}>() counts entities with a component, tag or prefab; {name} is none");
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
