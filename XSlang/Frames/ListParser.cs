namespace XSlang.Frames;

/// <summary>
/// Reads a function's body as a list (§5.2): only calls, <c>if</c>/<c>else</c>, <c>switch</c>, <c>for</c> with a literal
/// limit, blocks and empty statements. Anything else makes it not a list, and <see cref="Fault"/> says where.
/// </summary>
internal sealed class ListParser(IReadOnlyList<Token> tokens, int from, int to)
{
    private readonly int _from = from;
    private int _at = from;

    /// <summary>The first token a list can't hold, and why; null while the body reads as a list.</summary>
    public (int Line, string Why)? Fault { get; private set; }

    /// <summary>The body as a list, or null with <see cref="Fault"/> set.</summary>
    public static ListBody? Read(IReadOnlyList<Token> tokens, Range body, out (int Line, string Why)? fault)
    {
        var parser = new ListParser(tokens, body.Start.Value, body.End.Value);
        List<ListStatement> statements = [];
        while (parser._at < parser.End && parser.Fault is null)
        {
            if (parser.Statement() is { } statement)
                statements.Add(statement);
        }

        fault = parser.Fault;
        return fault is null ? new ListBody(statements) : null;
    }

    private int End => to;

    private Token Peek(int ahead = 0) => _at + ahead < to ? tokens[_at + ahead] : default;

    private bool Is(string text, int ahead = 0) => _at + ahead < to && tokens[_at + ahead].Is(text);

    private bool Accept(string text)
    {
        if (!Is(text))
            return false;
        _at++;
        return true;
    }

    private bool Expect(string text, string why)
    {
        if (Accept(text))
            return true;
        Fail(why);
        return false;
    }

    private ListStatement? Fail(string why) => Fail<ListStatement>(why);

    private T? Fail<T>(string why) where T : class
    {
        Fault ??= (_at < to ? tokens[_at].Line : to > _from ? tokens[to - 1].Line : 0, why);
        return null;
    }

    private ListStatement? Statement()
    {
        Token first = Peek();
        if (Accept(";"))
            return new BlockStatement([], first.Line);
        if (Is("{"))
            return Block();
        if (Is("if"))
            return If();
        if (Is("switch"))
            return Switch();
        if (Is("for"))
            return For();
        if (Call() is { } call)
            return Expect(";", "a call in a list ends with ';'") ? new CallStatement(call, first.Line) : null;
        return Fail($"'{Statement(first)}' is not a call, an if, a switch or a for");
    }

    /// <summary>The source of the statement starting at <paramref name="first"/>, up to its <c>;</c>, for an error.</summary>
    private string Statement(Token first)
    {
        int k = _at;
        while (k < to && !tokens[k].Is(";") && !tokens[k].Is("{") && k - _at < 12)
            k++;
        return Text(_at, k) + (k < to && tokens[k].Is(";") ? ";" : " …");
    }

    private BlockStatement? Block()
    {
        Token open = Peek();
        _at++;
        List<ListStatement> statements = [];
        while (_at < to && !Is("}") && Fault is null)
        {
            if (Statement() is { } statement)
                statements.Add(statement);
        }

        return Fault is null && Expect("}", "this '{' is never closed") ? new BlockStatement(statements, open.Line) : null;
    }

    private IfStatement? If()
    {
        Token first = Peek();
        _at++;
        if (Parenthesised() is not { } condition)
            return null;
        if (Statement() is not { } then)
            return null;
        ListStatement? otherwise = null;
        if (Accept("else") && (otherwise = Statement()) is null)
            return null;
        return new IfStatement(condition, then, otherwise, first.Line);
    }

    private SwitchStatement? Switch()
    {
        Token first = Peek();
        _at++;
        if (Parenthesised() is not { } value || !Expect("{", "a switch's cases are in '{ }'"))
            return null;
        List<SwitchCase> cases = [];
        while (_at < to && !Is("}") && Fault is null)
        {
            int line = Peek().Line;
            List<string> labels = [];
            bool isDefault = false;
            while (Is("case") || Is("default"))
            {
                if (Accept("default"))
                    isDefault = true;
                else
                {
                    _at++;
                    int start = _at;
                    while (_at < to && !Is(":"))
                        _at++;
                    labels.Add(Text(start, _at));
                }

                if (!Expect(":", "a case ends with ':'"))
                    return null;
            }

            if (labels.Count == 0 && !isDefault)
                return Fail<SwitchStatement>("a switch holds 'case' and 'default' runs");
            List<ListStatement> statements = [];
            while (_at < to && !Is("case") && !Is("default") && !Is("}") && Fault is null)
            {
                if (Accept("break"))
                {
                    if (!Expect(";", "'break' ends with ';'"))
                        return null;
                    if (!Is("case") && !Is("default") && !Is("}"))
                        return Fail<SwitchStatement>("'break' ends its case: nothing follows it");
                    continue;
                }

                if (Statement() is { } statement)
                    statements.Add(statement);
            }

            cases.Add(new SwitchCase(labels, isDefault, statements, line));
        }

        return Fault is null && Expect("}", "this switch's '{' is never closed") ? new SwitchStatement(value, cases, first.Line) : null;
    }

    /// <summary><c>for (uint d = 0; d &lt; 4; d++) body</c>, and nothing looser: the counter counts up by one to a literal.</summary>
    private ForStatement? For()
    {
        Token first = Peek();
        _at++;
        const string shape = "a list's for is 'for (uint d = 0; d < N; d++)'";
        if (!Expect("(", shape) || !Accept("uint") && !Accept("int"))
            return Fail<ForStatement>(shape);
        if (!Peek().IsWord)
            return Fail<ForStatement>(shape);
        string counter = tokens[_at++].Text;
        if (!Expect("=", shape))
            return null;
        string start = Peek().Text;
        _at++;
        if (!Expect(";", shape) || !Is(counter) || !Is("<", 1))
            return Fail<ForStatement>(shape);
        _at += 2;
        Token limit = Peek();
        if (limit.Kind != TokenKind.Number && !limit.IsWord)
            return Fail<ForStatement>("a list's for counts to a literal");
        _at++;
        if (!Expect(";", "a list's for counts to a literal") || !Is(counter) || !Is("++", 1) || !Is(")", 2))
            return Fail<ForStatement>(shape);
        _at += 3;
        return Statement() is { } body ? new ForStatement(counter, start, limit.Text, body, first.Line) : null;
    }

    /// <summary><c>( … )</c>: the text inside and the calls it makes.</summary>
    private Condition? Parenthesised()
    {
        int line = Peek().Line;
        if (!Expect("(", "a condition is written in '( )'"))
            return null;
        int start = _at, depth = 1;
        while (_at < to && depth > 0)
        {
            depth += Is("(") ? 1 : Is(")") ? -1 : 0;
            _at++;
        }

        if (depth > 0)
            return Fail<Condition>("this '(' is never closed");
        int end = _at - 1;
        return new Condition(Text(start, end), CallsIn(tokens, start, end), line);
    }

    /// <summary>A call statement's call: <c>Name(…)</c> or <c>alias.Name(…)</c>, its arguments split at commas.</summary>
    private ListCall? Call()
    {
        Token first = Peek();
        if (!first.IsWord)
            return null;
        string? alias = null;
        int k = _at;
        if (Is(".", 1) && Peek(2).IsWord)
        {
            alias = first.Text;
            k += 2;
        }

        if (k + 1 >= to || !tokens[k + 1].Is("("))
            return null;
        string name = tokens[k].Text;
        _at = k + 2;
        List<string> arguments = [];
        int start = _at, depth = 0;
        while (_at < to)
        {
            if (depth == 0 && (Is(",") || Is(")")))
            {
                if (_at > start)
                    arguments.Add(Text(start, _at));
                if (Accept(")"))
                    return new ListCall(alias, name, arguments, first.Line);
                _at++;
                start = _at;
                continue;
            }

            depth += Is("(") || Is("[") ? 1 : Is(")") || Is("]") ? -1 : 0;
            _at++;
        }

        return Fail<ListCall>("this call's '(' is never closed");
    }

    /// <summary>Tokens <paramref name="start"/> to <paramref name="end"/> as written, spaces collapsed.</summary>
    private string Text(int start, int end)
    {
        var built = new System.Text.StringBuilder();
        for (int k = start; k < end; k++)
        {
            if (k > start && tokens[k].Start > tokens[k - 1].End)
                built.Append(' ');
            built.Append(tokens[k].Text);
        }

        return built.ToString();
    }

    /// <summary>
    /// The calls in tokens <paramref name="start"/> to <paramref name="end"/>: <c>Name(</c>, <c>alias.Name(</c> and
    /// <c>Name&lt;T&gt;(</c>, not a method on a value (<c>v.length()</c> after another dot). Which are systems is the model's.
    /// </summary>
    public static List<ListCall> CallsIn(IReadOnlyList<Token> tokens, int start, int end)
    {
        List<ListCall> calls = [];
        foreach (FoundCall found in FoundIn(tokens, start, end))
            calls.Add(new ListCall(found.Alias, found.Generic is null ? found.Name : $"{found.Name}<{found.Generic}>", [], found.Line));
        return calls;
    }

    /// <summary>Every call in tokens <paramref name="start"/> to <paramref name="end"/>, with its argument count.</summary>
    public static List<FoundCall> FoundIn(IReadOnlyList<Token> tokens, int start, int end)
    {
        bool Is(int k, string text) => k < end && tokens[k].Is(text);
        bool Word(int k) => k < end && tokens[k].IsWord;
        List<FoundCall> calls = [];
        for (int k = start; k < end; k++)
        {
            // A name after a dot is a member: a field, or a method on a value (v.length()).
            if (!Word(k) || k > start && tokens[k - 1].Is("."))
                continue;
            if (Is(k + 1, ".") && Word(k + 2) && Is(k + 3, "("))
                calls.Add(new FoundCall(tokens[k].Text, tokens[k + 2].Text, Arguments(tokens, k + 3, end), null, tokens[k].Line, k + 2));
            else if (Is(k + 1, "("))
                calls.Add(new FoundCall(null, tokens[k].Text, Arguments(tokens, k + 1, end), null, tokens[k].Line, k));
            else if (Is(k + 1, "<") && Word(k + 2) && Is(k + 3, ">") && Is(k + 4, "("))
                calls.Add(new FoundCall(null, tokens[k].Text, Arguments(tokens, k + 4, end), tokens[k + 2].Text, tokens[k].Line, k));
        }

        return calls;
    }

    /// <summary>How many arguments the call whose <c>(</c> is at <paramref name="open"/> passes.</summary>
    private static int Arguments(IReadOnlyList<Token> tokens, int open, int end)
    {
        int depth = 0, count = 0;
        for (int k = open; k < end; k++)
        {
            depth += tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{") ? 1 : tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}") ? -1 : 0;
            if (depth == 0)
                return count;
            if (k == open + 1 && !tokens[k].Is(")"))
                count = 1;
            if (depth == 1 && tokens[k].Is(","))
                count++;
        }

        return count;
    }
}
