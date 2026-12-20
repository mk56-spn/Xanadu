namespace XSlang.Frames;

/// <summary>
/// §5.4: a system that runs over many writes a singleton's whole-number fields only by <c>+=</c>, <c>-=</c>, <c>++</c>,
/// <c>--</c>, <c>f = max(f, v)</c> or <c>f = min(f, v)</c>, which become atomics; <c>f++</c>'s value may be used, but a
/// field updated this way is not otherwise read; any other write from many is an error, and so is any from a look. What a
/// helper does counts as its callers', however deep.
/// </summary>
internal static class SingletonWrites
{
    private static readonly string[] Atomic = ["++", "--", "+=", "-="];
    private static readonly string[] OtherWrites = ["=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>="];

    private enum Use { Read, Atomic, Write }

    /// <param name="Field">Null for the singleton whole.</param>
    private sealed record Access(FrameFunction Code, FrameType Type, SingletonField? Field, Use Kind, int Line)
    {
        public string Written => Field is null ? Type.Name : $"{Type.Name}.{Field.Name}";
    }

    /// <summary>The first singleton a function itself writes, as <c>Play.combo</c>; null when it only reads them.</summary>
    public static string? Written(FrameProgram program, FrameFunction function) => In(program, function).FirstOrDefault(a => a.Kind != Use.Read)?.Written;

    public static void Check(FrameProgram program, FrameFunction system)
    {
        if (system.Shape is not { Runs: not Runs.Once } shape)
            return;
        bool look = shape.Runs == Runs.Pixels;
        HashSet<(FrameType, string)> updated = [];
        List<Access> reads = [];
        foreach (FrameFunction code in FrameHelpers.Of(program, system).Prepend(system))
        {
            code.Many |= !look;
            string runs = code == system ? "it runs over many" : $"{system.Name} calls it over many";
            void Problem(int line, string message) => program.Problem(code.Module, line, $"{code.Name}: {message}");
            foreach (Access a in In(program, code))
                switch (a.Kind)
                {
                    case Use.Read:
                        reads.Add(a);
                        break;
                    case var _ when look:
                        Problem(a.Line, code == system ? $"a look only draws: it can't write {a.Written}" : $"look {system.Name} calls it and only draws: it can't write {a.Written}");
                        break;
                    case Use.Write when a.Field is null:
                        Problem(a.Line, $"{runs}, so it can't write {a.Written} whole: every thread would");
                        break;
                    case Use.Write:
                        Problem(a.Line, $"{runs}, so it writes {a.Written} only by +=, -=, ++, -- or '{a.Written} = max({a.Written}, v)' (or min), which become atomics (§5.4)");
                        break;
                    case Use.Atomic when a.Field!.Type is not ("uint" or "int"):
                        Problem(a.Line, $"{a.Written} is a {a.Field.Type}: only whole-number fields update from many threads");
                        break;
                    default:
                        updated.Add((a.Type, a.Field!.Name));
                        break;
                }
        }

        foreach (Access read in reads.Where(r => updated.Any(u => u.Item1 == r.Type && (r.Field is null || u.Item2 == r.Field.Name))))
            program.Problem(read.Code.Module, read.Line, $"{read.Code.Name}: {(read.Code == system ? "it" : system.Name)} updates {read.Written} from many threads, so it doesn't otherwise read it; only the value of {read.Written}++ is its own");
    }

    /// <summary>What a function's own code does with each singleton it names.</summary>
    private static IEnumerable<Access> In(FrameProgram program, FrameFunction code)
    {
        IReadOnlyList<Token> tokens = code.Module.File.Tokens;
        int end = code.Item.BodyTokens.End.Value;
        HashSet<int> skip = [];
        HashSet<int>? handed = null;
        foreach (SingletonUse use in code.Singletons)
        {
            if (use.First || skip.Contains(use.From))
                continue;
            int line = tokens[use.At].Line;
            bool entity = FrameSingletons.IsEntity(use.Type);
            if (!tokens[use.At + 1].Is("."))
            {
                // An entity's name alone is its handle; FrameSingletons.Check refuses a write to it.
                if (!entity)
                    yield return new Access(code, use.Type, null, tokens[use.At + 1].Is("=") ? Use.Write : Use.Read, line);
                continue;
            }

            if (FrameSingletons.Fields(program, use.Type).FirstOrDefault(f => f.Name == tokens[use.At + 2].Text) is not { } field)
                continue;
            int after = PastIndex(tokens, use.At + 3, end);
            handed ??= ReadOnlyWrites.Handed(program, code);
            (Use kind, int? inner) = handed.Contains(use.From) ? (Use.Write, null)
                // A part of the field: a swizzle, a struct's field.
                : after < end && tokens[after].Is(".") ? (ReadOnlyWrites.Written(tokens, use.From) ? Use.Write : Use.Read, null)
                : Classify(tokens, use.From, after, end);
            if (inner is { } at)
                skip.Add(at);
            yield return new Access(code, use.Type, field, kind, line);
        }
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
