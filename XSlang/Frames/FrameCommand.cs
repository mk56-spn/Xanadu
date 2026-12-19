namespace XSlang.Frames;

/// <summary>One <c>cmd.Verb(…)</c> in a body: it lands when its call ends, before the next call starts (§5.5).</summary>
/// <param name="At">The token of its <c>cmd</c>.</param>
/// <param name="Close">The token of its closing parenthesis.</param>
public sealed record FrameCommand(string Verb, IReadOnlyList<FrameArgument> Arguments, int Line, int At, int Close)
{
    /// <summary>The commands in a function's body, in order.</summary>
    public static IReadOnlyList<FrameCommand> In(FunctionItem item, IReadOnlyList<Token> tokens)
    {
        List<FrameCommand> commands = [];
        foreach (FoundCall call in item.Calls.Where(c => c.Alias == "cmd"))
            commands.Add(Read(call, tokens));
        return commands;
    }

    private static FrameCommand Read(FoundCall call, IReadOnlyList<Token> tokens)
    {
        int open = call.Token + 1, from = open + 1, depth = 0, k = open;
        List<FrameArgument> arguments = [];
        for (; k < tokens.Count; k++)
        {
            Token token = tokens[k];
            depth += token.Is("(") || token.Is("[") || token.Is("{") ? 1 : token.Is(")") || token.Is("]") || token.Is("}") ? -1 : 0;
            if (depth > 1 || depth == 1 && !token.Is(","))
                continue;
            if (k > from)
                arguments.Add(FrameArgument.Of(tokens, from, k));
            from = k + 1;
            if (depth == 0)
                break;
        }

        return new FrameCommand(call.Name, arguments, call.Line, call.Token - 2, k);
    }
}

/// <summary>One argument of a command: tokens <paramref name="From"/> up to <paramref name="To"/>.</summary>
/// <param name="Type">The name it leads with when it is all <c>Name</c>, <c>alias.Name</c> or one of them constructed (<c>Health(3)</c>); null for any other expression.</param>
/// <param name="Open">The constructor's <c>(</c>; null when the name is written bare.</param>
public sealed record FrameArgument(int From, int To, string? Type, int? Open)
{
    public static FrameArgument Of(IReadOnlyList<Token> tokens, int from, int to)
    {
        if (!tokens[from].IsWord)
            return new FrameArgument(from, to, null, null);
        string type = tokens[from].Text;
        int k = from + 1;
        if (k + 1 < to && tokens[k].Is(".") && tokens[k + 1].IsWord)
        {
            type += "." + tokens[k + 1].Text;
            k += 2;
        }

        if (k == to)
            return new FrameArgument(from, to, type, null);
        return tokens[k].Is("(") && Closes(tokens, k, to) ? new FrameArgument(from, to, type, k) : new FrameArgument(from, to, null, null);
    }

    /// <summary>Whether the parenthesis at <paramref name="open"/> closes on the last token before <paramref name="to"/>.</summary>
    private static bool Closes(IReadOnlyList<Token> tokens, int open, int to)
    {
        int depth = 0;
        for (int k = open; k < to; k++)
        {
            depth += tokens[k].Is("(") ? 1 : tokens[k].Is(")") ? -1 : 0;
            if (depth == 0)
                return k == to - 1;
        }

        return false;
    }
}
