namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Walks an XSlang file for the prototype's parser: names, punctuation and balanced blocks, skipping comments and
/// strings. Errors are worded as Slang's are (<c>label(line): error: …</c>), so the editor puts them on their lines.
/// </summary>
internal sealed class XsScanner(string text, string label)
{
    public int Pos;

    public string Text => text;

    public int LineAt(int at)
    {
        int line = 1;
        for (int i = 0; i < at && i < text.Length; i++)
        {
            if (text[i] == '\n')
                line++;
        }

        return line;
    }

    public InvalidOperationException Error(int at, string message) => new($"{label}({LineAt(at)}): error: {message}");

    public void SkipTrivia() => Pos = Skip(Pos);

    /// <summary>Whether only trivia is left before <paramref name="end"/>.</summary>
    public bool AtEnd(int end)
    {
        SkipTrivia();
        return Pos >= end;
    }

    /// <summary>The name (or number) at the caret, not taken; null at punctuation.</summary>
    public string? PeekWord()
    {
        SkipTrivia();
        int end = Pos;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
            end++;
        return end > Pos ? text[Pos..end] : null;
    }

    public string Word()
    {
        string word = PeekWord() ?? throw Error(Pos, "expected a name");
        Pos += word.Length;
        return word;
    }

    public void Expect(string word)
    {
        int at = Pos;
        if (Word() != word)
            throw Error(at, $"expected '{word}'");
    }

    public void Expect(char c)
    {
        if (!Accept(c))
            throw Error(Pos, $"expected '{c}'");
    }

    public bool Accept(char c)
    {
        SkipTrivia();
        if (Pos >= text.Length || text[Pos] != c)
            return false;
        Pos++;
        return true;
    }

    /// <summary>At a '{': the block's inside (after the '{', up to the matching '}'); the caret goes past the '}'.</summary>
    public (int Start, int End) Block()
    {
        SkipTrivia();
        if (Pos >= text.Length || text[Pos] != '{')
            throw Error(Pos, "expected '{'");
        int start = Pos + 1, depth = 0;
        for (int i = Pos; i < text.Length; i = Next(i))
        {
            if (text[i] == '{')
                depth++;
            else if (text[i] == '}' && --depth == 0)
            {
                Pos = i + 1;
                return (start, i);
            }
        }

        throw Error(start - 1, "this '{' is never closed");
    }

    /// <summary>The first <paramref name="c"/> at depth 0 from the caret (brackets and parentheses counted); the caret doesn't move.</summary>
    public int Find(char c)
    {
        int depth = 0;
        for (int i = Skip(Pos); i < text.Length; i = Next(i))
        {
            char at = text[i];
            if (depth == 0 && at == c)
                return i;
            if (at is '(' or '[')
                depth++;
            else if (at is ')' or ']')
                depth--;
        }

        throw Error(Pos, $"expected '{c}' after this");
    }

    /// <summary>The caret past the statement: up to its ';', or past a block and the ';' after it if there is one.</summary>
    public void Statement()
    {
        int depth = 0;
        for (int i = Skip(Pos); i < text.Length; i = Next(i))
        {
            char at = text[i];
            if (at is '(' or '[')
                depth++;
            else if (at is ')' or ']')
                depth--;
            else if (depth == 0 && at == ';')
            {
                Pos = i + 1;
                return;
            }
            else if (depth == 0 && at == '{')
            {
                Pos = i;
                Block();
                Accept(';');
                return;
            }
        }

        throw Error(Pos, "expected ';' after this");
    }

    /// <summary>The index after the character, comment or string at <paramref name="i"/>.</summary>
    private int Next(int i)
    {
        int skipped = Skip(i);
        if (skipped != i)
            return skipped;
        if (text[i] is '"' or '\'')
        {
            char quote = text[i];
            for (int j = i + 1; j < text.Length; j++)
            {
                if (text[j] == '\\')
                    j++;
                else if (text[j] == quote)
                    return j + 1;
            }

            return text.Length;
        }

        return i + 1;
    }

    /// <summary>Past white space and comments from <paramref name="i"/>.</summary>
    private int Skip(int i)
    {
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
                i++;
            else if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n')
                    i++;
            }
            else if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? text.Length : close + 2;
            }
            else
                break;
        }

        return i;
    }
}
