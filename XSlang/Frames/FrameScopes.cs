namespace XSlang.Frames;

/// <summary>
/// The names one top-level item keeps to itself: its parameters and local variables, a type's fields and methods, an
/// enum's cases. Such a name in the item means what the item says, whatever a module declares under it.
/// </summary>
internal sealed class FrameScopes
{
    /// <summary>Words a name may follow without being declared by them.</summary>
    private static readonly HashSet<string> NotTypes =
    [
        "return", "else", "do", "case", "in", "out", "inout", "ref", "const", "static", "public", "precise", "groupshared", "by", "new", "is", "as", "discard",
    ];

    private readonly IReadOnlyList<Token> _tokens;
    private readonly HashSet<string> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _methods = new(StringComparer.Ordinal);
    private readonly HashSet<int> _own = [];

    /// <param name="from">The item's first token; <paramref name="to"/> is past its last.</param>
    public FrameScopes(IReadOnlyList<Token> tokens, Item item, XsFile file, int from, int to)
    {
        _tokens = tokens;
        HashSet<string> own = [.. Names(item, file)];
        bool cases = item is SlangItem slang && FrameTypes.SlangKind(slang, file.Text) == TypeKind.Enum;
        bool inside = false;
        for (int k = from; k < to; k++)
        {
            inside |= tokens[k].Is("{");
            if (!tokens[k].IsWord || k + 1 >= tokens.Count)
                continue;
            string name = tokens[k].Text;
            if (!inside && own.Remove(name))
                _own.Add(k);
            else if (cases && inside && (tokens[k - 1].Is("{") || tokens[k - 1].Is(",")))
                _values.Add(name);
            else if (item is not FunctionItem && inside && Typed(k) && tokens[k + 1].Is("("))
                _methods.Add(name);
            else if (Typed(k) && Ends(tokens[k + 1]) || inside && tokens[k - 1].Is(",") && Ends(tokens[k + 1]) && FrameCommands.Declared(tokens, k) is { } type && !NotTypes.Contains(type))
                _values.Add(name);
        }
    }

    /// <summary>Whether the word at <paramref name="k"/> is the item's own: a variable, which no <c>(</c> follows, or a method.</summary>
    public bool Local(int k) => !_own.Contains(k)
        && (_methods.Contains(_tokens[k].Text) || _values.Contains(_tokens[k].Text) && !_tokens[k + 1].Is("("));

    /// <summary>Whether what stands before the word at <paramref name="k"/> is a type: a word, <c>T&lt;…&gt;</c>, <c>T[]</c>, or a pointer that starts a statement.</summary>
    private bool Typed(int k)
    {
        if (k == 0)
            return false;
        Token before = _tokens[k - 1];
        if (before.IsWord)
            return !NotTypes.Contains(before.Text);
        if (before.Is("]"))
            return k > 2 && _tokens[k - 2].Is("[") && _tokens[k - 3].IsWord;
        if (before.Is("*"))
            return k > 2 && _tokens[k - 2].IsWord && (_tokens[k - 3].Is(";") || _tokens[k - 3].Is("{") || _tokens[k - 3].Is("}"));
        if (!before.Is(">"))
            return false;
        int open = k - 2;
        while (open > 0 && (_tokens[open].IsWord || _tokens[open].Is(",") || _tokens[open].Kind == TokenKind.Number))
            open--;
        return open > 0 && _tokens[open].Is("<") && _tokens[open - 1].IsWord;
    }

    private static bool Ends(Token after) => after.Is(";") || after.Is("=") || after.Is(",") || after.Is(")") || after.Is("[") || after.Is(":");

    /// <summary>The names an item declares for its module: one, or each of <c>const uint A = 0u, B = 1u;</c>.</summary>
    public static IEnumerable<string> Names(Item item, XsFile file)
    {
        string? name = item switch
        {
            FunctionItem f => f.Name,
            Declaration d => d.Name,
            UniformItem u => u.Name,
            SoundItem s => s.Name,
            SceneItem s => s.Name,
            StringItem s => s.Name,
            SlangItem s => s.Name,
            DeliveryItem d => d.Name,
            RequestItem r => r.Name,
            _ => FrameTypes.Name(item, file.Text),
        };
        if (name is null)
            yield break;
        yield return name;
        if (item is not SlangItem || FrameTypes.SlangKind((SlangItem)item, file.Text) is not null)
            yield break;
        Token[] tokens = [.. file.Tokens.SkipWhile(t => t.Start < item.At.Start).TakeWhile(t => t.End <= item.At.End)];
        int depth = 0;
        for (int k = 0; k + 1 < tokens.Length; k++)
        {
            depth += tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{") ? 1 : tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}") ? -1 : 0;
            if (depth == 0 && tokens[k].Is(",") && tokens[k + 1].IsWord)
                yield return tokens[k + 1].Text;
        }
    }
}
