namespace XSlang;

/// <summary>What a token is: the lexer knows no keywords, the parser reads words by their text.</summary>
public enum TokenKind
{
    /// <summary>A name or a keyword: letters, digits and <c>_</c>, not starting with a digit.</summary>
    Word,

    /// <summary>A number literal, with its suffix (<c>1.5</c>, <c>0x1F</c>, <c>3u</c>, <c>1e-3</c>).</summary>
    Number,

    /// <summary>A string or character literal, quotes included.</summary>
    String,

    /// <summary>One punctuation mark, or one of the two-character operators.</summary>
    Punct,

    /// <summary>A preprocessor line (<c>#line</c>, <c>#define</c>), whole.</summary>
    Directive,
}

/// <summary>One token: its kind, its text, where it is in its file (<see cref="Start"/> to <see cref="End"/>) and on which line.</summary>
public readonly record struct Token(TokenKind Kind, string Text, int Start, int End, int Line)
{
    /// <summary>Whether it is the word or punctuation <paramref name="text"/>.</summary>
    public bool Is(string text) => Text == text && Kind is TokenKind.Word or TokenKind.Punct;

    /// <summary>Whether it is a word (a name or a keyword).</summary>
    public bool IsWord => Kind == TokenKind.Word;
}

/// <summary>A problem in an XSlang file, worded as Slang words its own (<c>label(line): error: …</c>) so editors take both alike.</summary>
public sealed class XsError(string label, int line, string message) : Exception($"{label}({line}): error: {message}")
{
    /// <summary>The file's label.</summary>
    public string Label { get; } = label;

    /// <summary>The line, from 1.</summary>
    public int Line { get; } = line;

    /// <summary>What is wrong, without the place.</summary>
    public string Problem { get; } = message;
}
