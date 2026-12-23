using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// XS010, a suggestion (Rider's "invert 'if' to reduce nesting"): an <c>if</c> that could leave early, so the code
/// after it sits a level less nested. Three shapes, each only when its fix can be written out:
/// <list type="bullet">
/// <item>the last statement of a <c>void</c> function or a loop is an <c>if</c> with no <c>else</c> around two or more
/// statements: <c>if (!c) return;</c> (or <c>continue;</c>), then its body;</item>
/// <item>in a function that returns a value, <c>if (c) { …; return a; } return b;</c> at its end:
/// <c>if (!c) return b;</c>, then the body;</item>
/// <item>an <c>if</c> whose block ends by leaving (<c>return</c>, <c>continue</c>, <c>break</c>, <c>discard</c>) has
/// an <c>else</c> it doesn't need: the else's body goes after it; and an <c>else</c> that only leaves, after a longer
/// <c>if</c>, goes first: <c>if (!c) return b;</c>, then the if's body.</item>
/// </list>
/// A frame list's ifs are let be: a list holds only calls, ifs, switches and fors, so there is no <c>return</c> to
/// leave it by (Docs/xslang/frame-lists.md §5.2).
/// Read as text, like the rest of the lint: an <c>if</c> with code before it on its line, an <c>else if</c> chain or a
/// block not on lines of its own is let be.
/// </summary>
public static partial class SlangEarlyReturn
{
    [GeneratedRegex(@"(?<![\w#])if\s*\(")]
    private static partial Regex IfKeyword();

    [GeneratedRegex(@"^(?:return|continue|break|discard)\b")]
    private static partial Regex Jump();

    [GeneratedRegex(@"([A-Za-z_]\w*)\s+[A-Za-z_]\w*\s*(?:<[^<>(){};]*>)?\s*$")]
    private static partial Regex FunctionHead();

    /// <summary>A rewrite of the text from <see cref="From"/> to <see cref="To"/>.</summary>
    private readonly record struct Rewrite(int From, int To, string Text, string Title, string Message);

    private enum Owner { Other, Loop, VoidFunction, Function }

    /// <summary>A branch of an if: a block (its braces at <see cref="Start"/> and <see cref="End"/> - 1) or one statement.</summary>
    private readonly record struct Branch(int Start, int End, bool Block);

    public static IEnumerable<SlangProblem> Check(string source)
    {
        string code = SlangShadeParser.BlankComments(source);
        foreach (Match keyword in IfKeyword().Matches(code))
        {
            if (Find(source, code, keyword.Index) is not { } found)
                continue;
            (int line, int column) = Place(source, keyword.Index);
            yield return new SlangProblem(line + 1, column + 1, $"XS010 · {found.Message}", SlangSeverity.Suggestion, SlangRule.EarlyReturn);
        }
    }

    /// <summary>The fix for the <c>if</c> at a 0-based line and column, or null when it no longer offers one.</summary>
    public static SlangFix? Fix(IReadOnlyList<string> lines, int line, int column)
    {
        string source = string.Join('\n', lines);
        int at = column;
        for (int i = 0; i < line; i++)
            at += lines[i].Length + 1;
        string code = SlangShadeParser.BlankComments(source);
        if (at < 0 || at >= code.Length || !IfKeyword().Match(code, at).Success || IfKeyword().Match(code, at).Index != at
            || Find(source, code, at) is not { } found)
            return null;
        (int fromLine, int fromColumn) = Place(source, found.From);
        (int toLine, int toColumn) = Place(source, found.To);
        return new SlangFix(found.Title, [new SlangEdit(fromLine, fromColumn, toColumn, found.Text, toLine)]);
    }

    private static Rewrite? Find(string source, string code, int at)
    {
        int lineStart = code.LastIndexOf('\n', Math.Max(0, at - 1)) + 1;
        string indent = source[lineStart..at];
        // Only an if on a line of its own that starts a statement: not the braceless body of a for, an if or an else.
        string before = code[..at].TrimEnd();
        if (indent.Trim().Length > 0 || (before.Length > 0 && before[^1] is not (';' or '{' or '}')))
            return null;

        int open = code.IndexOf('(', at);
        int close = Close(code, open, '(', ')');
        if (close < 0 || code[(open + 1)..close].Contains('\n'))
            return null;
        string condition = source[(open + 1)..close].Trim();
        if (Next(code, close + 1) is not { } then || SlangFrameLists.Holds(code, at))
            return null;

        int after = Skip(code, then.End);
        Branch? otherwise = null;
        if (Regex.IsMatch(code.AsSpan(after), @"^else\b"))
        {
            int elseAt = Skip(code, after + 4);
            if (Regex.IsMatch(code.AsSpan(elseAt), @"^if\b") || Next(code, after + 4) is not { } branch)
                return null;
            otherwise = branch;
            after = Skip(code, branch.End);
        }

        if (otherwise is { } other)
            return WithElse(source, code, at, indent, condition, then, other);
        if (!then.Block || Statements(code, then) < 2 || Body(source, code, then, indent) is not { } body)
            return null;

        string unit = body.Unit;
        Owner owner = OwnerOf(code, at);
        if (after < code.Length && code[after] == '}' && owner is Owner.Loop or Owner.VoidFunction)
        {
            string jump = owner == Owner.Loop ? "continue" : "return";
            return new Rewrite(at, then.End, $"if ({Not(condition)})\n{indent}{unit}{jump};\n{body.Text}",
                $"invert if: {jump} early", $"invert this if to {jump} early and take its body a level out");
        }

        // if (c) { …; return a; } return b; at a function's end.
        if (owner != Owner.Function || !LastIsJump(code, then, "return") || !Regex.IsMatch(code.AsSpan(after), @"^return\b"))
            return null;
        int end = code.IndexOf(';', after) + 1;
        if (end <= 0 || Skip(code, end) >= code.Length || code[Skip(code, end)] != '}')
            return null;
        string last = source[after..end];
        return new Rewrite(at, end, $"if ({Not(condition)})\n{indent}{unit}{last}\n{body.Text}",
            "invert if: return early", "invert this if to return early and take its body a level out");
    }

    /// <summary>An if with an else: the else dropped when the if leaves, or a lone leaving else put first.</summary>
    private static Rewrite? WithElse(string source, string code, int at, string indent, string condition, Branch then, Branch other)
    {
        if (LastIsJump(code, then, null))
        {
            string rest = other.Block
                ? Body(source, code, other, indent)?.Text ?? ""
                : indent + source[other.Start..other.End].Trim();
            if (rest.Length == 0)
                return null;
            int from = then.End;
            return new Rewrite(from, other.End, "\n" + rest, "drop the else", "this if leaves early already, so its else isn't needed; drop it and take its body a level out");
        }

        if (!then.Block || Statements(code, then) < 2 || !LastIsJump(code, other, null) || Body(source, code, then, indent) is not { } body)
            return null;
        string leave = other.Block ? Inner(source, code, other) : source[other.Start..other.End].Trim();
        if (leave.Contains('\n') || (other.Block && Statements(code, other) != 1))
            return null;
        return new Rewrite(at, other.End, $"if ({Not(condition)})\n{indent}{body.Unit}{leave}\n{body.Text}",
            "invert if: leave early", "invert this if so the else leaves first and the if's body comes a level out");
    }

    /// <summary>The branch starting after <paramref name="from"/>: a block to its closing brace, or one statement to its ;.</summary>
    private static Branch? Next(string code, int from)
    {
        int start = Skip(code, from);
        if (start >= code.Length)
            return null;
        if (code[start] == '{')
        {
            int close = Close(code, start, '{', '}');
            return close < 0 ? null : new Branch(start, close + 1, true);
        }

        if (Regex.IsMatch(code.AsSpan(start), @"^(?:if|for|while|switch|do)\b"))
            return null;
        int end = StatementEnd(code, start);
        return end < 0 ? null : new Branch(start, end + 1, false);
    }

    /// <summary>The block's body, each line a level out (to the if's indent), and the step it was in by.</summary>
    private static (string Text, string Unit)? Body(string source, string code, Branch block, string indent)
    {
        int open = block.Start, close = block.End - 1;
        int first = code.IndexOf('\n', open);
        int last = code.LastIndexOf('\n', close);
        if (first < 0 || first >= last || code[(open + 1)..first].Trim().Length > 0 || code[(last + 1)..close].Trim().Length > 0)
            return null;
        string[] lines = source[(first + 1)..last].Split('\n');
        string? unit = null;
        foreach (string line in lines)
        {
            if (line.Trim().Length == 0)
                continue;
            string lead = line[..(line.Length - line.TrimStart().Length)];
            if (!lead.StartsWith(indent, StringComparison.Ordinal) || lead.Length <= indent.Length)
                return null;
            unit ??= lead[indent.Length..];
            if (!lead.StartsWith(indent + unit, StringComparison.Ordinal))
                return null;
        }

        if (unit is null)
            return null;
        for (int i = 0; i < lines.Length; i++)
            lines[i] = lines[i].Trim().Length == 0 ? "" : indent + lines[i][(indent.Length + unit.Length)..];
        return (string.Join('\n', lines), unit);
    }

    /// <summary>A one-statement block's statement.</summary>
    private static string Inner(string source, string code, Branch block) => source[(block.Start + 1)..(block.End - 1)].Trim();

    /// <summary>How many statements sit right inside a block: its ;s and its nested blocks.</summary>
    private static int Statements(string code, Branch block)
    {
        int count = 0, round = 0, curly = 0;
        for (int i = block.Start + 1; i < block.End - 1; i++)
        {
            char c = code[i];
            if (c == '(') round++;
            else if (c == ')') round--;
            else if (c == '{' && curly++ == 0 && round == 0) count++;
            else if (c == '}') curly--;
            else if (c == ';' && round == 0 && curly == 0) count++;
        }

        return count;
    }

    /// <summary>Whether a branch's last statement leaves (<paramref name="only"/> narrows it to one keyword).</summary>
    private static bool LastIsJump(string code, Branch branch, string? only)
    {
        string text = branch.Block ? code[(branch.Start + 1)..(branch.End - 1)].TrimEnd() : code[branch.Start..branch.End].TrimEnd();
        if (!text.EndsWith(';'))
            return false;
        int depth = 0, start = text.Length - 1;
        for (; start > 0; start--)
        {
            char c = text[start - 1];
            if (c is ')' or ']') depth++;
            else if (c is '(' or '[') depth--;
            else if (depth == 0 && c is ';' or '{' or '}') break;
        }

        Match jump = Jump().Match(text[start..].TrimStart());
        return jump.Success && (only is null || jump.Value == only);
    }

    /// <summary>What the block the if sits in belongs to: a loop, a function (void or not), or something else.</summary>
    private static Owner OwnerOf(string code, int at)
    {
        int depth = 0, brace = at - 1;
        for (; brace >= 0; brace--)
        {
            if (code[brace] == '}') depth++;
            else if (code[brace] == '{' && depth-- == 0) break;
        }

        string before = code[..Math.Max(0, brace)].TrimEnd();
        if (brace < 0 || !before.EndsWith(')'))
            return Owner.Other;
        int open = Open(before, before.Length - 1);
        if (open < 0)
            return Owner.Other;
        string head = before[..open].TrimEnd();
        if (Regex.IsMatch(head, @"\b(?:for|while)$"))
            return Owner.Loop;
        if (Regex.IsMatch(head, @"\b(?:if|switch|else)$") || FunctionHead().Match(head) is not { Success: true } function)
            return Owner.Other;
        return function.Groups[1].Value == "void" ? Owner.VoidFunction : Owner.Function;
    }

    /// <summary>The condition turned round, as plainly as it reads: a comparison flipped, a ! dropped, else a ! put in front.</summary>
    private static string Not(string condition)
    {
        if (condition.StartsWith('!') && Atom(condition[1..].Trim()))
        {
            string inner = condition[1..].Trim();
            return inner.StartsWith('(') && Close(inner, 0, '(', ')') == inner.Length - 1 ? inner[1..^1].Trim() : inner;
        }

        if (Atom(condition))
            return "!" + condition;
        if (TopLevel(condition) is { } split && !split.Mixed && split.Op is { } op)
        {
            string flipped = op switch { "==" => "!=", "!=" => "==", "<" => ">=", ">=" => "<", ">" => "<=", _ => ">" };
            return $"{condition[..split.At].TrimEnd()} {flipped} {condition[(split.At + op.Length)..].TrimStart()}";
        }

        return $"!({condition})";
    }

    /// <summary>A name, a field, a call or an index (or one in brackets): something a ! goes straight in front of.</summary>
    private static bool Atom(string text)
    {
        if (text.StartsWith('(') && Close(text, 0, '(', ')') == text.Length - 1)
            return true;
        int i = 0;
        while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '.'))
            i++;
        if (i == 0)
            return false;
        while (i < text.Length && text[i] is '(' or '[')
        {
            int close = Close(text, i, text[i], text[i] == '(' ? ')' : ']');
            if (close < 0)
                return false;
            i = close + 1;
            while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '.'))
                i++;
        }

        return i == text.Length;
    }

    /// <summary>The one comparison outside brackets, and whether anything else (&amp;&amp;, ||, ?, another comparison, a shift) is there too.</summary>
    private static (int At, string? Op, bool Mixed)? TopLevel(string text)
    {
        int depth = 0, at = -1;
        string? op = null;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '(' or '[') { depth++; continue; }
            if (c is ')' or ']') { depth--; continue; }
            if (depth != 0)
                continue;
            string two = i + 1 < text.Length ? text.Substring(i, 2) : "";
            if (two is "&&" or "||" or "<<" or ">>" || c == '?')
                return (0, null, true);
            string? found = two is "==" or "!=" or "<=" or ">=" ? two : c is '<' or '>' ? c.ToString() : null;
            if (found is null)
                continue;
            if (op is not null)
                return (0, null, true);
            (at, op) = (i, found);
            i += found.Length - 1;
        }

        return (at, op, false);
    }

    private static int Skip(string code, int from)
    {
        while (from < code.Length && char.IsWhiteSpace(code[from]))
            from++;
        return from;
    }

    private static int StatementEnd(string code, int from)
    {
        int depth = 0;
        for (int i = from; i < code.Length; i++)
        {
            if (code[i] is '(' or '[' or '{') depth++;
            else if (code[i] is ')' or ']' or '}' && --depth < 0) return -1;
            else if (code[i] == ';' && depth == 0) return i;
        }

        return -1;
    }

    internal static int Close(string code, int open, char opening, char closing)
    {
        int depth = 0;
        for (int i = open; open >= 0 && i < code.Length; i++)
        {
            if (code[i] == opening) depth++;
            else if (code[i] == closing && --depth == 0) return i;
        }

        return -1;
    }

    private static int Open(string code, int close)
    {
        int depth = 0;
        for (int i = close; i >= 0; i--)
        {
            if (code[i] == ')') depth++;
            else if (code[i] == '(' && --depth == 0) return i;
        }

        return -1;
    }

    /// <summary>A 0-based line and column.</summary>
    private static (int Line, int Column) Place(string text, int index)
    {
        int line = 0, start = 0;
        for (int i = 0; i < index; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                start = i + 1;
            }
        }

        return (line, index - start);
    }
}
