namespace XSlang.Frames;

/// <summary>
/// <c>alias.Name</c> in code (§5.1): what it reaches is checked, then the <c>alias.</c> is blanked in the module's text, for
/// what a program declares has one name everywhere once lowered. Every span stays where it was.
/// </summary>
internal static class FrameAliases
{
    /// <summary>Whether token <paramref name="k"/> is an alias of <paramref name="module"/> naming something in the module it stands for.</summary>
    public static bool At(FrameModule module, IReadOnlyList<Token> tokens, int k) =>
        module.Aliases.ContainsKey(tokens[k].Text) && k + 1 < tokens.Count && tokens[k + 1].Is(".") && (k == 0 || !tokens[k - 1].Is(".") && !tokens[k - 1].Is("->"));

    public static void Check(FrameProgram program, FrameModule module)
    {
        IReadOnlyList<Token> tokens = module.File.Tokens;
        for (int k = 1; k + 1 < tokens.Count; k++)
        {
            if (!module.Aliases.TryGetValue(tokens[k].Text, out string? used))
                continue;
            if (At(module, tokens, k) && program.Hides(used, tokens[k + 2].Text))
                program.Problem(module, tokens[k].Line, $"{tokens[k + 2].Text} is {used}'s own: it isn't public");
            else if (tokens[k - 1].IsWord && !tokens[k - 1].Is("as") && !tokens[k - 1].Is("return") && (tokens[k + 1].Is("=") || tokens[k + 1].Is(";") || tokens[k + 1].Is(",") || tokens[k + 1].Is(")")))
                program.Problem(module, tokens[k].Line, $"{tokens[k].Text} is what this module calls {used}: name the variable something else");
        }
    }

    /// <summary>The module's text with every <c>alias.</c> blanked.</summary>
    public static string Blanked(FrameModule module) => Blanked(module, module.File.Text, module.File.Tokens);

    /// <summary>Code of the module's, a prefab's argument, with every <c>alias.</c> blanked.</summary>
    public static string Blanked(FrameModule module, string code) => Blanked(module, code, Lexer.Read(code, module.File.Label));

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
