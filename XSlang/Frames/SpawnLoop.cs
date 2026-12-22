namespace XSlang.Frames;

/// <summary>
/// A one-thread system that is a loop of spawns, <c>for (uint i = 0; i &lt; N; i++) { … cmd.Spawn(…); }</c>, run as a thread a
/// round (Docs/xslang/frame-lists.md §5.5). Only when no round can tell: each writes nothing but its own variables and
/// spawns the same number of entities. A step before it takes all the ids at once, so every entity has the id the loop
/// would have given it, and commands already land in thread order. Any other loop stays one thread's.
/// </summary>
/// <param name="For">The token of its <c>for</c>; what stands before is worked out by every thread.</param>
/// <param name="From">The first token of a round's code.</param>
/// <param name="To">Past the last token of a round's code.</param>
/// <param name="Count">How many rounds, as written.</param>
/// <param name="Spawns">The entities each round makes.</param>
internal sealed record SpawnLoop(int For, int From, int To, string CounterType, string Counter, string Count, int Spawns)
{
    /// <summary>The thread's number in generated code.</summary>
    public const string Thread = "_spineRoundNumber";

    /// <summary>The buffer the step before keeps the ids it took in.</summary>
    public const string Ids = "_spineTakenIds";

    private static readonly string[] Writes = ["=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>="];
    private static readonly string[] Jumps = ["return", "break", "continue", "discard"];

    /// <summary>Built-in functions that write an argument.</summary>
    private static readonly string[] Writing = ["sincos", "modf", "frexp"];

    /// <summary>The loop a system is, or null when it isn't one whose rounds are sure to be apart.</summary>
    public static SpawnLoop? Of(FrameProgram program, FrameFunction system)
    {
        FunctionItem item = system.Item;
        if (system.Commands.Count == 0 || item.Return != "void" || item.Params is not { Count: 0 } || item.AttributeList.Any()
            || system.Shape is not { Runs: Runs.Once } || Read(system) is not { } loop)
            return null;
        IReadOnlyList<Token> tokens = system.Module.File.Tokens;
        if (!Counted(system.Module, loop.Count) || !SpawnsAlike(system, loop) || SingletonWrites.Written(program, system) is not null)
            return null;
        HashSet<string> before = Declared(tokens, item.BodyTokens.Start.Value, loop.For);
        if (!KeepsToItself(program, system, item.BodyTokens.Start.Value, loop.For, []) || !KeepsToItself(program, system, loop.From, loop.To, [.. before, loop.Counter]))
            return null;
        return FrameHelpers.Of(program, system).All(h => h.Commands.Count == 0 && SingletonWrites.Written(program, h) is null
            && KeepsToItself(program, h, h.Item.BodyTokens.Start.Value, h.Item.BodyTokens.End.Value, [], helper: true)) ? loop : null;
    }

    /// <summary>A thread for each round.</summary>
    public Domain Domain(FrameProgram program, FrameFunction system) => new IndexDomain(Thread, FrameConditionText.Count(program, system, Count), null);

    /// <summary>The step before's code: it takes every id the loop gives, when <paramref name="open"/> says the call runs.</summary>
    public string Taking(FrameProgram program, FrameFunction system, string? open) =>
        $" {(open is null ? "" : $"if ({open}) ")}{Ids}[0u] = _spineTakeIds(uint({FrameConditionText.Count(program, system, Count)}) * {Spawns}u);";

    /// <summary>The body as a thread's: what stands before the loop, then the round its number is. Every line stays where it was.</summary>
    public string Body(FrameProgram program, FrameFunction system, Action<FrameType, FrameType?, SingletonField, string> atomic)
    {
        (IReadOnlyList<Token> tokens, FunctionItem item) = (system.Module.File.Tokens, system.Item);
        var rewrite = new CallBodyRewrite(program, system, null, atomic);
        string before = rewrite.Text(item.BodyTokens.Start.Value, For, item.Body.Start, tokens[For].Start);
        string lines = new('\n', tokens[From].Line - tokens[For].Line);
        return $"{before}{lines}{{ const {CounterType} {Counter} = {CounterType}({Thread}); _spineIdsFrom({Ids}[0u], {Thread} * {Spawns}u); "
            + rewrite.Text(From, To, tokens[From].Start, tokens[To - 1].End) + " }";
    }

    /// <summary>The loop a body ends in: from 0, below a count, one at a time.</summary>
    private static SpawnLoop? Read(FrameFunction system)
    {
        IReadOnlyList<Token> tokens = system.Module.File.Tokens;
        (int at, int end) = (system.Item.BodyTokens.Start.Value, system.Item.BodyTokens.End.Value);
        int depth = 0;
        for (; at < end && !(depth == 0 && tokens[at].Is("for")); at++)
            depth += Depth(tokens[at]);
        if (at + 12 >= end || !tokens[at + 1].Is("(") || !(tokens[at + 2].Is("uint") || tokens[at + 2].Is("int")) || !tokens[at + 3].IsWord
            || !tokens[at + 4].Is("=") || tokens[at + 5].Text is not ("0" or "0u") || !tokens[at + 6].Is(";")
            || !tokens[at + 7].Is(tokens[at + 3].Text) || !tokens[at + 8].Is("<"))
            return null;
        string counter = tokens[at + 3].Text;
        int stop = at + 9;
        while (stop < end && !tokens[stop].Is(";"))
            stop++;
        if (stop + 4 >= end || stop == at + 9 || !tokens[stop + 3].Is(")")
            || !(tokens[stop + 1].Is(counter) && tokens[stop + 2].Is("++") || tokens[stop + 1].Is("++") && tokens[stop + 2].Is(counter)))
            return null;
        int from = stop + 4, to = end;
        if (tokens[from].Is("{"))
        {
            to = Closed(tokens, from++);
            if (to != end - 1)
                return null;
        }
        else if (Enumerable.Range(from, end - from).Any(k => tokens[k].Is(";") && k != end - 1))
            return null;

        string count = system.Module.File.Text[tokens[at + 9].Start..tokens[stop - 1].End];
        return from < to ? new SpawnLoop(at, from, to, tokens[at + 2].Text, counter, count, system.Commands.Count(c => c.Verb is "Spawn" or "SpawnChild")) : null;
    }

    /// <summary>Whether a count is whole numbers and its module's own constants, added and multiplied: the same before the frame as in it.</summary>
    private static bool Counted(FrameModule module, string count)
    {
        List<Token> written = Lexer.Read(count, module.File.Label, []);
        return written.All(t => t.Text is "" or "+" or "*" or "(" or ")" || Whole(t) || t.IsWord && Constant(module, t.Text));
    }

    private static bool Whole(Token token) => uint.TryParse(token.Text.TrimEnd('u', 'U'), out _);

    /// <summary>Whether the module has <c>const uint name = …</c>, or an <c>int</c> that is plainly a whole number.</summary>
    private static bool Constant(FrameModule module, string name)
    {
        IReadOnlyList<Token> tokens = module.File.Tokens;
        for (int k = 0, depth = 0; k + 5 < tokens.Count; k++)
        {
            depth += Depth(tokens[k]);
            if (depth == 0 && tokens[k].Is("const") && tokens[k + 2].Is(name) && tokens[k + 3].Is("="))
                return tokens[k + 1].Is("uint") || tokens[k + 1].Is("int") && Whole(tokens[k + 4]) && tokens[k + 5].Is(";");
        }

        return false;
    }

    /// <summary>
    /// Whether every round gives the same commands, all of them spawns: each a statement of the round itself, under no
    /// condition. A child's parent is one the round made, so no two rounds add to the same parent.
    /// </summary>
    private static bool SpawnsAlike(FrameFunction system, SpawnLoop loop)
    {
        IReadOnlyList<Token> tokens = system.Module.File.Tokens;
        HashSet<string> made = [];
        foreach (FrameCommand command in system.Commands)
        {
            if (command.At < loop.From || command.At >= loop.To || command.Verb is not ("Spawn" or "SpawnChild"))
                return false;
            if (command.Verb == "SpawnChild" && !(command.Arguments is [{ Open: null, Type: { } parent }, ..] && made.Contains(parent)))
                return false;
            int first = command.At;
            if (tokens[first - 1].Is("="))
            {
                // Its own new variable: one that is written again could name another round's entity.
                if (!tokens[first - 3].Is("Entity"))
                    return false;
                made.Add(tokens[first - 2].Text);
                first -= 3;
            }

            bool starts = first == loop.From || tokens[first - 1].Is(";") || tokens[first - 1].Is("}");
            if (!starts || Enumerable.Range(loop.From, first - loop.From).Sum(k => Depth(tokens[k])) != 0)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Whether tokens <paramref name="from"/> up to <paramref name="to"/> write only variables declared among them (a helper's,
    /// its parameters too), and leave by no jump. What can't be told apart from a write counts as one.
    /// </summary>
    /// <param name="outer">Variables from outside them.</param>
    private static bool KeepsToItself(FrameProgram program, FrameFunction code, int from, int to, HashSet<string> outer, bool helper = false)
    {
        IReadOnlyList<Token> tokens = code.Module.File.Tokens;
        HashSet<string> own = Declared(tokens, from, to);
        if (own.Overlaps(outer))
            return false;
        if (helper)
            own.UnionWith((code.Item.Params ?? []).Select(p => p.Name).OfType<string>().Concat(Parameters(tokens, from)));
        bool Own(int k) => tokens[k].IsWord && own.Contains(tokens[k].Text) && !tokens[k - 1].Is(".");
        if (ReadOnlyWrites.Handed(program, code).Any(k => k >= from && k < to && !Own(k)))
            return false;
        for (int k = from; k < to; k++)
        {
            Token token = tokens[k];
            if (token.Is("->") || token.Is("*") && !(tokens[k - 1].IsWord || tokens[k - 1].Is(")") || tokens[k - 1].Is("]") || char.IsAsciiDigit(tokens[k - 1].Text[0])))
                return false;
            if (Array.IndexOf(Writes, token.Text) >= 0 && token.Kind == TokenKind.Punct && !Own(Root(tokens, k - 1)))
                return false;
            if ((token.Is("++") || token.Is("--")) && !Own(tokens[k - 1].IsWord || tokens[k - 1].Is("]") ? Root(tokens, k - 1) : k + 1))
                return false;
            if (!token.IsWord)
                continue;
            if (!helper && Array.IndexOf(Jumps, token.Text) >= 0 || token.Text is "entityCount" or "frameArena" or "static" or "groupshared"
                || token.Text.StartsWith("Interlocked", StringComparison.Ordinal) || token.Text.StartsWith("_spine", StringComparison.Ordinal))
                return false;
            if (Array.IndexOf(Writing, token.Text) >= 0 && Enumerable.Range(k + 1, Closed(tokens, k + 1) - k).Any(a => outer.Contains(tokens[a].Text)))
                return false;
            // A method may write what it is called on.
            if (tokens[k + 1].Is("(") && tokens[k - 1].Is(".") && !Own(Root(tokens, k)) && !tokens[k - 2].Is("cmd") && !code.Module.IsAliasAt(k - 2))
                return false;
        }

        return true;
    }

    /// <summary>The first token of <c>name.member[index]</c>, from its last.</summary>
    private static int Root(IReadOnlyList<Token> tokens, int k)
    {
        while (true)
        {
            if (tokens[k].Is("]"))
            {
                for (int depth = 0; ; k--)
                {
                    depth += tokens[k].Is("]") ? 1 : tokens[k].Is("[") ? -1 : 0;
                    if (depth == 0)
                        break;
                }

                k--;
            }
            else if (tokens[k].IsWord && tokens[k - 1].Is("."))
                k -= 2;
            else
                return k;
        }
    }

    private static HashSet<string> Declared(IReadOnlyList<Token> tokens, int from, int to) =>
        [.. Enumerable.Range(from, to - from).Where(k => tokens[k].IsWord && !tokens[k - 1].Is(".") && FrameCommands.Declared(tokens, k) is not (null or "return" or "else" or "do")).Select(k => tokens[k].Text)];

    /// <summary>The words of a helper's parameters: those a system can't take aren't read as <see cref="FunctionItem.Params"/>.</summary>
    private static IEnumerable<string> Parameters(IReadOnlyList<Token> tokens, int body)
    {
        for (int k = body - 3, depth = 1; k > 0; k--)
        {
            depth += tokens[k].Is(")") ? 1 : tokens[k].Is("(") ? -1 : 0;
            if (depth == 0)
                break;
            if (tokens[k].IsWord && (tokens[k + 1].Is(",") || tokens[k + 1].Is(")") || tokens[k + 1].Is("[") || tokens[k + 1].Is("=")))
                yield return tokens[k].Text;
        }
    }

    private static int Depth(Token token) =>
        token.Is("(") || token.Is("[") || token.Is("{") ? 1 : token.Is(")") || token.Is("]") || token.Is("}") ? -1 : 0;

    /// <summary>Where the bracket that opens at <paramref name="open"/> closes.</summary>
    private static int Closed(IReadOnlyList<Token> tokens, int open)
    {
        for (int k = open, depth = 0; k < tokens.Count; k++)
            if ((depth += Depth(tokens[k])) == 0)
                return k;
        return tokens.Count - 1;
    }
}
