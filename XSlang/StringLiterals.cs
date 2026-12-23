using System.Text;

namespace XSlang;

/// <summary>A double-quoted literal's bytes: its text as UTF-8, with <c>\n \t \" \\ \' \xNN \uXXXX \u{X...}</c> escapes.</summary>
internal static class StringLiterals
{
    /// <summary>Adds the bytes of <paramref name="literal"/> (quotes included) to <paramref name="bytes"/>; the problem, or null.</summary>
    public static string? Decode(string literal, List<byte> bytes)
    {
        if (literal.Length < 2 || literal[0] is not ('"' or '\'') || literal[^1] != literal[0])
            return "this literal is never closed";
        string body = literal[1..^1];
        var plain = new StringBuilder();
        for (int i = 0; i < body.Length; i++)
        {
            if (body[i] != '\\')
            {
                plain.Append(body[i]);
                continue;
            }

            Flush(plain, bytes);
            char e = i + 1 < body.Length ? body[++i] : '\0';
            switch (e)
            {
                case 'n': bytes.Add((byte)'\n'); break;
                case 'r': bytes.Add((byte)'\r'); break;
                case 't': bytes.Add((byte)'\t'); break;
                case '0': bytes.Add(0); break;
                case '"' or '\\' or '\'': bytes.Add((byte)e); break;
                case 'x' when i + 2 < body.Length && char.IsAsciiHexDigit(body[i + 1]) && char.IsAsciiHexDigit(body[i + 2]):
                    bytes.Add(Convert.ToByte(body.Substring(i + 1, 2), 16));
                    i += 2;
                    break;
                case 'x':
                    return "\\x takes two hex digits (\\x41)";
                case 'u':
                    if (DecodeUnicode(body, ref i, bytes) is { } err)
                        return err;
                    break;
                default:
                    return $"'\\{e}' is not an escape: use \\n \\r \\t \\0 \\\" \\\\ \\' \\xNN \\uXXXX or \\u{{...}}";
            }
        }

        Flush(plain, bytes);
        return null;
    }

    private static string? DecodeUnicode(string body, ref int i, List<byte> bytes)
    {
        string hex;
        if (i + 1 < body.Length && body[i + 1] == '{')
        {
            int close = body.IndexOf('}', i + 2);
            if (close < 0)
                return "\\u{...} is never closed";
            hex = body.Substring(i + 2, close - (i + 2));
            if (hex.Length is < 1 or > 6 || !hex.All(char.IsAsciiHexDigit))
                return "\\u{...} takes 1 to 6 hex digits (\\u{2026})";
            i = close;
        }
        else if (i + 4 < body.Length && body.Substring(i + 1, 4).All(char.IsAsciiHexDigit))
        {
            hex = body.Substring(i + 1, 4);
            i += 4;
        }
        else
        {
            return "\\u takes four hex digits (\\u2026) or braces (\\u{2026})";
        }

        int cp = Convert.ToInt32(hex, 16);
        if (!Rune.TryCreate(cp, out Rune rune))
            return $"\\u{{{hex}}} is not a valid Unicode scalar value";
        Span<byte> utf8 = stackalloc byte[4];
        int written = rune.EncodeToUtf8(utf8);
        for (int b = 0; b < written; b++)
            bytes.Add(utf8[b]);
        return null;
    }

    private static void Flush(StringBuilder plain, List<byte> bytes)
    {
        bytes.AddRange(Encoding.UTF8.GetBytes(plain.ToString()));
        plain.Clear();
    }
}
