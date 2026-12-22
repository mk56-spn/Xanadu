using System.Text;

namespace XSlang;

/// <summary>
/// A module's declarations without its functions' bodies: all another file can name of it, and a fraction of its words, so
/// an editor can read every module a file uses beside it on each change. A body leaves its room behind (its line breaks, and
/// spaces before what closes it), so every name left is at the line and column it has in the file.
/// </summary>
public static class ModuleOutline
{
    /// <summary>The components, tags and links every program has, as a module (<see cref="Frames.FrameEngine"/>).</summary>
    public static string Engine => Frames.FrameEngine.Source;

    /// <summary><paramref name="text"/> with each top-level function's body emptied.</summary>
    public static string Of(string text)
    {
        List<Token> tokens = Lexer.Read(text, "outline", []);
        var kept = new StringBuilder(text.Length);
        int from = 0, depth = 0, body = -1;
        for (int k = 0; k < tokens.Count; k++)
        {
            if (tokens[k].Is("{"))
            {
                if (depth++ == 0 && k > 0 && tokens[k - 1].Is(")"))
                {
                    kept.Append(text, from, tokens[k].End - from);
                    body = tokens[k].End;
                }
            }
            else if (tokens[k].Is("}") && depth > 0 && --depth == 0 && body >= 0)
            {
                from = tokens[k].Start;
                Blank(kept, text.AsSpan(body, from - body));
                body = -1;
            }
        }

        return body >= 0 ? kept.Append('}').ToString() : kept.Append(text, from, text.Length - from).ToString();
    }

    /// <summary>The room <paramref name="body"/> took: its line breaks, then its last line's width in spaces.</summary>
    private static void Blank(StringBuilder kept, ReadOnlySpan<char> body)
    {
        int last = body.LastIndexOf('\n');
        kept.Append('\n', body.Count('\n')).Append(' ', body.Length - last - 1);
    }
}
