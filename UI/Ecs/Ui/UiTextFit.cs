using System.Collections.Generic;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>Fitting text into a width, measured rather than guessed from a character count.</summary>
public static class UiTextFit
{
    private const string Ellipsis = "...";

    /// <summary>The text, cut short with an ellipsis if it is wider than a box of this width.</summary>
    public static string Cut(string text, int fontSize, float width)
    {
        if (Fits(text, fontSize, width))
            return text;

        int length = text.Length;
        while (length > 0 && !Fits(text[..length] + Ellipsis, fontSize, width))
            length--;
        return text[..length] + Ellipsis;
    }

    /// <summary>Breaks the text into lines that each fit a box of this width.</summary>
    public static List<string> Wrap(string text, int fontSize, float width)
    {
        var lines = new List<string>();
        int start = 0;
        while (start < text.Length)
        {
            int end = start + 1;
            while (end < text.Length && Fits(text[start..(end + 1)], fontSize, width))
                end++;
            lines.Add(text[start..end]);
            start = end;
        }
        return lines;
    }

    /// <summary>
    /// Breaks the text into lines at spaces so each fits a box of this width; a
    /// newline starts a new line, keeping the spaces it starts with (indented
    /// code), and a word too long for a line of its own is cut where it runs out of room.
    /// </summary>
    public static List<string> WrapWords(string text, int fontSize, float width)
    {
        var lines = new List<string>();
        foreach (string paragraph in text.Split('\n'))
        {
            string words = paragraph.TrimStart(' ');
            string line = paragraph[..(paragraph.Length - words.Length)];
            bool empty = true;
            foreach (string word in words.Split(' '))
            {
                bool first = empty;
                string joined = first ? line + word : line + " " + word;
                empty = false;
                if (Fits(joined, fontSize, width))
                {
                    line = joined;
                    continue;
                }

                // Only the indent so far: nothing to keep before the word's own line.
                if (!first)
                    lines.Add(line);
                line = word;
                // An empty word (two spaces) has nothing to cut, however narrow the box.
                if (word.Length == 0 || Fits(word, fontSize, width))
                    continue;

                List<string> pieces = Wrap(word, fontSize, width);
                lines.AddRange(pieces.GetRange(0, pieces.Count - 1));
                line = pieces[^1];
            }

            lines.Add(line);
        }

        return lines;
    }

    /// <summary>
    /// Monospaced text broken at spaces into rows of at most <paramref name="fits"/> characters,
    /// rows after the first led by <paramref name="indent"/>; a word longer than a row is cut.
    /// </summary>
    public static List<string> WrapColumns(string text, int fits, string indent = "")
    {
        fits = Math.Max(fits, indent.Length + 1);
        var rows = new List<string>();
        while (text.Length > fits)
        {
            // A space inside the indent is no place to break: cutting there would leave the text as it was, forever.
            int cut = text.LastIndexOf(' ', fits);
            if (cut <= indent.Length)
                cut = fits;
            rows.Add(text[..cut].TrimEnd());
            text = indent + text[cut..].TrimStart();
        }

        rows.Add(text);
        return rows;
    }

    /// <summary>One line's height at this size: wrapped text is this times its line count.</summary>
    public static float LineHeight(int fontSize) => fontSize * UiNode.TextLineHeight;

    /// <summary>How tall the text is once wrapped to this width.</summary>
    public static float WrappedHeight(string text, int fontSize, float width) =>
        WrapWords(text, fontSize, width).Count * LineHeight(fontSize);

    private static bool Fits(string text, int fontSize, float width) =>
        UiNode.Measure(text, fontSize).X <= width;
}
