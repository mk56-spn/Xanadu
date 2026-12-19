namespace XSlang.Frames;

/// <summary>The fields a component's or event's body declares, read from its text: <c>float time, end;</c>, <c>uint seen[4];</c>. Its methods are passed over.</summary>
internal static class FrameFields
{
    public static IReadOnlyList<SingletonField> Of(FrameProgram program, FrameType type)
    {
        string text = program.Modules.First(m => m.Name == type.Module).File.Text;
        return type.Item switch
        {
            ComponentItem c => In(c.Body.Of(text), c.Line),
            EventItem e => In(e.Body.Of(text), e.Line),
            _ => [],
        };
    }

    private static List<SingletonField> In(string body, int line)
    {
        List<Token> tokens = Lexer.Read(body, "fields", []);
        List<SingletonField> fields = [];
        int from = 0, depth = 0;
        for (int k = 0; k < tokens.Count; k++)
        {
            bool closes = tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}");
            depth += tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{") ? 1 : closes ? -1 : 0;
            if (depth > 0)
                continue;
            if (tokens[k].Is(";"))
                Declared(tokens, from, k, body, line, fields);
            // A method's body ends with no semicolon; an initialiser's brace has one after it.
            else if (!tokens[k].Is("}") || k + 1 < tokens.Count && (tokens[k + 1].Is(";") || tokens[k + 1].Is(",")))
                continue;
            from = k + 1;
        }

        return fields;
    }

    /// <summary>One statement's fields: a type, then names, each with its size and first value.</summary>
    private static void Declared(List<Token> tokens, int from, int to, string body, int line, List<SingletonField> fields)
    {
        int k = from;
        if (k >= to || !tokens[k].IsWord)
            return;
        int typeFrom = k++;
        while (k + 1 < to && tokens[k].Is(".") && tokens[k + 1].IsWord)
            k += 2;
        if (k < to && tokens[k].Is("<"))
            while (k < to && !tokens[k++].Is(">")) { }
        string type = body[tokens[typeFrom].Start..tokens[k - 1].End];
        while (k < to && tokens[k].IsWord)
        {
            string name = tokens[k++].Text, at = "";
            if (k < to && tokens[k].Is("("))
                return;
            if (k < to && tokens[k].Is("["))
            {
                int close = Past(tokens, k, to);
                at = body[tokens[k].End..tokens[close - 1].Start].Trim();
                k = close;
            }

            fields.Add(new SingletonField(type, name, at.Length == 0 ? null : at, null, line));
            while (k < to && !tokens[k].Is(","))
                k = Past(tokens, k, to);
            k++;
        }
    }

    /// <summary>Past one token, or past the whole bracket it opens.</summary>
    private static int Past(List<Token> tokens, int k, int to)
    {
        int depth = 0;
        do
            depth += tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{") ? 1 : tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}") ? -1 : 0;
        while (++k < to && depth > 0);
        return k;
    }
}
