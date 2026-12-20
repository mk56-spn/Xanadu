namespace XSlang.Frames;

/// <summary>A singleton named in code.</summary>
/// <param name="From">The first token: the alias's, when it is reached through one.</param>
/// <param name="At">The token of its own name.</param>
/// <param name="First">Written <c>Play {}</c>: its first value, not what it holds.</param>
internal sealed record SingletonUse(int From, int At, FrameType Type, bool First);

/// <summary>
/// Where code names a singleton (§5.4). Any code reaches one by its name, <c>Play.combo</c> or <c>ui.Focus.widget</c>: a system, a
/// look, a helper, a list's condition or a thread count. The name is a type instead where a type stands: in a declaration
/// (<c>Play old = Play;</c>), a generic argument (<c>has&lt;Toolbar&gt;(e)</c>) or a pointer.
/// </summary>
internal static class SingletonUses
{
    public static IReadOnlyList<SingletonUse> In(FrameProgram program, FrameFunction function)
    {
        IReadOnlyList<Token> tokens = function.Module.File.Tokens;
        (int from, int to) = (function.Item.BodyTokens.Start.Value, function.Item.BodyTokens.End.Value);
        List<SingletonUse> uses = [];
        FrameScopes? scope = null;
        for (int k = from; k < to; k++)
            if (At(program, function.Module, tokens, k) is { } use)
            {
                scope ??= Scope(function, tokens, to);
                if (use.From != use.At || !scope.Local(k))
                    uses.Add(use);
                k = use.At;
            }

        return uses;
    }

    private static FrameScopes Scope(FrameFunction function, IReadOnlyList<Token> tokens, int to)
    {
        int first = function.Item.BodyTokens.Start.Value;
        while (first > 0 && tokens[first - 1].Start >= function.Item.At.Start)
            first--;
        return new FrameScopes(tokens, function.Item, function.Module.File, first, to);
    }

    /// <summary>The singleton named from token <paramref name="k"/>, or null.</summary>
    public static SingletonUse? At(FrameProgram program, FrameModule module, IReadOnlyList<Token> tokens, int k)
    {
        if (!tokens[k].IsWord || k > 0 && (tokens[k - 1].Is(".") || tokens[k - 1].Is("->")))
            return null;
        bool aliased = FrameAliases.At(module, tokens, k) && k + 2 < tokens.Count;
        int at = aliased ? k + 2 : k;
        string written = aliased ? $"{tokens[k].Text}.{tokens[at].Text}" : tokens[k].Text;
        if (program.Type(module, written) is not { Kind: TypeKind.Singleton } type)
            return null;
        Token next = at + 1 < tokens.Count ? tokens[at + 1] : default;
        bool isType = next.IsWord || next.Is("(") || next.Is("*") || k > 0 && tokens[k - 1].Is("<") && next.Is(">");
        bool first = next.Is("{") && at + 2 < tokens.Count && tokens[at + 2].Is("}");
        return isType ? null : new SingletonUse(k, at, type, first);
    }
}
