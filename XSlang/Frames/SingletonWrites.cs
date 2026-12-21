namespace XSlang.Frames;

/// <summary>
/// §5.4: a system that runs over many writes a singleton's fields only by plain assignment (without reading the same field)
/// or, for whole-number fields, by <c>+=</c>, <c>-=</c>, <c>++</c>, <c>--</c>, <c>&amp;=</c>, <c>|=</c>, <c>^=</c>,
/// <c>f = max(f, v)</c> or <c>f = min(f, v)</c>, which become atomics; <c>f++</c>'s value may be used, but a field updated
/// this way is not otherwise read or assigned. A look writes no singleton. What a helper does counts as its callers', however deep.
/// </summary>
internal static class SingletonWrites
{
    private static readonly string[] Atomic = ["++", "--", "+=", "-=", "&=", "|=", "^="];
    private static readonly string[] OtherWrites = ["=", "*=", "/=", "%=", "<<=", ">>="];

    private enum Use { Read, Set, Atomic, Write }

    /// <param name="Key">Null for the singleton whole; <c>field</c> for a field singleton; <c>Comp</c> or <c>Comp.field</c> for an entity singleton.</param>
    private sealed record Access(FrameFunction Code, FrameType Type, string? Key, SingletonField? Field, string Written, Use Kind, int Line);

    /// <summary>The first singleton a function itself writes, as <c>Play.combo</c>; null when it only reads them.</summary>
    public static string? Written(FrameProgram program, FrameFunction function) => In(program, function).FirstOrDefault(a => a.Kind != Use.Read)?.Written;

    /// <summary>Every singleton read or write performed by <paramref name="function"/> itself.</summary>
    public static IEnumerable<(FrameType Type, string? Key, bool Write, string Written)> Accesses(FrameProgram program, FrameFunction function) =>
        In(program, function).Select(a => (a.Type, a.Key, a.Kind != Use.Read, a.Written));

    private static bool Conflicts(string? a, string? b) =>
        a is null || b is null || a == b || a.StartsWith(b + ".", StringComparison.Ordinal) || b.StartsWith(a + ".", StringComparison.Ordinal);

    public static void Check(FrameProgram program, FrameFunction system)
    {
        if (system.Shape is not { Runs: not Runs.Once } shape)
            return;
        bool look = system.Draws;
        HashSet<(FrameType Type, string Key)> atomics = [], sets = [];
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
                        Problem(a.Line, code == system ? $"{system.Noun} only draws: it can't write {a.Written}" : $"{(system.Role == FunctionRole.Look ? "look" : "geometry")} {system.Name} calls it and only draws: it can't write {a.Written}");
                        break;
                    case Use.Write when a.Key is null:
                        Problem(a.Line, $"{runs}, so it can't write {a.Written} whole: every thread would");
                        break;
                    case Use.Write:
                        Problem(a.Line, $"{runs}, so it can't update {a.Written} that way: use =, +=, -=, ++, --, &=, |=, ^=, max or min (§5.4)");
                        break;
                    case Use.Atomic when a.Field!.Type is not ("uint" or "int"):
                        Problem(a.Line, $"{a.Written} is a {a.Field.Type}: only whole-number fields update atomically from many threads");
                        break;
                    case Use.Atomic:
                        atomics.Add((a.Type, a.Key!));
                        break;
                    case Use.Set:
                        sets.Add((a.Type, a.Key!));
                        break;
                }
        }

        foreach ((FrameType type, string key) in sets)
            if (atomics.Any(u => u.Type == type && Conflicts(u.Key, key)))
                program.Problem(system.Module, system.Item.Line, $"{system.Name}: updates {type.Name}.{key} both by assignment and atomically from many threads");

        foreach (Access read in reads)
        {
            bool atomic = atomics.Any(u => u.Type == read.Type && Conflicts(u.Key, read.Key));
            bool assigned = sets.Any(u => u.Type == read.Type && Conflicts(u.Key, read.Key));
            if (atomic)
                program.Problem(read.Code.Module, read.Line, $"{read.Code.Name}: {(read.Code == system ? "it" : system.Name)} updates {read.Written} from many threads, so it doesn't otherwise read it; only the value of {read.Written}++ is its own");
            else if (assigned)
                program.Problem(read.Code.Module, read.Line, $"{read.Code.Name}: {(read.Code == system ? "it" : system.Name)} writes {read.Written} from many threads, so it doesn't also read it; use +=, -=, ++, --, &=, |=, ^=, max or min to update it from its old value");
        }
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
                if (!entity)
                    yield return new Access(code, use.Type, null, null, use.Type.Name, tokens[use.At + 1].Is("=") ? Use.Write : Use.Read, line);
                continue;
            }

            string member = tokens[use.At + 2].Text;
            handed ??= ReadOnlyWrites.Handed(program, code);
            if (entity && FrameSingletons.Part(program, use.Type, member) is { } part)
            {
                if (use.At + 4 < end && tokens[use.At + 3].Is("."))
                {
                    if (FrameFields.Of(program, part).FirstOrDefault(f => f.Name == tokens[use.At + 4].Text) is not { } compField)
                        continue;
                    int after = PastIndex(tokens, use.At + 5, end);
                    (Use kind, int? inner) = FieldUse(tokens, use.From, after, end, handed);
                    if (inner is { } at)
                        skip.Add(at);
                    yield return new Access(code, use.Type, $"{part.Name}.{compField.Name}", compField, $"{use.Type.Name}.{member}.{compField.Name}", kind, line);
                }
                else
                {
                    int after = use.At + 3;
                    Use kind = handed.Contains(use.From) ? Use.Write
                        : after < end && tokens[after].Is("=") ? Use.Set
                        : ReadOnlyWrites.Written(tokens, use.From) ? Use.Write : Use.Read;
                    yield return new Access(code, use.Type, part.Name, null, $"{use.Type.Name}.{member}", kind, line);
                }
                continue;
            }

            FrameType? holder = entity ? FrameSingletons.HolderOf(program, use.Type, member) : null;
            SingletonField? field = entity
                ? holder is null ? null : FrameFields.Of(program, holder).FirstOrDefault(f => f.Name == member)
                : FrameSingletons.Fields(program, use.Type).FirstOrDefault(f => f.Name == member);
            if (field is null)
                continue;
            string key = holder is null ? field.Name : $"{holder.Name}.{field.Name}";
            int afterField = PastIndex(tokens, use.At + 3, end);
            (Use fieldKind, int? fieldInner) = FieldUse(tokens, use.From, afterField, end, handed);
            if (fieldInner is { } innerAt)
                skip.Add(innerAt);
            yield return new Access(code, use.Type, key, field, $"{use.Type.Name}.{member}", fieldKind, line);
        }
    }

    private static (Use Kind, int? Inner) FieldUse(IReadOnlyList<Token> tokens, int from, int after, int end, HashSet<int> handed)
    {
        if (handed.Contains(from))
            return (Use.Write, null);
        if (after < end && tokens[after].Is("."))
        {
            if (!ReadOnlyWrites.Written(tokens, from))
                return (Use.Read, null);
            int opAt = after;
            while (opAt + 1 < end)
            {
                if (tokens[opAt].Is(".")) opAt += 2;
                else if (tokens[opAt].Is("[")) opAt = PastIndex(tokens, opAt, end);
                else break;
            }
            return opAt < end && tokens[opAt].Is("=") ? (Use.Set, null) : (Use.Write, null);
        }
        return Classify(tokens, from, after, end);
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
    /// What the access from <paramref name="from"/> to <paramref name="after"/> does: an atomic update, a plain assignment,
    /// another write, or a read; for <c>f = max(f, v)</c>, the inner <c>f</c>'s first token, which is part of the update, not a read.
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
        return IsMinMax(tokens, from, after, end) ? (Use.Atomic, after + 3) : op == "=" ? (Use.Set, null) : (Use.Write, null);
    }

    /// <summary>
    /// Whether the tokens from <paramref name="from"/> are <c>f = max(f, v)</c> or <c>f = min(f, v)</c>, its <c>=</c> at
    /// <paramref name="after"/>: an update of f. <c>f = max(a, b)</c> is a plain assignment.
    /// </summary>
    public static bool IsMinMax(IReadOnlyList<Token> tokens, int from, int after, int end)
    {
        int width = after - from, inner = after + 3;
        return tokens[after].Is("=") && inner + width < end && (tokens[after + 1].Is("max") || tokens[after + 1].Is("min")) && tokens[after + 2].Is("(")
            && tokens[inner + width].Is(",") && Enumerable.Range(0, width).All(i => tokens[inner + i].Text == tokens[from + i].Text);
    }
}
