using System.Text;

namespace XSlang.Compiler;

/// <summary>
/// Rewrites every <c>return</c> in a lowered system body so its write-back statements run first: an early return
/// writes <c>inout</c> and <c>out</c> columns and a relation row back just as falling off the body's end does.
/// </summary>
public static class SpineReturns
{
    /// <summary><paramref name="code"/> with <paramref name="writeBack"/> (one line of statements, may be empty) before every return.</summary>
    public static string Rewrite(string code, string writeBack)
    {
        if (writeBack.Length == 0 || !code.Contains("return", StringComparison.Ordinal))
            return code;
        List<Token> tokens = Lexer.Read(code, "<spine-returns>");
        var edits = new List<(int At, string Text)>();
        for (int k = 0; k < tokens.Count; k++)
        {
            Token tok = tokens[k];
            if (!tok.IsWord || tok.Text != "return" || (k > 0 && tokens[k - 1].Is(".")))
                continue;
            int semi = -1, depth = 0;
            for (int at = k + 1; at < tokens.Count; at++)
            {
                Token t = tokens[at];
                if (depth == 0 && t.Is(";"))
                {
                    semi = at;
                    break;
                }
                if (t.Kind == TokenKind.Punct)
                    depth += t.Text is "(" or "[" or "{" ? 1 : t.Text is ")" or "]" or "}" ? -1 : 0;
            }
            if (semi < 0)
                continue;
            edits.Add((tok.Start, "{ " + writeBack + " "));
            edits.Add((tokens[semi].End, " }"));
        }
        if (edits.Count == 0)
            return code;
        var sb = new StringBuilder(code.Length + edits.Count * (writeBack.Length + 8));
        int pos = 0;
        foreach ((int at, string text) in edits)
        {
            sb.Append(code, pos, at - pos).Append(text);
            pos = at;
        }
        return sb.Append(code, pos, code.Length - pos).ToString();
    }
}
