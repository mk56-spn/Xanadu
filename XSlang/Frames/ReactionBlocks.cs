namespace XSlang.Frames;

/// <summary>One reaction block parsed inside a <c>scene</c> entity or a <c>prefab</c>.</summary>
/// <param name="Kind"><c>when</c>, <c>always</c>, <c>on</c>, or <c>each</c>.</param>
/// <param name="Header">Condition for <c>when</c>, event type for <c>on</c>, optional span name for <c>each</c>, null for <c>always</c>.</param>
/// <param name="Body">Raw body text (inside <c>{ … }</c> for when/always/on, or statement text after <c>:</c> for each).</param>
public sealed record ReactionBlock(string Kind, string? Header, string Body, Span At, int Line);

/// <summary>Parses <c>when</c>, <c>always</c>, <c>on</c> and <c>each letter</c> blocks inside scenes and prefabs.</summary>
internal static class ReactionBlocks
{
    internal static bool Ahead(Cursor cursor)
    {
        Token t = cursor.Peek();
        if (!t.IsWord) return false;
        return t.Text == "when" && cursor.Peek(1).Is("(")
            || t.Text == "always" && cursor.Peek(1).Is("{")
            || t.Text == "on" && cursor.Peek(1).IsWord
            || t.Text == "each" && cursor.Peek(1).Is("letter");
    }

    internal static ReactionBlock Parse(Cursor cursor)
    {
        Token first = cursor.Peek();
        if (first.Is("when"))
        {
            cursor.Expect("when");
            int from = cursor.At;
            cursor.Expect("(");
            int depth = 1;
            while (depth > 0)
            {
                if (cursor.At >= cursor.Tokens.Count) throw cursor.Error(first, "unclosed '(' in when condition");
                Token tk = cursor.Take();
                if (tk.Is("(")) depth++;
                else if (tk.Is(")")) depth--;
            }
            string cond = cursor.Text(from + 1, cursor.At - 1).Trim();
            (string body, int end) = ReadBraced(cursor, first, "when");
            return new ReactionBlock("when", cond, body, new Span(first.Start, end), first.Line);
        }
        if (first.Is("always"))
        {
            cursor.Expect("always");
            (string body, int end) = ReadBraced(cursor, first, "always");
            return new ReactionBlock("always", null, body, new Span(first.Start, end), first.Line);
        }
        if (first.Is("on"))
        {
            cursor.Expect("on");
            string ev = cursor.Type();
            (string body, int end) = ReadBraced(cursor, first, "on");
            return new ReactionBlock("on", ev, body, new Span(first.Start, end), first.Line);
        }
        cursor.Expect("each");
        cursor.Expect("letter");
        string? span = cursor.Accept("in") ? cursor.Name() : null;
        cursor.Expect(":");
        int bodyFrom = cursor.At;
        while (cursor.At < cursor.Tokens.Count && !cursor.Peek().Is(";")) cursor.Take();
        string text = cursor.Text(bodyFrom, cursor.At).Trim();
        int semiEnd = cursor.Peek().End;
        cursor.Expect(";");
        return new ReactionBlock("each", span, text, new Span(first.Start, semiEnd), first.Line);
    }

    private static (string Body, int End) ReadBraced(Cursor cursor, Token first, string kind)
    {
        cursor.Expect("{");
        int start = cursor.At, depth = 1;
        while (depth > 0)
        {
            if (cursor.At >= cursor.Tokens.Count) throw cursor.Error(first, $"unclosed '{{' in {kind} block");
            Token tk = cursor.Take();
            if (tk.Is("{")) depth++;
            else if (tk.Is("}")) depth--;
        }
        return (cursor.Text(start, cursor.At - 1), cursor.Tokens[cursor.At - 1].End);
    }
}
