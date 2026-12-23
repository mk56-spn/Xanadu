namespace XSlang.Frames;

/// <summary>
/// <c>alias.Name</c> in code (§5.1): what it reaches is checked, then the <c>alias.</c> is blanked in the module's text, for
/// what a program declares has one name everywhere once lowered. Every span stays where it was.
/// </summary>
internal static class FrameAliases
{
    /// <summary>Populates <see cref="FrameModule.AliasTokens"/> for every module using lexical scope and member resolution.</summary>
    public static void Resolve(FrameProgram program) => AliasResolver.Resolve(program);

    /// <summary>Whether token <paramref name="k"/> is an alias of <paramref name="module"/> naming something in the module it stands for.</summary>
    public static bool At(FrameModule module, IReadOnlyList<Token> tokens, int k) =>
        ReferenceEquals(tokens, module.File.Tokens)
            ? module.AliasTokens.Contains(k)
            : module.Aliases.ContainsKey(tokens[k].Text) && k + 1 < tokens.Count && tokens[k + 1].Is(".") && (k == 0 || !tokens[k - 1].Is(".") && !tokens[k - 1].Is("->"));

    public static void Check(FrameProgram program, FrameModule module)
    {
        IReadOnlyList<Token> tokens = module.File.Tokens;
        foreach (int k in module.AliasTokens)
            if (k + 2 < tokens.Count && module.Aliases.TryGetValue(tokens[k].Text, out string? used) && program.Hides(used, tokens[k + 2].Text))
                program.Problem(module, tokens[k].Line, $"{tokens[k + 2].Text} is {used}'s own: it isn't public");
    }

    /// <summary>The module's text with every <c>alias.</c> blanked.</summary>
    public static string Blanked(FrameModule module) => Blanked(module, module.File.Text, module.File.Tokens);

    /// <summary>Code of the module's, a prefab's argument, with every <c>alias.</c> blanked.</summary>
    public static string Blanked(FrameModule module, string code) => Blanked(module, code, Lexer.Read(code, module.File.Label));

    /// <summary>
    /// What a declaration says of its rows, their type and how many there are, which may name another module's type or constant
    /// through its alias, blanked.
    /// </summary>
    public static Item RowsBlanked(FrameModule module, Item item) => item switch
    {
        InboxItem inbox => inbox with { Type = Written(module, inbox.Type)!, Size = Written(module, inbox.Size) },
        OutboxItem outbox => outbox with { Type = Written(module, outbox.Type)!, Size = Written(module, outbox.Size) },
        EventItem evt => evt with { Capacity = Written(module, evt.Capacity) },
        RelationItem relation => relation with { Capacity = Written(module, relation.Capacity) },
        UniformItem uniform => uniform with { Type = Written(module, uniform.Type)! },
        PoolItem pool => pool with
        {
            Count = Written(module, pool.Count)!,
            Options = pool.Options.ToDictionary(o => o.Key, o => o.Key is "type" or "rows" or "size" or "mips" ? Written(module, o.Value)! : o.Value),
        },
        _ => item,
    };

    private static string? Written(FrameModule module, string? code) => code is null ? null : Blanked(module, code).Trim();

    private static string Blanked(FrameModule module, string code, IReadOnlyList<Token> tokens)
    {
        if (module.Aliases.Count == 0)
            return code;
        char[] text = code.ToCharArray();
        for (int k = 0; k < tokens.Count; k++)
            if (At(module, tokens, k))
                text.AsSpan(tokens[k].Start, tokens[k + 1].End - tokens[k].Start).Fill(' ');
        return new string(text);
    }
}
