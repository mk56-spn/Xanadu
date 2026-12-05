namespace XSlang;

/// <summary>
/// Cuts an XSlang file into tokens: Slang's own, since a body is Slang. Comments and white space are dropped; every
/// token keeps its offsets and line, so the parser's errors and the emitter's rewrites land where the author wrote them.
/// </summary>
public static class Lexer
{
    /// <summary>The two-character operators, read as one token.</summary>
    private static readonly string[] Pairs =
        ["=>", "==", "!=", "<=", ">=", "&&", "||", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<", "::", "->"];

    /// <summary>The tokens of <paramref name="text"/>; throws <see cref="XsError"/> on an unclosed comment or string.</summary>
    public static List<Token> Read(string text, string label)
    {
        List<Token> tokens = [];
        int i = 0, line = 1;
        bool lineStart = true;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '\n')
            {
                line++;
                i++;
                lineStart = true;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            int start = i, startLine = line;
            if (c == '/' && At(text, i + 1) == '/')
            {
                while (i < text.Length && text[i] != '\n')
                    i++;
                continue;
            }

            if (c == '/' && At(text, i + 1) == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0)
                    throw new XsError(label, line, "this comment is never closed");
                line += Count(text, i, close, '\n');
                i = close + 2;
                continue;
            }

            if (c == '#' && lineStart)
            {
                while (i < text.Length && text[i] != '\n')
                    i++;
                tokens.Add(new Token(TokenKind.Directive, text[start..i].TrimEnd(), start, i, startLine));
                continue;
            }

            lineStart = false;
            if (char.IsLetter(c) || c == '_')
            {
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_'))
                    i++;
                tokens.Add(new Token(TokenKind.Word, text[start..i], start, i, startLine));
            }
            else if (char.IsDigit(c) || (c == '.' && char.IsDigit(At(text, i + 1))))
            {
                i = Number(text, i);
                tokens.Add(new Token(TokenKind.Number, text[start..i], start, i, startLine));
            }
            else if (c is '"' or '\'')
            {
                i++;
                while (i < text.Length && text[i] != c)
                {
                    if (text[i] == '\n')
                        throw new XsError(label, startLine, "this string is never closed");
                    i += text[i] == '\\' ? 2 : 1;
                }

                if (i >= text.Length)
                    throw new XsError(label, startLine, "this string is never closed");
                i++;
                tokens.Add(new Token(TokenKind.String, text[start..i], start, i, startLine));
            }
            else
            {
                string pair = i + 1 < text.Length ? text.Substring(i, 2) : "";
                i += Array.IndexOf(Pairs, pair) >= 0 ? 2 : 1;
                tokens.Add(new Token(TokenKind.Punct, text[start..i], start, i, startLine));
            }
        }

        return tokens;
    }

    private static char At(string text, int i) => i < text.Length ? text[i] : '\0';

    private static int Count(string text, int from, int to, char c)
    {
        int n = 0;
        for (int k = from; k < to; k++)
        {
            if (text[k] == c)
                n++;
        }

        return n;
    }

    /// <summary>Past a number: digits, a point, an exponent with its sign, hex digits and a suffix.</summary>
    private static int Number(string text, int i)
    {
        if (text[i] == '0' && At(text, i + 1) is 'x' or 'X')
        {
            i += 2;
            while (i < text.Length && (char.IsAsciiHexDigit(text[i]) || text[i] == '_'))
                i++;
        }
        else
        {
            while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.'))
                i++;
            if (At(text, i) is 'e' or 'E' && (char.IsDigit(At(text, i + 1)) || (At(text, i + 1) is '+' or '-' && char.IsDigit(At(text, i + 2)))))
            {
                i += 2;
                while (i < text.Length && char.IsDigit(text[i]))
                    i++;
            }
        }

        while (i < text.Length && char.IsLetter(text[i]))
            i++;
        return i;
    }
}
