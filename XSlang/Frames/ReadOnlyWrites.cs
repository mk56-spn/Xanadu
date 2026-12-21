namespace XSlang.Frames;

/// <summary>
/// §5.1: a component or relation taken plain or <c>in</c> is only read, and so is an event. What a body holds of one is a
/// copy, so a write to it, or handing it to a helper's <c>inout</c>, would be lost without a word: it is an error instead.
/// </summary>
internal static class ReadOnlyWrites
{
    private static readonly string[] Writes = ["=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=", "++", "--"];

    public static void Check(FrameProgram program, FrameFunction function)
    {
        ParamUse[] read = [.. function.Shape!.Params.Where(p => p.Param.Name is not null && Reads(p))];
        if (read.Length == 0)
            return;
        IReadOnlyList<Token> tokens = function.Module.File.Tokens;
        HashSet<int> handed = Handed(program, function);
        foreach (ParamUse use in read)
            foreach (int k in function.Uses(use).Where(k => handed.Contains(k) || Written(tokens, k)))
                program.Problem(function.Module, tokens[k].Line, $"{function.Name}: {Fix(use, function.Role == FunctionRole.Look)}");
    }

    private static bool Reads(ParamUse use) => use.Role is ParamRole.Read or ParamRole.Event
        || use.Role == ParamRole.Relation && use.Param.Mode is not (ParamMode.Ref or ParamMode.Out);

    private static string Fix(ParamUse use, bool look)
    {
        (string name, string type) = (use.Param.Name!, use.Param.Type);
        return look || use.Role == ParamRole.Event
            ? $"{name} is only read, so what is written to it is lost: change a copy, '{type} mine = {name};'"
            : $"{name} is only read, so what is written to it is lost: to write it, take 'ref {type} {name}'";
    }

    /// <summary>Whether the variable at token <paramref name="k"/>, or a field, swizzle or element of it, is written there.</summary>
    internal static bool Written(IReadOnlyList<Token> tokens, int k)
    {
        if (tokens[k - 1].Is("++") || tokens[k - 1].Is("--"))
            return true;
        int after = Past(tokens, k);
        return after < tokens.Count && tokens[after].Kind == TokenKind.Punct && Array.IndexOf(Writes, tokens[after].Text) >= 0;
    }

    /// <summary>Past the variable at <paramref name="k"/> and every <c>.member</c> and <c>[index]</c> after it.</summary>
    private static int Past(IReadOnlyList<Token> tokens, int k)
    {
        int after = k + 1;
        while (after + 1 < tokens.Count)
        {
            if (tokens[after].Is("."))
                after += 2;
            else if (tokens[after].Is("["))
                after = Closed(tokens, after) + 1;
            else
                break;
        }

        return after;
    }

    /// <summary>Where the bracket that opens at <paramref name="open"/> closes.</summary>
    private static int Closed(IReadOnlyList<Token> tokens, int open)
    {
        int depth = 0;
        for (int k = open; k < tokens.Count; k++)
        {
            depth += tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{") ? 1 : tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}") ? -1 : 0;
            if (depth == 0)
                return k;
        }

        return tokens.Count - 1;
    }

    /// <summary>The variables the body hands to a helper that writes them: each alone as an argument, or a field or element of it.</summary>
    internal static HashSet<int> Handed(FrameProgram program, FrameFunction function)
    {
        HashSet<int> handed = [];
        IReadOnlyList<Token> tokens = function.Module.File.Tokens;
        foreach (FoundCall call in function.Item.Calls)
        {
            if ((call.Alias is not null && !function.Module.IsAliasAt(call.Token - 2)) || program.Resolve(function.Module, call.Alias, call.Name) is not { Role: FunctionRole.Helper } named)
                continue;
            bool[][] writes = [.. named.Overloads.Select(Writing)];
            int argument = 0;
            foreach ((int from, int to) in Split(tokens, call.Token + 1))
            {
                if (writes.Any(w => argument < w.Length && w[argument]) && from < to && tokens[from].IsWord && Past(tokens, from) == to)
                    handed.Add(from);
                argument++;
            }
        }

        return handed;
    }

    /// <summary>Single-word arguments handed to a helper parameter typed as a pointer (<c>T*</c>).</summary>
    internal static HashSet<int> PointerArgs(FrameProgram program, FrameFunction function)
    {
        HashSet<int> pointers = [];
        IReadOnlyList<Token> tokens = function.Module.File.Tokens;
        foreach (FoundCall call in function.Item.Calls)
        {
            if ((call.Alias is not null && !function.Module.IsAliasAt(call.Token - 2)) || program.Resolve(function.Module, call.Alias, call.Name) is not { Role: FunctionRole.Helper } named)
                continue;
            (int From, int To)[] args = [.. Split(tokens, call.Token + 1)];
            bool[][] takesPtr = [.. named.Overloads.Select(h => ParamPredicate(h, p => p.Any(t => t.Is("*"))))];
            bool[][] candidates = [.. takesPtr.Where(w => w.Length == args.Length)];
            if (candidates.Length == 0)
                candidates = [.. takesPtr.Where(w => w.Length > args.Length)];
            if (candidates.Length == 0)
                continue;
            for (int i = 0; i < args.Length; i++)
                if (args[i].To - args[i].From == 1 && tokens[args[i].From].IsWord && candidates.All(w => w[i]))
                    pointers.Add(args[i].From);
        }

        return pointers;
    }

    /// <summary>Which of a helper's parameters it writes: those marked <c>inout</c>, <c>out</c> or <c>ref</c>.</summary>
    private static bool[] Writing(FrameFunction helper) =>
        ParamPredicate(helper, p => p.Any(t => t.Is("inout") || t.Is("out") || t.Is("ref")));

    private static bool[] ParamPredicate(FrameFunction helper, Func<IEnumerable<Token>, bool> match)
    {
        IReadOnlyList<Token> tokens = helper.Module.File.Tokens;
        int open = helper.Item.BodyTokens.Start.Value - 2, depth = 0;
        for (; ; open--)
        {
            depth += tokens[open].Is(")") ? 1 : tokens[open].Is("(") ? -1 : 0;
            if (depth == 0)
                break;
        }

        return [.. Split(tokens, open).Select(p => match(tokens.Skip(p.From).Take(p.To - p.From)))];
    }

    /// <summary>What stands between the commas of the parentheses that open at <paramref name="open"/>.</summary>
    private static IEnumerable<(int From, int To)> Split(IReadOnlyList<Token> tokens, int open)
    {
        int close = Closed(tokens, open), from = open + 1;
        for (int k = from; k <= close; k++)
            if (k == close || tokens[k].Is(","))
            {
                yield return (from, k);
                from = k + 1;
            }
            else if (tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{"))
                k = Closed(tokens, k);
    }
}
