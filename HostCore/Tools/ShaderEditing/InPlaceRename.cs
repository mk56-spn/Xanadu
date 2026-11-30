using System.Collections.Generic;
using System.Linq;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Shift+F6's rename in place: every place of a name the code declares is boxed and typing into the caret's one changes
/// them all. It ends when the caret leaves the name, or when another place stops holding it (an undo).
/// </summary>
internal sealed class InPlaceRename
{
    /// <summary>A rename under way: the name as it was, as it is now, and its places (the caret's one first).</summary>
    private sealed class Renaming(string original, List<(int Line, int Column)> places)
    {
        public readonly string Original = original;
        public string Name = original;
        public readonly List<(int Line, int Column)> Places = places;
    }

    private Renaming? _rename;

    public bool Active => _rename is not null;

    /// <summary>The name as it is now; null with no rename under way.</summary>
    public string? Name => _rename?.Name;

    public void Stop() => _rename = null;

    /// <summary>Starts renaming the name at (or just before) the caret, if the code declares it; true when it did.</summary>
    public bool Start(TextBuffer buffer)
    {
        _rename = null;
        var found = SlangRename.Find(buffer.Lines, buffer.Line, buffer.Column)
            ?? (buffer.Column > 0 ? SlangRename.Find(buffer.Lines, buffer.Line, buffer.Column - 1) : null);
        if (found is not { } rename)
            return false;
        // The place the caret is in goes first: it is the one typed into.
        int mine = rename.Places.FindIndex(p => p.Line == buffer.Line && p.Column <= buffer.Column && buffer.Column <= p.Column + rename.Name.Length);
        if (mine < 0)
            return false;
        var places = new List<(int Line, int Column)>(rename.Places);
        (places[0], places[mine]) = (places[mine], places[0]);
        _rename = new Renaming(rename.Name, places);
        return true;
    }

    /// <summary>Esc: every place gets the name back as it was.</summary>
    public void PutBack(TextBuffer buffer)
    {
        if (_rename is { } rename)
            Rename(buffer, rename.Original);
    }

    /// <summary>
    /// Once a frame: what was typed into the caret's place goes to all the others, and they are
    /// boxed; the rename ends when the caret leaves the name.
    /// </summary>
    public void Follow(TextBuffer buffer, List<TextCell> boxed)
    {
        if (_rename is not { } rename)
            return;
        (int line, int column) = rename.Places[0];
        string text = line < buffer.Lines.Count ? buffer.Lines[line] : "";
        int end = column;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
            end++;
        if (buffer.Line != line || buffer.Column < column || buffer.Column > end || column > text.Length)
        {
            _rename = null;
            return;
        }

        string typed = text[column..end];
        if (typed != rename.Name)
        {
            // Every other place must still hold the name; when one doesn't (an undo), the rename is over.
            for (int i = 1; i < rename.Places.Count; i++)
            {
                (int l, int c) = rename.Places[i];
                string other = l < buffer.Lines.Count ? buffer.Lines[l] : "";
                int shift = l == line && c > column ? typed.Length - rename.Name.Length : 0;
                if (c + shift + rename.Name.Length > other.Length || string.CompareOrdinal(other, c + shift, rename.Name, 0, rename.Name.Length) != 0)
                {
                    _rename = null;
                    return;
                }
            }

            // The caret's place already holds it; places after it on its line moved with the typing.
            int moved = typed.Length - rename.Name.Length;
            for (int i = 1; i < rename.Places.Count; i++)
            {
                if (rename.Places[i].Line == line && rename.Places[i].Column > column)
                    rename.Places[i] = (line, rename.Places[i].Column + moved);
            }

            string before = rename.Name;
            rename.Name = typed;
            Rewrite(buffer, rename, before, skipFirst: true);
        }

        foreach ((int l, int c) in rename.Places)
        {
            for (int i = 0; i < rename.Name.Length; i++)
                boxed.Add(new TextCell(l, c + i));
        }
    }

    /// <summary>Gives every place the name, the caret's one included.</summary>
    private void Rename(TextBuffer buffer, string name)
    {
        if (_rename is not { } rename || rename.Name == name)
            return;
        string before = rename.Name;
        rename.Name = name;
        Rewrite(buffer, rename, before, skipFirst: false);
    }

    /// <summary>Writes the rename's name over each place that holds <paramref name="before"/>, left to right, keeping later places on a line in step.</summary>
    private static void Rewrite(TextBuffer buffer, Renaming rename, string before, bool skipFirst)
    {
        int moved = rename.Name.Length - before.Length;
        var order = Enumerable.Range(0, rename.Places.Count).OrderBy(i => rename.Places[i].Line).ThenBy(i => rename.Places[i].Column).ToList();
        foreach (int i in order)
        {
            if (skipFirst && i == 0)
                continue;
            (int line, int column) = rename.Places[i];
            buffer.Edit(line, column, column + before.Length, rename.Name);
            // Everything after it on its line, the caret's place too, shifts by the change.
            for (int j = 0; j < rename.Places.Count; j++)
            {
                if (j != i && rename.Places[j].Line == line && rename.Places[j].Column > column)
                    rename.Places[j] = (line, rename.Places[j].Column + moved);
            }
        }
    }
}
