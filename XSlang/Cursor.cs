namespace XSlang;

/// <summary>A place in a file's tokens, and the reads the parser makes from it. Errors carry the file's label and line.</summary>
internal sealed class Cursor(IReadOnlyList<Token> tokens, string label)
{
    public int At;

    public string Label => label;

    public IReadOnlyList<Token> Tokens => tokens;

    public bool Done => At >= tokens.Count;

    /// <summary>The tokens read as XSlang's own words (each <see cref="Accept"/>ed word, and the statements' words): its keywords where they stand.</summary>
    public HashSet<int> Keywords { get; } = [];

    /// <summary>The token <paramref name="ahead"/> places on, or an empty one past the end.</summary>
    public Token Peek(int ahead = 0) => At + ahead < tokens.Count ? tokens[At + ahead] : default;

    public Token Take() => Done ? throw Error("the file ends too soon") : tokens[At++];

    /// <summary>Takes the word or mark <paramref name="text"/> if it is next.</summary>
    public bool Accept(string text)
    {
        if (Done || !tokens[At].Is(text))
            return false;
        if (tokens[At].IsWord)
            Keywords.Add(At);
        At++;
        return true;
    }

    public Token Expect(string text) => Accept(text) ? tokens[At - 1] : throw Error($"expected '{text}'");

    public string Name()
    {
        Token token = Peek();
        if (Done || !token.IsWord)
            throw Error("expected a name");
        At++;
        return token.Text;
    }

    /// <summary>A type as written: a name, dotted names (<c>scene.Part</c>) and generic arguments (<c>Star&lt;6&gt;</c>).</summary>
    public string Type()
    {
        string type = Name();
        while (Peek().Is(".") && Peek(1).IsWord)
        {
            At++;
            type += "." + Name();
        }

        if (Peek().Is("<"))
        {
            int open = At;
            int depth = 0;
            do
            {
                Token token = Take();
                depth += token.Is("<") ? 1 : token.Is(">") ? -1 : 0;
            }
            while (depth > 0);
            type += Text(open, At);
        }

        return type;
    }

    /// <summary>Names split by commas: <c>a, b, c</c>.</summary>
    public List<string> Names()
    {
        List<string> names = [Name()];
        while (Accept(","))
            names.Add(Name());
        return names;
    }

    /// <summary>
    /// The text of an expression: tokens up to (not taking) a <c>,</c> <c>;</c> <c>)</c> <c>]</c> or <c>{</c> at depth 0,
    /// or one of the words in <paramref name="stops"/>.
    /// </summary>
    public string Expression(params ReadOnlySpan<string> stops)
    {
        int from = At, depth = 0;
        while (!Done)
        {
            Token token = Peek();
            if (depth == 0)
            {
                if (token.Kind == TokenKind.Punct && token.Text is "," or ";" or ")" or "]" or "{" or "}")
                    break;
                if (token.IsWord && Contains(stops, token.Text))
                    break;
            }
            if (token.Kind == TokenKind.Punct)
                depth += token.Text is "(" or "[" ? 1 : token.Text is ")" or "]" ? -1 : 0;
            At++;
        }

        if (At == from)
            throw Error("expected a value");
        return Text(from, At);
    }

    private static bool Contains(ReadOnlySpan<string> stops, string word)
    {
        for (int i = 0; i < stops.Length; i++)
        {
            if (stops[i] == word)
                return true;
        }
        return false;
    }

    /// <summary>At a <c>{</c>: past its matching <c>}</c>; the span inside the braces.</summary>
    public Span Block()
    {
        Token open = Expect("{");
        int depth = 1;
        while (depth > 0)
        {
            Token token = Done ? throw new XsError(label, open.Line, "this '{' is never closed") : Take();
            depth += token.Is("{") ? 1 : token.Is("}") ? -1 : 0;
        }

        return new Span(open.End, tokens[At - 1].Start);
    }

    /// <summary>The source text from token <paramref name="from"/> up to token <paramref name="to"/>, as written, spaces collapsed.</summary>
    public string Text(int from, int to)
    {
        int count = to - from;
        if (count <= 0)
            return "";
        if (count == 1)
            return tokens[from].Text;
        var built = new System.Text.StringBuilder(count * 6);
        for (int k = from; k < to; k++)
        {
            if (k > from && tokens[k].Start > tokens[k - 1].End)
                built.Append(' ');
            built.Append(tokens[k].Text);
        }
        return built.ToString();
    }

    public XsError Error(string message) => new(label, Done ? (tokens.Count > 0 ? tokens[^1].Line : 1) : tokens[At].Line, message);

    public XsError Error(Token at, string message) => new(label, at.Line, message);
}
