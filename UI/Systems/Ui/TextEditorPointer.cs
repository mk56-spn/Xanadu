using Friflo.Engine.ECS;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// What a pointer gesture does to a text editor once the place it hit is known: the canvas editor's
/// (<see cref="TextEditorInputSystem"/> hit-tests it) and a Spine world's (<see cref="TextEditorWorld"/>) alike.
/// </summary>
internal static class TextEditorPointer
{
    /// <summary>A second click on the same place within this long selects the word.</summary>
    private const float DoubleClick = 0.4f;

    /// <summary>
    /// Applies the events a Spine world sent for its editor; returns whether one focused it (true) or a press outside
    /// its area, at <paramref name="pressed"/>, unfocused it (false).
    /// </summary>
    public static bool? Apply(Entity entity, ref TextEditor editor, TextEditorWorld world, Vector2? pressed, float clock, ref bool breaksRun)
    {
        bool? focus = null;
        TextBuffer buffer = editor.Buffer;
        TextEditorLayout layout = editor.Layout;
        if (pressed is { } point)
        {
            if (!layout.Area.HasPoint(point))
                focus = false;
            else
                world.Swallows = entity.Requests(new TextPressed(buffer, point));
        }

        while (world.Events.TryDequeue(out TextPointerEvent did))
        {
            int line = Math.Clamp(did.Line, 0, buffer.Lines.Count - 1);
            (int Line, int Column) hit = (line, did.Note ? Math.Max(0, layout.Decorate(buffer, line).Mark?.Underline ?? 0) : layout.ColumnAt(buffer, line, did.Visual));
            switch (did.Action)
            {
                case TextPointerAction.Press when world.Swallows:
                    (world.Swallows, editor.Dragging) = (false, false);
                    focus = breaksRun = true;
                    break;
                case TextPointerAction.Press when !did.Note && hit.Column < TextIndent.Of(buffer.Lines[line]) && FixIndent(editor, line):
                    focus = breaksRun = true;
                    break;
                case TextPointerAction.Press:
                    breaksRun |= Press(ref editor, hit, clock, did.Shift, did.Alt, did.Ctrl);
                    focus = true;
                    break;
                case TextPointerAction.Drag when editor.Dragging && !did.Note:
                    Drag(ref editor, hit, layout.ColumnAt(buffer, line, did.Visual, pastEnd: true));
                    break;
                case TextPointerAction.Release:
                    (editor.Dragging, editor.Box) = (false, null);
                    break;
                case TextPointerAction.Fold:
                    layout.ToggleFold(buffer, line);
                    focus = breaksRun = true;
                    break;
                case TextPointerAction.Zoom:
                    TextEditors.Zoom(entity, Math.Sign(did.Visual));
                    break;
                case TextPointerAction.Middle when !did.Note:
                    Middle(entity, buffer, hit);
                    focus = breaksRun = true;
                    break;
                case TextPointerAction.Secondary:
                    Secondary(buffer, hit);
                    focus = breaksRun = true;
                    break;
            }
        }

        return focus;
    }

    /// <summary>A press on the text: places the caret, selects a word or line on quick repeats, or starts a box or another caret with Alt; true when it ends a typing run.</summary>
    public static bool Press(ref TextEditor editor, (int Line, int Column) hit, float clock, bool shift, bool alt, bool ctrl)
    {
        TextBuffer buffer = editor.Buffer;
        bool quick = clock - editor.LastClick < DoubleClick && editor.LastClickAt == hit;
        // A fourth click starts over rather than reselecting the line.
        editor.Clicks = quick && editor.Clicks < 3 ? editor.Clicks + 1 : 1;
        if (editor.Clicks == 1 && TextEditorCarets.Click(ref editor, hit, alt, shift))
        {
            // Alt held on: the drag is a box.
            (editor.Dragging, editor.Box) = (alt && !shift, alt && !shift ? (hit, hit) : null);
            editor.LastClick = -1;
            return true;
        }

        switch (editor.Clicks)
        {
            case 3:
                buffer.SelectLine(hit.Line);
                break;
            case 2:
                buffer.SelectWord(hit.Line, hit.Column);
                break;
            default:
                buffer.Place(hit.Line, hit.Column, extend: shift);
                break;
        }

        editor.LastClick = clock;
        editor.LastClickAt = hit;
        editor.Dragging = true;
        if (editor.Clicks == 1 && ctrl && editor.Layout.Editor.Requests(new TextCtrlClicked(buffer)))
        {
            editor.Dragging = false;
            editor.LastClick = -1;
        }

        return false;
    }

    /// <summary>A drag on to <paramref name="to"/> (<paramref name="corner"/> its column past the line's end too): a box with Alt, whole words or lines after a double or triple click.</summary>
    public static void Drag(ref TextEditor editor, (int Line, int Column) to, int corner)
    {
        TextBuffer buffer = editor.Buffer;
        if (editor.Box is var (from, was))
        {
            if ((to.Line, corner) == was)
                return;
            editor.Box = (from, (to.Line, corner));
            TextEditorCarets.Box(ref editor, from, (to.Line, corner));
        }
        else if (editor.Clicks > 1)
            buffer.SelectUnits(editor.LastClickAt, to, lines: editor.Clicks == 3);
        else if (to != (buffer.Line, buffer.Column))
            buffer.Place(to.Line, to.Column, extend: true);
    }

    /// <summary>A right press puts the caret where it lands (a selection it lands in stays), so a menu on the editor acts there.</summary>
    public static void Secondary(TextBuffer buffer, (int Line, int Column) spot)
    {
        if (!buffer.HasSelection || spot.CompareTo(buffer.Selection.Start) < 0 || spot.CompareTo(buffer.Selection.End) > 0)
            buffer.Place(spot.Line, spot.Column);
    }

    /// <summary>A middle press goes where a Ctrl+click would.</summary>
    public static void Middle(Entity editor, TextBuffer buffer, (int Line, int Column) spot)
    {
        buffer.Place(spot.Line, spot.Column);
        editor.Requests(new TextCtrlClicked(buffer));
    }

    /// <summary>A press on the marked indent of a line off the steps moves its text to where it belongs; false for any other line.</summary>
    public static bool FixIndent(in TextEditor editor, int line)
    {
        TextBuffer buffer = editor.Buffer;
        if (editor.ReadOnly || !TextIndent.Misaligned(buffer.Lines[line]))
            return false;
        int wanted = editor.Layout.Editor.WantedIndent(buffer, line);
        buffer.Reindent(line, wanted);
        buffer.Place(line, wanted);
        return true;
    }
}
