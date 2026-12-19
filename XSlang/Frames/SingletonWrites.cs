namespace XSlang.Frames;

/// <summary>
/// §5.4: a system that runs over many writes a singleton's whole-number fields only by <c>+=</c>, <c>-=</c>, <c>++</c>,
/// <c>--</c>, <c>f = max(f, v)</c> or <c>f = min(f, v)</c>, which become atomics; <c>f++</c>'s value may be used, but a
/// field updated this way is not otherwise read; any other write from many is an error, and so is any from a look.
/// </summary>
internal static class SingletonWrites
{
    private static readonly string[] Atomic = ["++", "--", "+=", "-="];
    private static readonly string[] OtherWrites = ["=", "*=", "/=", "%=", "&=", "|=", "^="];

    private enum Use { Read, Atomic, Write }

    public static void Check(FrameProgram program, FrameFunction system)
    {
        if (system.Shape is not { Runs: not Runs.Once } shape)
            return;
        foreach (ParamUse use in shape.Params)
            if (use is { Role: ParamRole.Singleton, Param.Name: { } name, Type: { } type })
                Check(program, system, name, FrameSingletons.Fields(program, type), FrameSingletons.IsEntity(type), shape.Runs == Runs.Pixels);
    }

    private static void Check(FrameProgram program, FrameFunction system, string name, IReadOnlyList<SingletonField> fields, bool entity, bool look)
    {
        IReadOnlyList<Token> tokens = system.Module.File.Tokens;
        (int start, int end) = (system.Item.BodyTokens.Start.Value, system.Item.BodyTokens.End.Value);
        HashSet<int> skip = [];
        HashSet<string> updated = [];
        List<(string Field, int Line)> reads = [];
        void Problem(int line, string message) => program.Problem(system.Module, line, $"{system.Name}: {message}");

        for (int k = start; k + 2 < end; k++)
        {
            if (!entity && tokens[k].Is(name) && tokens[k + 1].Is("=") && !(k > start && tokens[k - 1].Is(".")))
                Problem(tokens[k].Line, look ? $"a look only draws: it can't write {name}" : $"it runs over many, so it can't write {name} whole: every thread would");
            if (!tokens[k].Is(name) || !tokens[k + 1].Is(".") || !tokens[k + 2].IsWord || k > start && tokens[k - 1].Is(".") || skip.Contains(k))
                continue;
            string field = tokens[k + 2].Text;
            if (fields.FirstOrDefault(f => f.Name == field) is not { } declared)
                continue;
            int after = PastIndex(tokens, k + 3, end);
            (Use kind, int? inner) = Classify(tokens, k, after, end);
            if (inner is { } innerAt)
                skip.Add(innerAt);
            int line = tokens[k].Line;
            switch (kind)
            {
                case Use.Write or Use.Atomic when look:
                    Problem(line, $"a look only draws: it can't write {name}.{field}");
                    break;
                case Use.Write:
                    Problem(line, $"it runs over many, so it writes {name}.{field} only by +=, -=, ++, -- or '{name}.{field} = max({name}.{field}, v)' (or min), which become atomics (§5.4)");
                    break;
                case Use.Atomic when declared.Type is not ("uint" or "int"):
                    Problem(line, $"{name}.{field} is a {declared.Type}: only whole-number fields update from many threads");
                    break;
                case Use.Atomic:
                    updated.Add(field);
                    break;
                default:
                    reads.Add((field, line));
                    break;
            }
        }

        foreach ((string field, int line) in reads.Where(r => updated.Contains(r.Field)))
            Problem(line, $"it updates {name}.{field} from many threads, so it doesn't otherwise read it; only the value of {name}.{field}++ is its own");
    }

    /// <summary>Past an index after a field (<c>counts[k]</c>): the token after its <c>]</c>, or <paramref name="at"/> without one.</summary>
    private static int PastIndex(IReadOnlyList<Token> tokens, int at, int end)
    {
        if (at >= end || !tokens[at].Is("["))
            return at;
        int depth = 0;
        for (int k = at; k < end; k++)
        {
            depth += tokens[k].Is("[") ? 1 : tokens[k].Is("]") ? -1 : 0;
            if (depth == 0)
                return k + 1;
        }

        return end;
    }

    /// <summary>
    /// What the access from <paramref name="from"/> to <paramref name="after"/> does: an atomic update, another write, or
    /// a read; for <c>f = max(f, v)</c>, the inner <c>f</c>'s first token, which is part of the update, not a read.
    /// </summary>
    private static (Use Kind, int? Inner) Classify(IReadOnlyList<Token> tokens, int from, int after, int end)
    {
        if (from > 0 && (tokens[from - 1].Is("++") || tokens[from - 1].Is("--")))
            return (Use.Atomic, null);
        if (after >= end)
            return (Use.Read, null);
        string op = tokens[after].Text;
        if (tokens[after].Kind == TokenKind.Punct && Array.IndexOf(Atomic, op) >= 0)
            return (Use.Atomic, null);
        if (tokens[after].Kind != TokenKind.Punct || Array.IndexOf(OtherWrites, op) < 0)
            return (Use.Read, null);
        int width = after - from;
        int inner = after + 3;
        bool minMax = op == "=" && after + 2 < end && (tokens[after + 1].Is("max") || tokens[after + 1].Is("min")) && tokens[after + 2].Is("(")
            && inner + width < end && tokens[inner + width].Is(",")
            && Enumerable.Range(0, width).All(i => tokens[inner + i].Text == tokens[from + i].Text);
        return minMax ? (Use.Atomic, inner) : (Use.Write, null);
    }
}
