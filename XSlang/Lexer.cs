namespace XSlang;

/// <summary>
/// Cuts an XSlang file into tokens: Slang's own, since a body is Slang. Comments and white space are dropped; every
/// token keeps its offsets and line, so the parser's errors and the emitter's rewrites land where the author wrote them.
/// </summary>
public static class Lexer
{
    /// <summary>Cached single-character ASCII strings to avoid allocating on every punctuation token.</summary>
    private static readonly string[] AsciiChars = BuildAsciiChars();

    private static string[] BuildAsciiChars()
    {
        var table = new string[128];
        for (int i = 0; i < 128; i++)
            table[i] = ((char)i).ToString();
        return table;
    }

    private static string? MatchPair(char a, char b) => a switch
    {
        '=' => b == '>' ? "=>" : b == '=' ? "==" : null,
        '!' => b == '=' ? "!=" : null,
        '<' => b == '=' ? "<=" : b == '<' ? "<<" : null,
        '>' => b == '=' ? ">=" : null,
        '&' => b == '&' ? "&&" : b == '=' ? "&=" : null,
        '|' => b == '|' ? "||" : b == '=' ? "|=" : null,
        '+' => b == '+' ? "++" : b == '=' ? "+=" : null,
        '-' => b == '-' ? "--" : b == '=' ? "-=" : b == '>' ? "->" : null,
        '*' => b == '=' ? "*=" : null,
        '/' => b == '=' ? "/=" : null,
        '%' => b == '=' ? "%=" : null,
        '^' => b == '=' ? "^=" : null,
        ':' => b == ':' ? "::" : null,
        _ => null,
    };

    /// <summary>
    /// The tokens of <paramref name="text"/>. An unclosed comment or string is a problem: added to
    /// <paramref name="problems"/> (the comment then runs to the end, the string to its line's end), or thrown as an
    /// <see cref="XsError"/> without them.
    /// </summary>
    public static List<Token> Read(string text, string label, List<XsError>? problems = null)
    {
        void Problem(int at, string message)
        {
            var error = new XsError(label, at, message);
            if (problems is null)
                throw error;
            problems.Add(error);
        }

        List<Token> tokens = new(Math.Max(16, text.Length / 5));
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
                {
                    Problem(line, "this comment is never closed");
                    close = text.Length - 2;
                }

                line += text.AsSpan(i, close - i).Count('\n');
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
                        break;
                    i += text[i] == '\\' ? 2 : 1;
                }

                if (i >= text.Length || text[i] != c)
                    Problem(startLine, "this string is never closed");
                else
                    i++;
                i = Math.Min(i, text.Length);
                tokens.Add(new Token(TokenKind.String, text[start..i], start, i, startLine));
            }
            else
            {
                string? pair = i + 1 < text.Length ? MatchPair(c, text[i + 1]) : null;
                if (pair is not null)
                {
                    i += 2;
                    tokens.Add(new Token(TokenKind.Punct, pair, start, i, startLine));
                }
                else
                {
                    i++;
                    string single = c < 128 ? AsciiChars[c] : text[start..i];
                    tokens.Add(new Token(TokenKind.Punct, single, start, i, startLine));
                }
            }
        }

        return tokens;
    }

    private static char At(string text, int i) => i < text.Length ? text[i] : '\0';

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
