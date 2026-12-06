using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// The call the caret is in: its name (where it starts), its opening bracket, which argument the caret is in (commas
/// at the call's own depth before it) and how many arguments the call has so far.
/// </summary>
public readonly record struct CallAtCaret(string Name, int NameLine, int NameColumn, int OpenLine, int OpenColumn, int Argument, int Arguments);

/// <summary>One signature of a call shown by signature help: the text, each parameter's span in it, and whether it still fits the call.</summary>
public readonly record struct SignatureLine(string Label, IReadOnlyList<(int Start, int End)> Parameters, bool Fits);

/// <summary>
/// Signature help's reading of the text: the call round the caret (<see cref="CallAt"/>) and the signatures of what it
/// calls (<see cref="Lines"/>), from what hovering finds for the name (<see cref="SlangCompletions.Describe"/>): the
/// code's own functions, the library's public ones and Slang's intrinsics, every overload of each.
/// </summary>
public static class SlangSignatures
{
    /// <summary>How far back from the caret a call's opening bracket is looked for.</summary>
    private const int Reach = 4000;

    /// <summary>Words a bracket follows without being a call's.</summary>
    private static readonly HashSet<string> NotCalls = ["if", "for", "while", "switch", "return", "else", "do", "case"];

    /// <summary>
    /// The innermost call whose brackets hold the caret, a bracket that only groups (<c>(a + b)</c>) looked through;
    /// null outside any call, or past a <c>;</c>, <c>{</c> or an index's <c>[</c> on the way out.
    /// </summary>
    public static CallAtCaret? CallAt(IReadOnlyList<string> lines, int line, int column)
    {
        string code = XSlang.Code.Blank(string.Join('\n', lines));
        int at = Offset(lines, line, column);
        if (at < 0)
            return null;
        int depth = 0, commas = 0;
        for (int i = at - 1; i >= 0 && i >= at - Reach; i--)
        {
            char c = code[i];
            if (c is ')' or ']' or '}')
                depth++;
            else if (c is '(' or '[' or '{' && depth > 0)
                depth--;
            else if (c is '[' or '{' || c == ';' && depth == 0)
                return null;
            else if (c == ',' && depth == 0)
                commas++;
            else if (c == '(')
            {
                if (NameBefore(code, i) is { } name && !NotCalls.Contains(code[name..NameEnd(code, name)]))
                {
                    (int nameLine, int nameColumn) = Place(code, name);
                    (int openLine, int openColumn) = Place(code, i);
                    return new CallAtCaret(code[name..NameEnd(code, name)], nameLine, nameColumn, openLine, openColumn, commas,
                        Math.Max(commas + 1, Count(code, i)));
                }

                // A bracket that only groups: the commas counted were inside it.
                commas = 0;
            }
        }

        return null;
    }

    /// <summary>Whether a place is still inside the call whose bracket is at (<paramref name="openLine"/>, <paramref name="openColumn"/>): past it, short of its closer.</summary>
    public static bool Inside(IReadOnlyList<string> lines, int openLine, int openColumn, int line, int column)
    {
        string code = XSlang.Code.Blank(string.Join('\n', lines));
        int open = Offset(lines, openLine, openColumn), at = Offset(lines, line, column);
        if (open < 0 || at <= open || code[open] != '(')
            return false;
        int depth = 0;
        for (int i = open; i < at; i++)
        {
            char c = code[i];
            depth += c is '(' or '[' ? 1 : c is ')' or ']' ? -1 : 0;
            if (depth == 0 || c is ';' or '{' or '}')
                return false;
        }

        return true;
    }

    /// <summary>
    /// The signatures of <paramref name="described"/> (what <see cref="SlangCompletions.Describe"/> gave for the call's
    /// name) that are calls, each with its parameters' spans and whether it takes <paramref name="arguments"/> arguments.
    /// </summary>
    public static List<SignatureLine> Lines(IEnumerable<Completion> described, int argument, int arguments)
    {
        var shown = new List<SignatureLine>();
        foreach (Completion entry in described)
        {
            bool call = entry.Kind is CompletionKind.Function or CompletionKind.Method
                        || entry.Kind == CompletionKind.Type && entry.Detail.StartsWith('(');
            string label = entry.Kind == CompletionKind.Type ? entry.Name + entry.Detail : entry.Header;
            if (!call || shown.Exists(line => line.Label == label))
                continue;
            List<(int Start, int End)> parameters = Parameters(label);
            int count = parameters.Count;
            shown.Add(new SignatureLine(label, parameters, arguments <= Math.Max(count, 1) && (argument < count || count == 0 && argument == 0)));
        }

        return shown;
    }

    /// <summary>Each parameter's span (trimmed) in a signature's first bracket; none for <c>()</c>.</summary>
    public static List<(int Start, int End)> Parameters(string label)
    {
        var spans = new List<(int, int)>();
        int open = label.IndexOf('(');
        if (open < 0)
            return spans;
        int depth = 0, from = open + 1;
        for (int i = open + 1; i < label.Length; i++)
        {
            char c = label[i];
            if (c is '(' or '[' or '<')
                depth++;
            else if (c is ']' or '>')
                depth = Math.Max(0, depth - 1);
            else if (c == ')' && depth-- == 0 || c == ',' && depth == 0)
            {
                int start = from, end = i;
                while (start < end && label[start] == ' ')
                    start++;
                while (end > start && label[end - 1] == ' ')
                    end--;
                if (end > start)
                    spans.Add((start, end));
                if (c == ')')
                    break;
                from = i + 1;
            }
        }

        return spans;
    }

    /// <summary>Where the name in front of a bracket starts (spaces and a generic's <c>&lt;…&gt;</c> skipped); null without one.</summary>
    private static int? NameBefore(string code, int open)
    {
        int i = open - 1;
        while (i >= 0 && char.IsWhiteSpace(code[i]))
            i--;
        if (i >= 0 && code[i] == '>')
        {
            int angles = 0;
            for (; i >= 0; i--)
            {
                angles += code[i] == '>' ? 1 : code[i] == '<' ? -1 : 0;
                if (angles == 0)
                    break;
            }

            i--;
            while (i >= 0 && char.IsWhiteSpace(code[i]))
                i--;
        }

        int end = i + 1;
        while (i >= 0 && (char.IsLetterOrDigit(code[i]) || code[i] == '_'))
            i--;
        return end > i + 1 && !char.IsDigit(code[i + 1]) ? i + 1 : null;
    }

    private static int NameEnd(string code, int start)
    {
        while (start < code.Length && (char.IsLetterOrDigit(code[start]) || code[start] == '_'))
            start++;
        return start;
    }

    /// <summary>How many arguments the call opened at <paramref name="open"/> has, up to its closing bracket or where it stops.</summary>
    private static int Count(string code, int open)
    {
        int depth = 0, commas = 0;
        bool any = false;
        for (int i = open + 1; i < code.Length; i++)
        {
            char c = code[i];
            if (c is '(' or '[')
                depth++;
            else if (c is ')' or ']' && depth-- == 0 || c is ';' or '{' or '}')
                break;
            else if (c == ',' && depth == 0)
                commas++;
            any |= !char.IsWhiteSpace(c);
        }

        return any ? commas + 1 : 0;
    }

    /// <summary>The offset of a line and column; -1 off the lines.</summary>
    private static int Offset(IReadOnlyList<string> lines, int line, int column)
    {
        if (line < 0 || line >= lines.Count)
            return -1;
        int offset = 0;
        for (int l = 0; l < line; l++)
            offset += lines[l].Length + 1;
        return offset + Math.Clamp(column, 0, lines[line].Length);
    }

    /// <summary>The line and column of an offset.</summary>
    private static (int Line, int Column) Place(string code, int offset)
    {
        int start = code.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        if (offset == 0)
            start = 0;
        return (code.AsSpan(0, start).Count('\n'), offset - start);
    }
}
