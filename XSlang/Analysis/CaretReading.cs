namespace XSlang;

/// <summary>
/// What a place in a text takes, read from the words before it alone, so it holds while the line is half written: what is
/// typed there, whether a dot is before it, and what can stand there (<see cref="Want"/>). Where a value goes it also says
/// which call's argument it is, or what it is given to or compared with, for <see cref="Offers"/> to find the type of.
/// </summary>
internal sealed class CaretReading
{
    /// <summary>What a value may follow.</summary>
    private static readonly HashSet<string> Operators =
    [
        "=", "==", "!=", "<", ">", "<=", ">=", "+", "-", "*", "/", "%", "&", "|", "^", "&&", "||", "!", "~", "?", ":",
        "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<", "(", "[", ",", "{", "=>", "return", "case",
    ];

    private static readonly string[] Headers = ["if", "while", "switch", "for"];
    private static readonly string[] Modes = ["ref", "in", "out", "inout"];
    private static readonly string[] Fielded = ["component", "event", "relation", "struct", "interface", "extension"];

    private enum Body { Code, Parts, Mixed, Fields, Cases, Placed, Settings, Values }

    private readonly Token[] _tokens;

    /// <summary>The brackets open at the place, outermost first.</summary>
    private readonly List<int> _open = [];

    public TokenSteps Steps { get; }

    /// <summary>Where the word being typed starts, and what is typed of it.</summary>
    public int Start { get; }
    public string Typed { get; } = "";

    /// <summary>Whether something can be written here at all: not in a comment, a string or a number.</summary>
    public bool Anywhere { get; }

    /// <summary>The word before what is typed; -1 at the text's start.</summary>
    public int Before { get; } = -1;

    /// <summary>Whether that word is a dot (or an arrow): a member goes here.</summary>
    public bool Dot { get; }

    /// <summary>Where the chain before the dot starts (<c>a</c> in <c>a.b[2].</c>); past <see cref="Before"/> without a dot.</summary>
    public int Chain { get; }

    /// <summary>Whether the words before ask for something at once, on the same line: after <c>(</c> or <c>=</c>, not where a line starts.</summary>
    public bool Asks { get; }

    /// <summary>Whether the place is in a function that may be a list: it takes nothing.</summary>
    public bool Listing { get; private set; }

    /// <summary>The words that can stand here, where they are a few that are no names (<see cref="Want.Word"/>).</summary>
    public string[] Words { get; private set; } = [];

    public Want Expected { get; private set; }
    public Want Also { get; private set; }

    /// <summary>The name of what is called, when the value is an argument, which argument it is, and its name when written.</summary>
    public int Callee { get; private set; } = -1;
    public int Argument { get; private set; }
    public string? Named { get; private set; }

    /// <summary>Whether an argument's name could be written here: <c>Shape(layers: 1</c>, in a prefab, a scene or a command.</summary>
    public bool Naming { get; private set; }

    /// <summary>Whether a component written here is one being made, with its fields in brackets, not named: <c>Shape(…)</c> in a prefab, <c>Shape</c> in <c>has&lt;Shape&gt;</c>.</summary>
    public bool Makes { get; private set; }

    /// <summary>The last word of what the value here is given to, compared with or chosen by; -1 for none.</summary>
    public int Against { get; private set; } = -1;

    /// <summary>The name of the function whose result goes here; -1 for none.</summary>
    public int Returning { get; private set; } = -1;

    public CaretReading(Token[] tokens, string text, int offset)
    {
        _tokens = tokens;
        Steps = new TokenSteps(tokens);
        int last = Array.FindLastIndex(tokens, token => token.Start < offset);
        Start = offset;
        Before = last;
        if (last >= 0 && tokens[last].End >= offset)
        {
            if (tokens[last].IsWord)
                (Start, Typed, Before) = (tokens[last].Start, text[tokens[last].Start..offset], last - 1);
            else if (tokens[last].End > offset || tokens[last].Kind != TokenKind.Punct)
                return;
        }

        if (InComment(text.AsSpan((Before < 0 ? 0 : tokens[Before].End)..Start)))
            return;
        Anywhere = true;
        Dot = Steps.IsDot(Before);
        Chain = Dot ? Steps.StartOf(Before - 1) : Before + 1;
        for (int k = 0; k < Chain; k++)
        {
            if (tokens[k].Text is "(" or "[" or "{" && tokens[k].Kind == TokenKind.Punct)
                _open.Add(k);
            else if (tokens[k].Text is ")" or "]" or "}" && tokens[k].Kind == TokenKind.Punct)
                Close(tokens[k].Text);
        }

        Read(Chain - 1);
        Makes |= Also.HasFlag(Want.Value) && !Also.HasFlag(Want.Type);
        Asks = Dot || (Before >= 0 && !text.AsSpan(tokens[Before].End..Start).Contains('\n') && !(tokens[Before].Text is ";" or "{" or "}")
            // After a comma the line may end: the space says it goes on.
            && !(Is(Before, ",") && tokens[Before].End == Start));
    }

    /// <summary>Whether what is between two words, which the lexer drops, ends inside a comment.</summary>
    private static bool InComment(ReadOnlySpan<char> between)
    {
        for (int k = 0; k + 1 < between.Length; k++)
        {
            string? end = between[k..].StartsWith("//") ? "\n" : between[k..].StartsWith("/*") ? "*/" : null;
            if (end is null)
                continue;
            int close = between[(k + 2)..].IndexOf(end);
            if (close < 0)
                return true;
            k += 1 + close + end.Length;
        }

        return false;
    }

    /// <summary>Drops the bracket a closing one closes, and any left open inside it.</summary>
    private void Close(string shut)
    {
        string open = shut == ")" ? "(" : shut == "]" ? "[" : "{";
        int at = _open.FindLastIndex(k => _tokens[k].Text == open);
        // A stray ) or ] closes nothing past the block it is in.
        if (at >= 0 && (shut == "}" || _open.FindIndex(at, k => _tokens[k].Is("{")) < 0))
            _open.RemoveRange(at, _open.Count - at);
    }

    /// <summary>What can follow the word at <paramref name="p"/>.</summary>
    private void Read(int p)
    {
        int open = _open.Count > 0 ? _open[^1] : -1;
        if (Is(p, "<") && p > 0 && _tokens[p - 1].IsWord && p > open && EngineNames.TakesPart(_tokens[p - 1].Text))
            Take(Want.Part | Want.Prefab);
        else if (Is(p, "<") && p > 0 && EngineNames.TakesType(_tokens[p - 1].Text))
            Take(Want.Type);
        else if (open < 0)
            Top(p);
        else if (Is(open, "["))
            Square(open, p);
        else if (Is(open, "("))
            Round(open, p);
        else
            Braces(open, p);
    }

    private void Top(int p)
    {
        int start = Steps.Statement(p);
        while (Is(start, "[") && Steps.Closing(start) is > 0 and var close && close <= p)
            start = close + 1;
        if (Is(start, "public"))
            start++;
        if (start > p)
        {
            Take(Want.None, Want.Item | Want.Type);
            return;
        }

        string head = _tokens[start].Text;
        if (head == "pool" && p == start)
            TakeWord(FixedWords.Pools);
        else if (head == "using")
            Take(p == start ? Want.Module : Want.None);
        else if (head is "prefab" or "singleton" && Is(p, ":"))
            Take(Want.Prefab);
        else if (_tokens[p].Text is "const" or "static" or "uniform" or "inbox" or "outbox")
            Take(Want.Type);
        else if (Steps.Given(p))
            Value(p);
    }

    private void Square(int open, int p)
    {
        if (!Steps.IsAttribute(open))
            Value(p);
        else if (p == open)
            Take(Want.Attribute, _open.Count == 1 ? Want.Item : Want.Statement);
    }

    private void Round(int open, int p)
    {
        int name = open - 1;
        if (Is(name, ">") && Steps.Opening(name, "<", ">") is > 0 and var angle)
            name = angle - 1;
        bool named = name >= 0 && _tokens[name].IsWord;
        if (_open.Count > 1 && _open[^2] is var square && Is(square, "[") && Steps.IsAttribute(square) && name == square + 1)
        {
            string attribute = _tokens[name].Text;
            if (attribute == "Blend" && p == open)
                TakeWord(FixedWords.Blends);
            else
                Take(attribute == "Where" && p == open ? Want.Part : Want.None, attribute == "Blend" ? Want.None : Want.Value);
        }
        else if (named && Array.IndexOf(Headers, _tokens[name].Text) >= 0)
        {
            if (_tokens[name].Is("for") && (p == open || Is(p, ";")))
                Take(Want.None, Want.Value | Want.Type);
            else
                Value(p);
        }
        else if (named && IsHeader(name))
            Parameter(open, p);
        else if (named && !_tokens[name].Is("return"))
            Call(open, name, p);
        else
            Value(p);
    }

    /// <summary>A function's parameters: a type first (after its mode), or what the system leaves out, then the name.</summary>
    private void Parameter(int open, int p)
    {
        if (p == open || Is(p, ","))
            Take(Want.Part | Want.Prefab | Want.Event | Want.Parameter, Want.Type);
        else if (Array.IndexOf(Modes, _tokens[p].Text) >= 0)
            Take(Want.Part, Want.Type);
        else if (Is(p, "!"))
            Take(Want.Part | Want.Prefab);
        else if (Is(p, "="))
            Value(p);
    }

    private void Call(int open, int name, int p)
    {
        bool labelled = Is(p, ":") && p > 1 && _tokens[p - 1].IsWord && (Is(p - 2, "(") || Is(p - 2, ","));
        Value(p);
        if (p != open && !Is(p, ",") && !labelled)
            return;
        Callee = name;
        Naming = !labelled && InSpawn();
        Named = labelled ? _tokens[p - 1].Text : null;
        for (int k = open + 1, depth = 0; k <= p; k++)
        {
            depth += Is(k, "(") || Is(k, "[") || Is(k, "{") ? 1 : Is(k, ")") || Is(k, "]") || Is(k, "}") ? -1 : 0;
            Argument += depth == 0 && Is(k, ",") ? 1 : 0;
        }
    }

    /// <summary>Whether the innermost brackets are a component's in a prefab, a scene or a command: only there do its arguments have names.</summary>
    private bool InSpawn() => _open.Count > 1 && _open[^2] is var outer
        && (Is(outer, "{") ? BodyOf(_open.Count - 2) is Body.Parts or Body.Placed or Body.Mixed : Is(outer, "(") && Is(outer - 2, ".") && Is(outer - 3, "cmd"));

    private void Braces(int open, int p)
    {
        Body body = BodyOf(_open.Count - 1);
        bool starts = p == open || Is(p, ";") || Is(p, "}");
        if (body == Body.Code)
            Code(open, p, starts);
        else if (body == Body.Values)
            Value(p);
        else if (body == Body.Settings)
            Setting(open, p);
        else if (!starts)
        {
            if (Steps.Given(p))
                Value(p);
        }
        else
            Take(body switch
            {
                Body.Parts => Want.Part,
                Body.Placed => Want.Part | Want.Prefab,
                Body.Mixed => Want.Part | Want.Type,
                Body.Fields => Want.Type,
                _ => Want.None,
            });
        Makes |= starts && body is Body.Parts or Body.Placed;
    }

    /// <summary>In a pool's braces: a setting's name, or after its colon what it can be.</summary>
    private void Setting(int open, int p)
    {
        if (p == open || Is(p, ","))
            TakeWord(FixedWords.Settings(_tokens[Steps.Statement(open - 1) + (Is(Steps.Statement(open - 1), "public") ? 2 : 1)].Text));
        else if (Is(p, ":") && Is(p - 1, "type"))
            Take(Want.Type);
        else if (Is(p, ":") && FixedWords.Values(_tokens[p - 1].Text) is { Length: > 0 } values)
            TakeWord(values);
        else if (Is(p, ":"))
            Take(Want.None, Want.Value);
    }

    private void Code(int open, int p, bool starts)
    {
        bool label = Is(p, ":") && Steps.Statement(p) is var from && (Is(from, "case") || Is(from, "default"));
        bool header = Is(p, ")") && Steps.Opening(p) is > 0 and var paren && Array.IndexOf(Headers, _tokens[paren - 1].Text) >= 0;
        if (starts || label || header || Is(p, "else") || Is(p, "do"))
        {
            Take(Want.None, Want.Value | Want.Type | Want.Statement);
            Listing = Is(_open[0] - 1, ")") && Is(_open[0] - 2, "(");
        }
        else if (_tokens[p].Text is "const" or "static")
            Take(Want.Type);
        else if (!Is(p, ",") && !IsPointer(p))
        {
            Value(p);
            if (Is(p, "case") && Is(open - 1, ")"))
                Against = open - 2;
        }
    }

    /// <summary>A value after an operator, and what it is given to or compared with; nothing after anything else (a new name's place).</summary>
    private void Value(int p)
    {
        if (p < 0 || !Operators.Contains(_tokens[p].Text) || _tokens[p].Kind == TokenKind.String || (Is(p, ">") && Steps.ClosesType(p)))
            return;
        Take(Want.None, Want.Value);
        if (p > 0 && _tokens[p].Text is "=" or "==" or "!=")
            Against = p - 1;
        else if (Is(p, "return"))
        {
            int body = _open.FindIndex(k => Is(k, "{") && Is(k - 1, ")"));
            Returning = body >= 0 && Steps.Opening(_open[body] - 1) is > 0 and var paren && _tokens[paren - 1].IsWord ? paren - 1 : -1;
        }
    }

    private void TakeWord(string[] words) => (Words, Expected) = (words, Want.Word);

    private void Take(Want expected, Want also = Want.None) => (Expected, Also) = (expected, also);

    /// <summary>What the <c>{</c> that is the <paramref name="depth"/>th open one holds.</summary>
    private Body BodyOf(int depth)
    {
        int open = _open[depth];
        int start = Steps.Statement(open - 1);
        while (Is(start, "[") && Steps.Closing(start) is > 0 and var close && close < open)
            start = close + 1;
        if (Is(start, "public"))
            start++;
        Body? outer = depth > 0 ? Is(_open[depth - 1], "{") ? BodyOf(depth - 1) : Body.Values : null;
        string head = start < open ? _tokens[start].Text : "";
        if (outer is null or Body.Code)
        {
            if (head == "prefab" || (head == "singleton" && Is(start + 2, ":")))
                return Body.Parts;
            if (head == "singleton")
                return Body.Mixed;
            if (head == "scene")
                return Body.Placed;
            if (head == "pool")
                return Body.Settings;
            if (head == "enum")
                return Body.Cases;
            if (Array.IndexOf(Fielded, head) >= 0)
                return Body.Fields;
        }

        return outer is Body.Placed or Body.Values ? outer.Value
            : open == 0 || Is(open - 1, ")") || Is(open - 1, ";") || Is(open - 1, "{") || Is(open - 1, "}") || Is(open - 1, ":") || Is(open - 1, "else") || Is(open - 1, "do") ? Body.Code
            : Body.Values;
    }

    /// <summary>Whether the brackets after a word are a function's own: a type is before its name, at the top level or in a type.</summary>
    private bool IsHeader(int name) => name > 0
        && (_open.Count == 1 || (_open.Count == 2 && Is(_open[0], "{") && BodyOf(0) == Body.Fields))
        && (_tokens[name - 1] is { IsWord: true, Text: not ("return" or "public" or "static" or "const") } || _tokens[name - 1].Text is ">" or "]" or "*")
        && !Steps.Given(name);

    /// <summary>Whether a <c>*</c> makes a pointer's type (<c>Text* t</c>), not a product (<c>a * b</c>).</summary>
    private bool IsPointer(int p) => Is(p, "*") && p > 0 && _tokens[p - 1].IsWord && _tokens[p - 1].End == _tokens[p].Start && Start > _tokens[p].End;

    private bool Is(int k, string text) => Steps.Is(k, text);
}
