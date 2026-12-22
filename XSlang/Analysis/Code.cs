using Friflo.Engine.ECS;

namespace XSlang;

/// <summary>
/// A function or a system as written: its name and where that is, where its text starts (just past the <c>;</c>,
/// <c>{</c> or <c>}</c> before it, so its attributes and comments are its own), its body's <c>{</c> and its end.
/// </summary>
/// <param name="TopLevel">Whether it stands at the file's top level, not in a struct, a namespace or another body.</param>
public readonly record struct FunctionBody(string Name, int At, int Start, int Open, int End, bool TopLevel);

/// <summary>
/// A local, a parameter or what a system's header names: its name, where that is declared, its type as written in front
/// of it (<c>float2[8]</c>, <c>let</c>; null for none) and where that starts, and every use after, in order.
/// </summary>
public sealed record Variable(string Name, int Declared, string? Type, int TypeStart, IReadOnlyList<int> Uses);

/// <summary>
/// One text analysed for the editor's refactors (<see cref="Analysis"/>): its code with comments and strings blanked,
/// its words, its functions, and each local's declaration and uses, all by offset. Every answer about a name is a link
/// the analysis made, never a guess from the text around it.
/// </summary>
public sealed class Code
{
    private readonly Entity[] _words;
    private readonly int[] _lineStarts;

    private Code(string text, bool resolved)
    {
        Text = text;
        IEnumerable<(string, string)> files = [("code", text)];
        Entity file = (resolved ? Analysis.Of(files) : Analysis.Scoped(files)).Files.First();
        _words = Analysis.Words(file);
        Tokens = [.. _words.Select(word => word.GetComponent<Lexeme>().Token)];
        _lineStarts = LineStarts(text);
        Uncommented = WithoutComments(text, Tokens);
        Blanked = WithoutStrings(Uncommented, Tokens);
        Functions = [.. Scopes(file).Select(Function).OrderBy(function => function.Open)];
    }

    /// <summary>These lines, analysed.</summary>
    public static Code Of(IReadOnlyList<string> lines) => new(string.Join('\n', lines), true);

    /// <summary>These lines read through their scopes only (<see cref="Analysis.Scoped"/>): words, functions and blanked text, but no variables.</summary>
    public static Code Scoped(IReadOnlyList<string> lines) => new(string.Join('\n', lines), false);

    /// <summary>The text with comments and strings blanked (each character a space, line ends kept), lexed only: for a reading that needs no names.</summary>
    public static string Blank(string text)
    {
        List<Token> tokens = Lexer.Read(text, "code", []);
        return WithoutStrings(WithoutComments(text, tokens), tokens);
    }

    /// <summary>The text as written, its lines joined by <c>\n</c>.</summary>
    public string Text { get; }

    /// <summary>The text with comments blanked, strings kept.</summary>
    public string Uncommented { get; }

    /// <summary>The text with comments and strings blanked: offsets are the text's, and nothing in them reads as code.</summary>
    public string Blanked { get; }

    /// <summary>The text's tokens, in order.</summary>
    public IReadOnlyList<Token> Tokens { get; }

    /// <summary>Every function and system, nested ones too, in the order their bodies open.</summary>
    public IReadOnlyList<FunctionBody> Functions { get; }

    public int Offset(int line, int column) =>
        line < 0 || line >= _lineStarts.Length ? -1 : _lineStarts[line] + Math.Clamp(column, 0, LineLength(line));

    public (int Line, int Column) Place(int offset)
    {
        int line = Array.BinarySearch(_lineStarts, offset);
        line = line < 0 ? ~line - 1 : line;
        return (line, offset - (line < 0 ? 0 : _lineStarts[line]));
    }

    /// <summary>The index of the token starting at or after an offset; the count past the last.</summary>
    public int TokenAt(int offset)
    {
        int low = 0, high = Tokens.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (Tokens[middle].End <= offset)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }

    /// <summary>The top-level function or system whose text holds an offset; null outside one.</summary>
    public FunctionBody? Holding(int offset) =>
        Functions.Where(function => function.TopLevel && function.Start <= offset && offset < function.End).Select(f => (FunctionBody?)f).FirstOrDefault();

    /// <summary>The innermost function or system whose body holds an offset (past its <c>{</c>); null outside one.</summary>
    public FunctionBody? Inside(int offset) =>
        Functions.Where(function => function.Open < offset && offset < function.End).Select(f => (FunctionBody?)f).LastOrDefault();

    /// <summary>Whether the text names something so anywhere, not counting members (after a dot).</summary>
    public bool Has(string name) => _words.Any(word => word.Tags.Has<Word.Name>() && !word.Tags.Has<Word.Member>() && TextOf(word) == name);

    /// <summary>The local, parameter or domain name at an offset (the caret in it or just past it), declared or used there; null for none.</summary>
    public Variable? VariableAt(int offset) =>
        _words.FirstOrDefault(word => word.Tags.Has<Word.Name>() && word.GetComponent<Lexeme>().Token is var token && token.Start <= offset && offset <= token.End)
            is { IsNull: false } at && Declaration(at) is { IsNull: false } declared ? VariableOf(declared) : null;

    /// <summary>Each local, parameter or domain name named (or declared) from <paramref name="from"/> to <paramref name="to"/>, once each, in the order first named.</summary>
    public IEnumerable<Variable> VariablesIn(int from, int to) => _words
        .Where(word => word.Tags.Has<Word.Name>() && !word.Tags.Has<Word.Member>() && word.GetComponent<Lexeme>().Token.Start is var start && start >= from && start < to)
        .Select(Declaration).Where(declared => !declared.IsNull).Distinct().Select(VariableOf);

    /// <summary>The local, parameter or domain name a word declares or names; null (<c>IsNull</c>) for anything else.</summary>
    private static Entity Declaration(Entity word)
    {
        Entity declared = word.GetIncomingLinks<Declares>() is { Count: > 0 } declares ? declares[0].Entity
            : word.HasComponent<Means>() ? word.GetComponent<Means>().Target
            : default;
        return !declared.IsNull && declared.Tags.HasAny(Tags.Get<Kind.Local, Kind.Parameter, Kind.Domain>()) ? declared : default;
    }

    private Variable VariableOf(Entity declared)
    {
        Entity name = declared.GetComponent<Declares>().Name;
        Token token = name.GetComponent<Lexeme>().Token;
        int k = name.GetComponent<Lexeme>().Index;
        bool typed = declared.HasComponent<TypeName>() || (k > 0 && (Tokens[k - 1].Is("let") || Tokens[k - 1].Is("var")));
        (string? type, int typeStart) = typed ? TypeBefore(k) : (null, -1);
        List<int> uses = [.. declared.GetIncomingLinks<Means>().Select(link => link.Entity.GetComponent<Lexeme>().Token.Start)
            .Where(start => start != token.Start).Order()];
        return new Variable(token.Text, token.Start, type, typeStart, uses);
    }

    /// <summary>The type written in front of the name at token <paramref name="name"/>: a word (its module's alias before it), a generic's <c>&lt;…&gt;</c>, a pointer's <c>*</c> and array sizes after it.</summary>
    private (string?, int) TypeBefore(int name)
    {
        int k = name - 1;
        while (k > 0 && (Tokens[k].Is("]") || Tokens[k].Is(">") || Tokens[k].Is("*")))
            k = Tokens[k].Is("*") ? k - 1 : Opening(k) - 1;
        while (k > 1 && Tokens[k].IsWord && Tokens[k - 1].Is(".") && Tokens[k - 2].IsWord)
            k -= 2;
        return k >= 0 && Tokens[k].IsWord ? (Text[Tokens[k].Start..Tokens[name - 1].End], Tokens[k].Start) : (null, -1);
    }

    /// <summary>The bracket opening the one closing at <paramref name="close"/>; 0 when none does.</summary>
    private int Opening(int close)
    {
        string closer = Tokens[close].Text, opener = closer == "]" ? "[" : "<";
        int depth = 0;
        for (int k = close; k >= 0; k--)
        {
            depth += Tokens[k].Is(closer) ? 1 : Tokens[k].Is(opener) ? -1 : 0;
            if (depth == 0)
                return k;
        }

        return 0;
    }

    private static IEnumerable<Entity> Scopes(Entity under)
    {
        foreach (Entity child in under.ChildEntities)
        {
            if (child.HasComponent<Reach>() && child.Tags.HasAny(Tags.Get<Scope.Function, Scope.System>()))
                yield return child;
            if (child.HasComponent<Reach>() || child.HasComponent<Parsed>())
            {
                foreach (Entity inner in Scopes(child))
                    yield return inner;
            }
        }
    }

    private FunctionBody Function(Entity scope)
    {
        Reach reach = scope.GetComponent<Reach>();
        bool topLevel = !scope.Parent.HasComponent<Reach>();
        int from = TokenAt(reach.Start), nameAt = from - 1;
        if (scope.Tags.Has<Scope.System>())
        {
            Entity item = scope.Parent;
            Entity declared = item.HasComponent<Declares>() ? item.GetComponent<Declares>().Name : default;
            nameAt = declared.IsNull ? from : declared.GetComponent<Lexeme>().Index;
            from = TokenAt(item.GetComponent<Parsed>().Item.At.Start);
        }
        else if (nameAt > 0 && Tokens[nameAt].Is(">"))
            nameAt = Opening(nameAt) - 1;

        int before = from - 1;
        while (before >= 0 && !Tokens[before].Is(";") && !Tokens[before].Is("{") && !Tokens[before].Is("}"))
            before--;
        Token name = nameAt >= 0 && nameAt < Tokens.Count ? Tokens[nameAt] : default;
        return new FunctionBody(name.Text ?? "", name.Start, before < 0 ? 0 : Tokens[before].End, reach.Open, reach.End, topLevel);
    }

    /// <summary>The text with every character outside a token and not white space (a comment's) a space.</summary>
    private static string WithoutComments(string text, IReadOnlyList<Token> tokens)
    {
        char[] chars = text.ToCharArray();
        int k = 0;
        for (int i = 0; i < chars.Length; i++)
        {
            while (k < tokens.Count && tokens[k].End <= i)
                k++;
            bool inToken = k < tokens.Count && tokens[k].Start <= i;
            if (!inToken && !char.IsWhiteSpace(chars[i]))
                chars[i] = ' ';
        }

        return new string(chars);
    }

    private static string WithoutStrings(string text, IReadOnlyList<Token> tokens)
    {
        char[] chars = text.ToCharArray();
        foreach (Token token in tokens.Where(token => token.Kind == TokenKind.String))
        {
            for (int i = token.Start; i < token.End; i++)
                chars[i] = chars[i] == '\n' ? '\n' : ' ';
        }

        return new string(chars);
    }

    private int LineLength(int line) => (line + 1 < _lineStarts.Length ? _lineStarts[line + 1] - 1 : Text.Length) - _lineStarts[line];

    private static string TextOf(Entity word) => word.GetComponent<Lexeme>().Token.Text;

    private static int[] LineStarts(string text)
    {
        List<int> starts = [0];
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
                starts.Add(i + 1);
        }

        return [.. starts];
    }
}
