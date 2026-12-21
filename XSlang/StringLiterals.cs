using System.Text;

namespace XSlang;

/// <summary>A double-quoted literal's bytes: its text as UTF-8, with <c>\n \t \" \\ \' \xNN</c> escapes.</summary>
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
                case 't': bytes.Add((byte)'\t'); break;
                case '"' or '\\' or '\'': bytes.Add((byte)e); break;
                case 'x' when i + 2 < body.Length && char.IsAsciiHexDigit(body[i + 1]) && char.IsAsciiHexDigit(body[i + 2]):
                    bytes.Add(Convert.ToByte(body.Substring(i + 1, 2), 16));
                    i += 2;
                    break;
                case 'x':
                    return "\\x takes two hex digits (\\x41)";
                default:
                    return $"'\\{e}' is not an escape: use \\n \\t \\\" \\\\ \\' or \\xNN";
            }
        }

        Flush(plain, bytes);
        return null;
    }

    private static void Flush(StringBuilder plain, List<byte> bytes)
    {
        bytes.AddRange(Encoding.UTF8.GetBytes(plain.ToString()));
        plain.Clear();
    }
}
