namespace XSlang.Frames;

/// <summary>
/// A top-level function: <c>[attributes] [public] Return Name(params) { body }</c>. Its parameters are read as a system
/// would write them (§5.1); a function whose parameters a system couldn't take (<c>float a[4]</c>, <c>float x = 1</c>) is
/// still read, as a helper, with no parameters of its own (<see cref="FunctionItem.Params"/> null).
/// </summary>
internal static class FunctionParser
{
    /// <summary>Words that start Slang that isn't a function, even when a name and a <c>(</c> follow.</summary>
    private static readonly string[] NotReturns = ["struct", "enum", "interface", "extension", "import", "typedef", "using", "namespace", "static", "const", "return"];

    private static readonly string[] Modes = ["in", "out", "inout", "ref", "const"];

    /// <summary>Whether a function with a body starts here: past attributes and <c>public</c>, a type, a name, <c>( … )</c> and <c>{</c>.</summary>
    public static bool Ahead(Cursor cursor)
    {
        IReadOnlyList<Token> tokens = cursor.Tokens;
        int k = Attributes.Past(cursor, cursor.At);
        if (k < tokens.Count && tokens[k].Is("public"))
            k++;
        if (k >= tokens.Count || !tokens[k].IsWord || Array.IndexOf(NotReturns, tokens[k].Text) >= 0)
            return false;
        k = PastType(tokens, k);
        if (k + 1 >= tokens.Count || !tokens[k].IsWord || !tokens[k + 1].Is("("))
            return false;
        int depth = 0;
        for (k++; k < tokens.Count; k++)
        {
            depth += tokens[k].Is("(") ? 1 : tokens[k].Is(")") ? -1 : 0;
            if (depth == 0)
                return k + 1 < tokens.Count && tokens[k + 1].Is("{");
        }

        return false;
    }

    /// <summary>Past a type from <paramref name="k"/>: a name, <c>.name</c>s and one <c>&lt;…&gt;</c>.</summary>
    private static int PastType(IReadOnlyList<Token> tokens, int k)
    {
        k++;
        while (k + 1 < tokens.Count && tokens[k].Is(".") && tokens[k + 1].IsWord)
            k += 2;
        if (k < tokens.Count && tokens[k].Is("<"))
        {
            int depth = 0;
            do
            {
                depth += tokens[k].Is("<") ? 1 : tokens[k].Is(">") ? -1 : 0;
                k++;
            }
            while (depth > 0 && k < tokens.Count);
        }

        return k;
    }

    public static FunctionItem Parse(Cursor cursor)
    {
        Token first = cursor.Peek();
        List<XsAttribute> written = Attributes.Read(cursor);
        bool exported = cursor.Accept("public");
        string returns = cursor.Type();
        string name = cursor.Name();
        cursor.Expect("(");
        int open = cursor.At, depth = 1;
        while (depth > 0)
        {
            Token token = cursor.Take();
            depth += token.Is("(") ? 1 : token.Is(")") ? -1 : 0;
        }

        IReadOnlyList<Param>? parameters = Params(cursor.Tokens, open, cursor.At - 1);
        int bodyFrom = cursor.At + 1;
        Span body = cursor.Block();
        var bodyTokens = new Range(bodyFrom, cursor.At - 1);
        ListBody? list = ListParser.Read(cursor.Tokens, bodyTokens, out _);
        List<FoundCall> calls = ListParser.FoundIn(cursor.Tokens, bodyFrom, cursor.At - 1);
        var span = new Span(first.Start, cursor.Tokens[cursor.At - 1].End);
        return new FunctionItem(span, first.Line, returns, name, parameters, body, bodyTokens, list, calls)
        {
            AttributeList = written,
            Exported = exported,
        };
    }

    /// <summary>Tokens <paramref name="from"/> to <paramref name="to"/> split at commas into parameters; null when one isn't a system's kind.</summary>
    private static List<Param>? Params(IReadOnlyList<Token> tokens, int from, int to)
    {
        List<Param> parameters = [];
        if (from == to || to - from == 1 && tokens[from].Is("void"))
            return parameters;
        int start = from, depth = 0;
        for (int k = from; k <= to; k++)
        {
            if (k < to)
                depth += tokens[k].Is("(") || tokens[k].Is("<") || tokens[k].Is("[") ? 1 : tokens[k].Is(")") || tokens[k].Is(">") || tokens[k].Is("]") ? -1 : 0;
            if (k < to && (depth > 0 || !tokens[k].Is(",")))
                continue;
            if (Param(tokens, start, k) is not { } parameter)
                return null;
            parameters.Add(parameter);
            start = k + 1;
        }

        return parameters;
    }

    /// <summary><c>[[Changed]] [!] [in|ref|inout|out|const] Type [[]] [name]</c>, or null for anything else.</summary>
    private static Param? Param(IReadOnlyList<Token> tokens, int from, int to)
    {
        if (from >= to)
            return null;
        int k = from;
        bool changed = k + 2 < to && tokens[k].Is("[") && tokens[k + 1].Is("Changed") && tokens[k + 2].Is("]");
        if (changed)
            k += 3;
        if (k >= to)
            return null;
        bool not = tokens[k].Is("!");
        if (not)
            k++;
        ParamMode mode = ParamMode.Plain;
        while (k < to && tokens[k].IsWord && Array.IndexOf(Modes, tokens[k].Text) >= 0)
        {
            mode = tokens[k].Text switch
            {
                "in" => ParamMode.In,
                "ref" or "inout" => ParamMode.Ref,
                "out" => ParamMode.Out,
                _ => mode,
            };
            k++;
        }

        if (k >= to || !tokens[k].IsWord)
            return null;
        int typeFrom = k;
        k = Math.Min(PastType(tokens, k), to);
        string type = string.Concat(tokens.Skip(typeFrom).Take(k - typeFrom).Select(t => t.Text));
        bool array = k + 1 < to && tokens[k].Is("[") && tokens[k + 1].Is("]");
        if (array)
            k += 2;
        string? name = null;
        if (k < to && tokens[k].IsWord)
            name = tokens[k++].Text;
        if (k != to)
            return null;
        return new Param(mode, type, name, array, not, tokens[from].Line) { Changed = changed };
    }
}
