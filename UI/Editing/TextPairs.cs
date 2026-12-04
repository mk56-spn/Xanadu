using System.Linq;

namespace Xanadu.Ui.Editing;

/// <summary>
/// Brackets and quotes typed in pairs, as IDEs do: an opening one adds its closer after the caret (when nothing but
/// space or a closer follows), a closer typed in front of the same one steps over it, an opening one typed over a
/// selection wraps it, Backspace between an empty pair removes both, and Enter between <c>{</c> and <c>}</c> opens
/// an indented line with the brace on its own line under it.
/// </summary>
public static class TextPairs
{
    private const string Openers = "([{\"", Closers = ")]}\"";

    /// <summary>Types <paramref name="typed"/> at the caret, a character at a time, pairing as it goes.</summary>
    public static void Type(TextBuffer buffer, string typed)
    {
        if (typed.Length != 1)
        {
            buffer.Insert(typed);
            return;
        }

        char c = typed[0];
        int open = Openers.IndexOf(c);
        if (buffer.HasSelection && open >= 0)
        {
            Wrap(buffer, c, Closers[open]);
            return;
        }

        if (!buffer.HasSelection && Closers.Contains(c) && After(buffer) == c && (c != '"' || Inside(buffer)))
        {
            buffer.MoveColumn(1);
            return;
        }

        buffer.Insert(typed);
        if (open >= 0 && !buffer.HasSelection && Opens(buffer, c))
        {
            buffer.Insert(Closers[open].ToString());
            buffer.MoveColumn(-1);
        }
    }

    /// <summary>Backspace: an empty pair round the caret goes whole.</summary>
    public static void Backspace(TextBuffer buffer)
    {
        int open = buffer.HasSelection ? -1 : Openers.IndexOf(Before(buffer) ?? ' ');
        buffer.Backspace();
        if (open >= 0 && After(buffer) == Closers[open])
            buffer.Delete();
    }

    /// <summary>Enter, the new line taking <paramref name="indent"/> spaces; between braces the closer gets a line of its own.</summary>
    public static void Enter(TextBuffer buffer, int indent)
    {
        bool braces = !buffer.HasSelection && Before(buffer) == '{' && After(buffer) == '}';
        int outer = TextIndent.Of(buffer.Lines[buffer.Line]);
        buffer.NewLine(indent: indent);
        if (!braces)
            return;
        (int line, int column) = (buffer.Line, buffer.Column);
        buffer.NewLine(indent: outer);
        // Splitting trimmed the middle line's indent: it goes back, the caret after it.
        buffer.Place(line, 0);
        buffer.Insert(new string(' ', column));
    }

    /// <summary>The selection between <paramref name="open"/> and <paramref name="close"/>, still selected.</summary>
    private static void Wrap(TextBuffer buffer, char open, char close)
    {
        ((int Line, int Column) start, (int Line, int Column) end) = buffer.Selection;
        string text = buffer.SelectedText;
        buffer.Insert(open + text + close);
        buffer.Place(start.Line, start.Column + 1);
        buffer.Place(end.Line, end.Column + (end.Line == start.Line ? 1 : 0), extend: true);
    }

    /// <summary>Whether a closer goes after the opener just typed: nothing but space or a closer follows, and a quote doesn't end a word.</summary>
    private static bool Opens(TextBuffer buffer, char c)
    {
        char? after = After(buffer);
        if (after is { } next && !char.IsWhiteSpace(next) && !")]};,".Contains(next))
            return false;
        if (c != '"')
            return true;
        string line = buffer.Lines[buffer.Line];
        int before = buffer.Column - 2;
        return (before < 0 || !char.IsLetterOrDigit(line[before])) && line.Count(ch => ch == '"') % 2 == 1;
    }

    /// <summary>Whether the caret is inside a string: an odd number of quotes before it.</summary>
    private static bool Inside(TextBuffer buffer) => buffer.Lines[buffer.Line][..buffer.Column].Count(ch => ch == '"') % 2 == 1;

    private static char? Before(TextBuffer buffer) => buffer.Column > 0 ? buffer.Lines[buffer.Line][buffer.Column - 1] : null;

    private static char? After(TextBuffer buffer) =>
        buffer.Column < buffer.Lines[buffer.Line].Length ? buffer.Lines[buffer.Line][buffer.Column] : null;
}
