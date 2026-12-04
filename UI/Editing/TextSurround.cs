using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Ui.Editing;

/// <summary>
/// IntelliJ's Surround With (Ctrl+Alt+T): a statement round the selected lines (the caret's line without a selection),
/// which move in a step, the caret where the <c>$</c> stands; or a call round the selected text (the word at the caret
/// without one). Braces go on lines of their own, as the code here writes them.
/// </summary>
public static class TextSurround
{
    /// <summary>One way to surround: lines before and after the body (a statement), or text before and after it (a call).</summary>
    public sealed record Wrap(string Name, string[] Head, string[] Tail, bool Statement);

    public static readonly IReadOnlyList<Wrap> All =
    [
        new("if", ["if ($)", "{"], ["}"], true),
        new("if / else", ["if ($)", "{"], ["}", "else", "{", "}"], true),
        new("for", ["for (int i = 0; i < $; i++)", "{"], ["}"], true),
        new("{ } block", ["{$"], ["}"], true),
        new("( )", ["("], [")"], false),
        new("saturate", ["saturate("], [")"], false),
        new("abs", ["abs("], [")"], false),
        new("normalize", ["normalize("], [")"], false),
        new("length", ["length("], [")"], false),
        new("frac", ["frac("], [")"], false),
        new("sqrt", ["sqrt("], [")"], false),
        new("float3", ["float3("], [")"], false),
        new("smoothstep(0, 1, …)", ["smoothstep(0.0, 1.0, "], [")"], false),
    ];

    /// <summary>Surrounds the selection (or the caret's line or word) in <paramref name="buffer"/> with <paramref name="wrap"/>.</summary>
    public static void Apply(TextBuffer buffer, Wrap wrap)
    {
        if (wrap.Statement)
            Lines(buffer, wrap);
        else
            Call(buffer, wrap);
    }

    private static void Lines(TextBuffer buffer, Wrap wrap)
    {
        ((int Line, int Column) start, (int Line, int Column) end) = buffer.HasSelection ? buffer.Selection : ((buffer.Line, 0), (buffer.Line, 0));
        int first = start.Line, last = end.Line > first && end.Column == 0 ? end.Line - 1 : end.Line;
        string indent = new(' ', TextIndent.Of(buffer.Lines[first])), step = new(' ', TextBuffer.Indent);
        int caretLine = Array.FindIndex(wrap.Head, line => line.Contains('$'));
        int caretColumn = indent.Length + wrap.Head[caretLine].IndexOf('$');
        IEnumerable<string> body = Enumerable.Range(first, last - first + 1).Select(line => buffer.Lines[line].Length == 0 ? "" : step + buffer.Lines[line]);
        string text = string.Join('\n', [.. wrap.Head.Select(line => indent + line.Replace("$", "")), .. body, .. wrap.Tail.Select(line => indent + line)]);
        buffer.Place(first, 0);
        buffer.Place(last, buffer.Lines[last].Length, extend: true);
        buffer.Insert(text);
        buffer.Place(first + caretLine, caretColumn);
    }

    private static void Call(TextBuffer buffer, Wrap wrap)
    {
        if (!buffer.HasSelection)
            buffer.SelectWord(buffer.Line, buffer.Column);
        if (!buffer.HasSelection)
            return;
        buffer.Insert(wrap.Head[0] + buffer.SelectedText + wrap.Tail[0]);
    }
}
