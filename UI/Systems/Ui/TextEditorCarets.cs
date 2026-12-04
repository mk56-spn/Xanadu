using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Rider's multiple carets for <see cref="TextEditorInputSystem"/>: Alt+J selects the word at the caret, then adds the
/// next place of the selection as another caret; Alt+Shift+J takes the last one away; Ctrl+Alt+Shift+J selects every
/// place at once; Ctrl+Alt+Up/Down add a caret on the line above or below; Alt+click adds or takes away a caret, and
/// Alt+Shift+click puts one on every line from the caret down to the click (a column). While there is more than one,
/// typing, Backspace, Delete, Enter, Tab, the caret keys, Home/End, copy, cut and paste work at every caret (a paste of
/// as many lines as there are carets puts one at each); Esc, a click or any other edit goes back to one caret.
/// </summary>
internal static class TextEditorCarets
{
    /// <summary>The keys every caret takes; any other press goes back to one caret first.</summary>
    private static readonly HashSet<Key> Shared =
    [
        Key.Left, Key.Right, Key.Up, Key.Down, Key.Home, Key.End, Key.Backspace, Key.Delete, Key.Enter, Key.KpEnter, Key.Tab,
        Key.C, Key.X, Key.V, Key.J,
    ];

    /// <summary>The keys for one frame; true when they were all handled here, so the editor's own handling is skipped.</summary>
    public static bool Keys(ref TextEditor editor, HeldKeys keys, string typed, bool ctrl, bool shift, bool alt, float delta, ref bool breaksRun)
    {
        TextBuffer buffer = editor.Buffer;
        TextCarets carets = editor.Carets;
        if (alt && keys.Pressed.Contains(Key.J))
        {
            if (ctrl && shift)
                SelectEvery(buffer, carets);
            else if (shift)
                carets.Toggle(buffer, buffer.Line, buffer.Column);
            else
                AddNext(buffer, carets);
            return true;
        }

        if (ctrl && alt && !shift && (keys.Pressed.Contains(Key.Up) || keys.Pressed.Contains(Key.Down)))
        {
            int line = buffer.Line + (keys.Pressed.Contains(Key.Up) ? -1 : 1);
            if (line >= 0 && line < buffer.Lines.Count)
                carets.Toggle(buffer, line, Math.Min(buffer.Column, buffer.Lines[line].Length));
            return true;
        }

        if (!carets.Any(buffer))
            return false;
        if (editor.ReadOnly || keys.Pressed.Contains(Key.Escape))
        {
            carets.Clear();
            return false;
        }

        foreach (Key key in keys.Pressed)
        {
            if (!Shared.Contains(key) || (ctrl && key is Key.J or Key.Tab or Key.Enter or Key.KpEnter) || (alt && key is not Key.J))
            {
                carets.Clear();
                return false;
            }
        }

        Entity owner = editor.Layout.Editor;
        if (typed.Length > 0 && !ctrl && !alt)
            carets.Each(buffer, (b, _) => TextPairs.Type(b, typed));

        ITextEntry entry = HostPlatform.TextEntry;
        if (ctrl && !alt && (keys.Pressed.Contains(Key.C) || keys.Pressed.Contains(Key.X)))
        {
            entry.Clipboard = string.Join('\n', carets.SelectedTexts(buffer));
            if (keys.Pressed.Contains(Key.X))
            {
                carets.Each(buffer, (b, _) => b.DeleteSelection());
                breaksRun = true;
            }
        }

        if (ctrl && !alt && keys.Pressed.Contains(Key.V) && entry.Clipboard is { Length: > 0 } clip)
        {
            string[] lines = clip.TrimEnd('\n').Split('\n');
            bool spread = lines.Length == carets.Extra.Count + 1;
            carets.Each(buffer, (b, i) => b.Insert(spread ? lines[i] : clip));
            breaksRun = true;
        }

        if (!alt && keys.Pressed.Contains(Key.Home))
            carets.Each(buffer, (b, _) => b.Home(shift));
        if (!alt && keys.Pressed.Contains(Key.End))
            carets.Each(buffer, (b, _) => b.End(shift));

        foreach (Key key in TextEditorShortcuts.Repeating)
        {
            if (keys.Fires(key, delta))
                breaksRun |= Press(carets, buffer, owner, key, shift, ctrl);
        }

        return true;
    }

    /// <summary>A repeating key at every caret; true for an edit that is its own undo step.</summary>
    private static bool Press(TextCarets carets, TextBuffer buffer, Entity owner, Key key, bool shift, bool ctrl)
    {
        switch (key)
        {
            case Key.Left or Key.Right when ctrl:
                carets.Each(buffer, (b, _) => b.MoveWord(key == Key.Left ? -1 : 1, shift));
                return false;
            case Key.Left or Key.Right:
                carets.Each(buffer, (b, _) => b.MoveColumn(key == Key.Left ? -1 : 1, shift));
                return false;
            case Key.Up or Key.Down:
                carets.Each(buffer, (b, _) => b.MoveLine(key == Key.Up ? -1 : 1, shift));
                return false;
            case Key.Backspace or Key.Delete when ctrl:
                carets.Each(buffer, (b, _) => b.DeleteWord(key == Key.Backspace ? -1 : 1));
                return true;
            case Key.Backspace:
                carets.Each(buffer, (b, _) => TextPairs.Backspace(b));
                return false;
            case Key.Delete:
                carets.Each(buffer, (b, _) => b.Delete());
                return false;
            case Key.Enter or Key.KpEnter:
                carets.Each(buffer, (b, _) =>
                {
                    b.DeleteSelection();
                    b.NewLine(indent: owner.WantedIndent(b, b.Line));
                });
                return true;
            case Key.Tab when shift:
                carets.Each(buffer, (b, _) => b.OutdentLines());
                return true;
            case Key.Tab:
                carets.Each(buffer, (b, _) => b.IndentLines());
                return false;
        }

        return false;
    }

    /// <summary>Alt+J: the word at the caret first; once something is selected, its next place (round from the end) as another caret.</summary>
    private static void AddNext(TextBuffer buffer, TextCarets carets)
    {
        if (!buffer.HasSelection)
        {
            buffer.SelectWord(buffer.Line, buffer.Column);
            return;
        }

        if (Places(buffer) is not { Count: > 0 } places)
            return;
        var taken = new HashSet<(int, int)> { buffer.Selection.Start };
        foreach (TextCaret caret in carets.Extra)
            taken.Add(caret.Selection.Start);
        (int Line, int Column) after = buffer.Selection.End;
        int first = places.FindIndex(place => place.Start.CompareTo(after) >= 0);
        for (int step = 0; step < places.Count; step++)
        {
            TextMatch place = places[((first < 0 ? 0 : first) + step) % places.Count];
            if (taken.Contains(place.Start))
                continue;
            carets.Toggle(buffer, place.Line, place.Column + place.Length, place.Start);
            return;
        }
    }

    /// <summary>Ctrl+Alt+Shift+J: every place of the selection (or of the word at the caret) selected, each its own caret.</summary>
    private static void SelectEvery(TextBuffer buffer, TextCarets carets)
    {
        if (!buffer.HasSelection)
            buffer.SelectWord(buffer.Line, buffer.Column);
        (int Line, int Column) own = buffer.Selection.Start;
        if (Places(buffer) is not { } places)
            return;
        foreach (TextMatch place in places)
        {
            if (place.Start != own && !carets.Extra.Any(caret => caret.Selection.Start == place.Start))
                carets.Toggle(buffer, place.Line, place.Column + place.Length, place.Start);
        }
    }

    /// <summary>Every place of the selected text, case and all; null when the selection spans lines.</summary>
    private static List<TextMatch>? Places(TextBuffer buffer)
    {
        if (buffer.Selection.Start.Line != buffer.Selection.End.Line)
            return null;
        var search = new TextSearch { Query = buffer.SelectedText, MatchCase = true };
        return [.. search.Update(buffer)];
    }

    /// <summary>
    /// A click with Alt: adds or takes away a caret there, or with Shift too puts one on every line from the caret to the
    /// click; true when it did. A plain click goes back to one caret.
    /// </summary>
    /// <summary>Alt+drag: a caret on every line from <paramref name="from"/> to <paramref name="to"/>, each selecting between their columns (cut short by a short line).</summary>
    public static void Box(ref TextEditor editor, (int Line, int Column) from, (int Line, int Column) to)
    {
        TextBuffer buffer = editor.Buffer;
        editor.Carets.Clear();
        int step = to.Line >= from.Line ? 1 : -1;
        for (int line = from.Line; ; line += step)
        {
            int length = buffer.Lines[line].Length, anchor = Math.Min(from.Column, length), caret = Math.Min(to.Column, length);
            if (line == from.Line)
            {
                buffer.Place(line, anchor);
                buffer.Place(line, caret, extend: true);
            }
            else
                editor.Carets.Toggle(buffer, line, caret, anchor == caret ? null : (line, anchor));
            if (line == to.Line)
                break;
        }
    }

    public static bool Click(ref TextEditor editor, (int Line, int Column) hit, bool alt, bool shift)
    {
        TextBuffer buffer = editor.Buffer;
        if (!alt)
        {
            editor.Carets.Clear();
            return false;
        }

        if (!shift)
        {
            editor.Carets.Toggle(buffer, hit.Line, hit.Column);
            return true;
        }

        int from = buffer.Line, step = Math.Sign(hit.Line - from);
        for (int line = from + step; step != 0 && line != hit.Line + step; line += step)
            editor.Carets.Toggle(buffer, line, Math.Min(hit.Column, buffer.Lines[line].Length));
        return true;
    }
}
