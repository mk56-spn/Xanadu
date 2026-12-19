using Friflo.Engine.ECS;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Rider-matching keyboard shortcuts for <see cref="TextEditorInputSystem"/>: folding, block jumps,
/// extend/shrink selection, delete/duplicate/move/join lines, start line below/above, block comment,
/// case toggle, reformat, copy/cut whole line, and owner-forwarded navigation/refactoring keys.
/// </summary>
internal static class TextEditorShortcuts
{
    public static readonly Key[] Repeating =
    [
        Key.Left, Key.Right, Key.Up, Key.Down, Key.Pageup, Key.Pagedown,
        Key.Backspace, Key.Delete, Key.Enter, Key.KpEnter, Key.Tab,
    ];

    public static readonly Key[] Watched =
    [
        .. Repeating, Key.Home, Key.End, Key.Escape, Key.F2, Key.F4, Key.F6, Key.F7, Key.Space,
        Key.A, Key.B, Key.C, Key.D, Key.H, Key.J, Key.L, Key.M, Key.N, Key.P, Key.S, Key.U, Key.V, Key.W, Key.X, Key.Y, Key.Z,
        Key.Slash, Key.KpDivide, Key.Minus, Key.Equal, Key.KpSubtract, Key.KpAdd, Key.Bracketleft, Key.Bracketright,
        Key.Key0, Key.Kp0,
    ];

    /// <summary>
    /// Folding (Ctrl+-/=, Ctrl+Shift+-/=), zoom (Ctrl+Alt+-/=, Ctrl+0 back), block start/end (Ctrl+[/]),
    /// extend/shrink selection (Ctrl+W / Ctrl+Shift+W), Home/End.
    /// </summary>
    public static void HandleNavigation(in TextEditor editor, HeldKeys keys, TextSelectionStack selections, bool ctrl, bool shift, bool alt)
    {
        TextBuffer buffer = editor.Buffer;

        // Ctrl+- / Ctrl+= folds/opens the block round the caret; Ctrl+Shift+- / = folds/opens all blocks.
        bool minus = keys.Pressed.Contains(Key.Minus) || keys.Pressed.Contains(Key.KpSubtract);
        bool plus = keys.Pressed.Contains(Key.Equal) || keys.Pressed.Contains(Key.KpAdd);

        // Ctrl+Alt+- / Ctrl+Alt+= zooms the code a step out or in; Ctrl+0 gives its first size back.
        if (ctrl && alt && !shift && minus != plus)
            TextEditors.Zoom(editor.Layout.Editor, plus ? 1 : -1);
        if (ctrl && !alt && !shift && (keys.Pressed.Contains(Key.Key0) || keys.Pressed.Contains(Key.Kp0)))
            TextEditors.Zoom(editor.Layout.Editor, 0, reset: true);
        if (ctrl && !alt && (minus || plus))
        {
            TextFolds folds = editor.Layout.Folds(buffer);
            if (shift)
            {
                if (minus)
                    folds.FoldAll();
                else
                    folds.OpenAll();
            }
            else if (folds.BlockAt(buffer.Line) is var block and >= 0 && folds.IsFolded(block) != minus)
                editor.Layout.ToggleFold(buffer, block);
        }

        // Ctrl+[ / Ctrl+] jumps to the start or end of the enclosing code block.
        if (ctrl && !shift && !alt && (keys.Pressed.Contains(Key.Bracketleft) || keys.Pressed.Contains(Key.Bracketright)))
        {
            TextFolds folds = editor.Layout.Folds(buffer);
            if (folds.BlockAt(buffer.Line) is var block and >= 0)
            {
                int target = keys.Pressed.Contains(Key.Bracketleft) ? block : folds.EndOf(block);
                buffer.Place(target, TextIndent.Of(buffer.Lines[target]));
            }
        }

        // Ctrl+W / Ctrl+Shift+W: extend / shrink selection.
        if (ctrl && !alt && keys.Pressed.Contains(Key.W))
        {
            if (shift)
                selections.Shrink(buffer);
            else
                selections.Extend(buffer);
        }

        if (!alt && keys.Pressed.Contains(Key.Home))
        {
            if (ctrl)
                buffer.FileHome(shift);
            else
                buffer.Home(shift);
        }

        if (!alt && keys.Pressed.Contains(Key.End))
        {
            if (ctrl)
                buffer.FileEnd(shift);
            else
                buffer.End(shift);
        }
    }

    /// <summary>The Ctrl+Alt letters the owner answers (hierarchies, refactors); the editor does nothing with them itself.</summary>
    private static readonly Key[] OwnerChords = [Key.H, Key.M, Key.N, Key.V];

    /// <summary>Owner-only navigation keys (work in both editable and read-only editors).</summary>
    public static bool ForwardOwnerNavigation(Entity owner, TextBuffer buffer, HeldKeys keys, bool ctrl, bool shift, bool alt)
    {
        bool took = false;
        if (keys.Pressed.Contains(Key.Escape))
            took |= owner.Requests(new TextKey(buffer, Key.Escape, shift, ctrl, alt));
        if (keys.Pressed.Contains(Key.F2) && !ctrl && !alt)
            took |= owner.Requests(new TextKey(buffer, Key.F2, shift, ctrl, alt));
        if (ctrl && !shift && !alt && keys.Pressed.Contains(Key.F4))
            took |= owner.Requests(new TextKey(buffer, Key.F4, shift, ctrl, alt));
        if (ctrl && !shift && !alt && keys.Pressed.Contains(Key.B))
            took |= owner.Requests(new TextKey(buffer, Key.B, shift, ctrl, alt));
        if (ctrl && shift && !alt && keys.Pressed.Contains(Key.M))
            took |= owner.Requests(new TextKey(buffer, Key.M, shift, ctrl, alt));
        if (ctrl && !shift && !alt && keys.Pressed.Contains(Key.S))
            took |= owner.Requests(new TextKey(buffer, Key.S, shift, ctrl, alt));
        if (alt && !shift && keys.Pressed.Contains(Key.F7))
            took |= owner.Requests(new TextKey(buffer, Key.F7, shift, ctrl, alt));
        if (ctrl && !shift && !alt && keys.Pressed.Contains(Key.P))
            took |= owner.Requests(new TextKey(buffer, Key.P, shift, ctrl, alt));
        foreach (Key chord in OwnerChords)
        {
            if (ctrl && alt && !shift && keys.Pressed.Contains(chord))
                took |= owner.Requests(new TextKey(buffer, chord, shift, ctrl, alt));
        }

        return took;
    }

    /// <summary>Owner-only editing/completion keys (Shift+F6 rename, Ctrl+Space completion).</summary>
    public static bool ForwardOwnerEdit(Entity owner, TextBuffer buffer, HeldKeys keys, bool ctrl, bool shift, bool alt)
    {
        bool took = false;
        if (shift && !ctrl && !alt && keys.Pressed.Contains(Key.F6))
            took |= owner.Requests(new TextKey(buffer, Key.F6, shift, ctrl, alt));
        if (ctrl && !alt && keys.Pressed.Contains(Key.Space))
            took |= owner.Requests(new TextKey(buffer, Key.Space, shift, ctrl, alt));
        return took;
    }

    /// <summary>Whole-line and text-transform Rider shortcuts (Ctrl+Y, Ctrl+D, Ctrl+/, Ctrl+Shift+/, Ctrl+Shift+J, Ctrl+Shift+U, Ctrl+Alt+L).</summary>
    public static bool HandleEditShortcuts(in TextEditor editor, HeldKeys keys, bool ctrl, bool shift, bool alt)
    {
        TextBuffer buffer = editor.Buffer;
        bool breaksRun = false;

        // Ctrl+Y: delete current line (or selected lines).
        if (ctrl && !shift && !alt && keys.Pressed.Contains(Key.Y))
        {
            buffer.DeleteLines();
            breaksRun = true;
        }

        // Ctrl+D: duplicate current line or selection.
        if (ctrl && !shift && !alt && keys.Pressed.Contains(Key.D))
        {
            buffer.Duplicate();
            breaksRun = true;
        }

        // Ctrl+/: toggle line comment; Ctrl+Shift+/: toggle block comment.
        bool slash = keys.Pressed.Contains(Key.Slash) || keys.Pressed.Contains(Key.KpDivide);
        if (ctrl && !alt && slash)
        {
            if (shift)
            {
                buffer.ToggleBlockComment();
                breaksRun = true;
            }
            else if (editor.LineComment is { Length: > 0 } marker)
            {
                buffer.ToggleComment(marker);
                breaksRun = true;
            }
        }

        // Ctrl+Shift+J: join lines.
        if (ctrl && shift && !alt && keys.Pressed.Contains(Key.J))
            breaksRun |= buffer.JoinLines();

        // Ctrl+Shift+U: toggle case.
        if (ctrl && shift && !alt && keys.Pressed.Contains(Key.U))
            breaksRun |= buffer.ToggleCase();

        // Ctrl+Alt+L: reformat / reindent lines.
        if (ctrl && !shift && alt && keys.Pressed.Contains(Key.L))
        {
            Entity owner = editor.Layout.Editor;
            breaksRun |= buffer.ReformatLines((buf, line) => owner.RequestIndent(buf, line));
        }

        return breaksRun;
    }

    /// <summary>Whether an edit shortcut was pressed while the editor is read-only.</summary>
    public static bool RefusedEdit(HeldKeys keys, bool ctrl, bool shift, bool alt)
    {
        bool slash = keys.Pressed.Contains(Key.Slash) || keys.Pressed.Contains(Key.KpDivide);
        if (ctrl && !alt && (keys.Pressed.Contains(Key.Z) || keys.Pressed.Contains(Key.Y) || keys.Pressed.Contains(Key.D)
                             || keys.Pressed.Contains(Key.X) || keys.Pressed.Contains(Key.V) || slash
                             || keys.Pressed.Contains(Key.Space)))
            return true;
        if (ctrl && shift && !alt && (keys.Pressed.Contains(Key.J) || keys.Pressed.Contains(Key.U)))
            return true;
        if (ctrl && alt && !shift && keys.Pressed.Contains(Key.L))
            return true;
        if (shift && !ctrl && !alt && keys.Pressed.Contains(Key.F6))
            return true;
        return false;
    }

    /// <summary>
    /// A repeating key's edit or move. True for an edit that is its own undo step.
    /// Supports Alt+Shift+Up/Down (move lines), Shift+Enter (new line below), Ctrl+Alt+Enter (new line above).
    /// </summary>
    public static bool Press(in TextEditor editor, Key key, bool shift, bool ctrl, bool alt)
    {
        TextBuffer buffer = editor.Buffer;
        switch (key)
        {
            case Key.Up when alt && shift && !ctrl:
                return buffer.MoveLines(-1);
            case Key.Down when alt && shift && !ctrl:
                return buffer.MoveLines(1);
            case Key.Enter or Key.KpEnter when shift && !ctrl && !alt:
                buffer.StartNewLineBelow(editor.Layout.Editor.WantedIndent(buffer, buffer.Line));
                return true;
            case Key.Enter or Key.KpEnter when ctrl && alt && !shift:
                buffer.StartNewLineAbove(editor.Layout.Editor.WantedIndent(buffer, buffer.Line));
                return true;
            case Key.Left or Key.Right or Key.Up or Key.Down when alt:
                return false;
            case Key.Left when ctrl:
                buffer.MoveWord(-1, shift);
                break;
            case Key.Right when ctrl:
                buffer.MoveWord(1, shift);
                break;
            case Key.Backspace when ctrl:
                buffer.DeleteWord(-1);
                return true;
            case Key.Delete when ctrl:
                buffer.DeleteWord(1);
                return true;
            case Key.Left:
                buffer.MoveColumn(-1, shift);
                break;
            case Key.Right:
                buffer.MoveColumn(1, shift);
                break;
            case Key.Up or Key.Down or Key.Pageup or Key.Pagedown:
                int rows = key is Key.Up or Key.Down ? 1 : editor.Layout.VisibleRows;
                int to = editor.Layout.Folds(buffer).Step(buffer.Line, key is Key.Up or Key.Pageup ? -rows : rows, buffer.Lines.Count);
                buffer.MoveLine(to - buffer.Line, shift);
                break;
            case Key.Backspace:
                TextPairs.Backspace(buffer);
                break;
            case Key.Delete:
                buffer.Delete();
                break;
            case Key.Enter or Key.KpEnter when !alt && !ctrl:
                buffer.DeleteSelection();
                TextPairs.Enter(buffer, editor.Layout.Editor.WantedIndent(buffer, buffer.Line));
                return true;
            case Key.Tab when shift:
                buffer.OutdentLines();
                return true;
            case Key.Tab when buffer.HasSelection:
                buffer.IndentLines();
                return true;
            case Key.Tab:
                buffer.IndentLines();
                break;
        }

        return false;
    }
}
