using System.Text;

namespace XSlang;

/// <summary>
/// Plain Slang out of a parsed file. Lines never move: whatever is cut is replaced by text with the same line breaks,
/// so Slang's errors in the plain Slang land on the <c>.xs</c> line without a <c>#line</c> for every item.
/// </summary>
public static class Emit
{
    /// <summary>
    /// The file's plain Slang: its Slang items as written, a top-level <c>const</c> as <c>static const</c>, and every XSlang
    /// item (declarations, systems, uses) blanked. What replaces those is the target's (Xanadu's back end, from the program).
    /// </summary>
    public static string Plain(XsFile file)
    {
        var spans = new List<(Span At, string Text)>();
        int tok = 0;
        foreach (Item item in file.Items)
        {
            if (item is SlangItem)
            {
                while (tok < file.Tokens.Count && file.Tokens[tok].Start < item.At.Start)
                    tok++;
                Token first = tok < file.Tokens.Count && file.Tokens[tok].Start == item.At.Start
                    ? file.Tokens[tok]
                    : file.Tokens.First(token => token.Start == item.At.Start);
                if (first.Is("const"))
                    spans.Add((new Span(first.Start, first.End), "static const"));
                continue;
            }

            spans.Add((item.At, Blank(file.Text.AsSpan(item.At.Start, item.At.End - item.At.Start))));
        }

        return Replaced(file.Text, spans);
    }

    /// <summary>Text the same height as <paramref name="text"/>: its line breaks, nothing else.</summary>
    public static string Blank(string text) => Blank(text.AsSpan());

    private static string Blank(ReadOnlySpan<char> text) => new('\n', text.Count('\n'));

    /// <summary><paramref name="text"/> with each span replaced; spans don't overlap.</summary>
    public static string Replaced(string text, IEnumerable<(Span At, string Text)> spans)
    {
        var built = new StringBuilder(text.Length);
        int at = 0;
        foreach (var (span, with) in spans.OrderBy(span => span.At.Start))
        {
            built.Append(text, at, span.Start - at).Append(with);
            at = span.End;
        }

        return built.Append(text, at, text.Length - at).ToString();
    }

    /// <summary>
    /// A system's body as plain Slang: each XSlang statement in it replaced by what <paramref name="lower"/> makes of it
    /// (given the statement and its text), padded to its own height.
    /// </summary>
    public static string Body(XsFile file, SystemItem system, Func<Statement, string, string> lower)
    {
        string body = system.Body.Of(file.Text);
        IEnumerable<(Span, string)> spans = system.Statements.Select(statement =>
        {
            string written = statement.At.Of(file.Text);
            string lowered = lower(statement, written);
            int pad = written.Count(c => c == '\n') - lowered.Count(c => c == '\n');
            return (new Span(statement.At.Start - system.Body.Start, statement.At.End - system.Body.Start), lowered + new string('\n', Math.Max(0, pad)));
        });
        return Replaced(body, spans);
    }
}
