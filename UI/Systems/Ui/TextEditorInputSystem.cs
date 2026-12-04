using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Edits the focused <see cref="TextEditor"/> with Rider-matching shortcuts: typing, the caret keys (repeating
/// when held), Shift to select, Ctrl+A/C/X/V (whole-line copy/cut with no selection), Ctrl+Z/Ctrl+Shift+Z for
/// undo/redo, Ctrl+Y delete line, Ctrl+D duplicate, Alt+Shift+Up/Down move lines, Shift+Enter / Ctrl+Alt+Enter
/// new line below/above, Ctrl+W / Ctrl+Shift+W extend/shrink selection, Ctrl+Shift+J join lines, Ctrl+Shift+U
/// toggle case, Ctrl+Alt+L reformat, Ctrl+/ and Ctrl+Shift+/ comments, Ctrl+-/= and Ctrl+Shift+-/= folding, Ctrl+Alt+-/= and Ctrl+0 zoom,
/// Ctrl+[/] block bounds, Ctrl+Home/End file bounds, Enter keeping the indent, Tab to the next indent step;
/// Esc, F2/Shift+F2, Ctrl+F4, Shift+F6, Ctrl+B, Ctrl+Shift+M, Ctrl+Space, Ctrl+P, Ctrl+Alt+H/M/N/V, Alt+Enter,
/// Alt/Ctrl+Alt+Left/Right and Ctrl+S go to the owner. The pointer works on every editor: a press focuses the one it lands in (and unfocuses
/// the rest), a click places the caret (with Ctrl, the owner may then go somewhere), a double click selects a word,
/// a drag selects, a press or drag on the overview ruler scrolls there, and the wheel scrolls (Shift sideways, Ctrl zooms). The owner hears keys, typing and presses first.
/// </summary>
public sealed class TextEditorInputSystem(IPointerInputSource pointer, IKeyboardState keyboard) : QuerySystem<TextEditor>
{
    /// <summary>A second click on the same place within this long selects the word.</summary>
    private const float DoubleClick = 0.4f;

    private readonly IPointerInputSource _pointer = pointer;
    private DeliveredPress _press;
    private readonly IKeyboardState _keyboard = keyboard;
    private readonly HeldKeys _keys = new(keyboard, TextEditorShortcuts.Watched);
    private readonly TextSelectionStack _selections = new();

    private bool _wasSecondary;
    private bool _claimed;
    private float _clock;

    protected override void OnUpdate()
    {
        float delta = Tick.deltaTime;
        _clock += delta;
        _keys.Read();

        PointerInput input = _pointer.Read();
        // The press as the input system delivered it, once the GPU said what was under it (PointerDown), so a press on
        // a control over the editor is already that control's; it acts where the button went down.
        bool pressed = _press.Took(Query.Store, out Vector2 at);
        PointerInput pressInput = pressed ? input with { Position = at } : input;
        bool secondary = input.SecondaryPressed && !_wasSecondary;
        _wasSecondary = input.SecondaryPressed;

        bool anyFocused = false;
        foreach (Entity entity in Query.ToEntityList())
        {
            ref TextEditor editor = ref entity.GetComponent<TextEditor>();
            TextEditors.Follow(entity, ref editor);
            TextBuffer buffer = editor.Buffer;
            int version = buffer.Version;
            (int, int) caret = (buffer.Line, buffer.Column);
            bool breaksRun = false, stepped = false, refused = false;

            bool focused = entity.Tags.Has<TextEditorFocused>();
            bool occluded = UiInputHit.IsOccluded(Query.Store, entity);
            // Focus changes are tags, so they wait for the command buffer: a tag moves the component.
            // A press on something over the editor (a menu, debug panel or expanded preview) isn't the editor's and unfocuses it.
            bool blocked = pressed && (occluded || InputSystem.PressedElsewhere(entity));
            if (blocked)
                editor.Dragging = false;
            bool? focus = blocked ? false : Point(ref editor, pressInput, pressed, secondary && !occluded, ref breaksRun);
            if (focus is { } want && want != focused)
            {
                if (want)
                {
                    CommandBuffer.AddTag<TextEditorFocused>(entity.Id);
                    UnfocusTextFields();
                }
                else
                    CommandBuffer.RemoveTag<TextEditorFocused>(entity.Id);
            }

            if (focused)
            {
                anyFocused = true;
                Keys(ref editor, delta, ref breaksRun, ref stepped, ref refused);
                // The owner follows the frame's edits up before they become a step, so what it adds joins it.
                if (!stepped && buffer.Version != version)
                    entity.EmitSignal(new TextEdited(buffer));
            }

            if (!stepped)
                editor.History.After(typing: !breaksRun, delta);

            bool edited = buffer.Version != version;
            bool moved = caret != (buffer.Line, buffer.Column);
            editor.Frame = new TextEditorFrame(edited, moved, stepped, refused);
            if (edited || moved)
            {
                editor.SinceCaretMove = 0;
                editor.Layout.Reveal(buffer, buffer.Line);
            }
            else
                editor.SinceCaretMove += delta;
        }

        // Typing goes to an editor only while one has focus; text fields get it back after.
        if (anyFocused)
            HostPlatform.TextEntry.Claimed = _claimed = true;
        else if (_claimed)
            HostPlatform.TextEntry.Claimed = _claimed = false;
    }

    private void UnfocusTextFields()
    {
        foreach (Entity field in Query.Store.Query().AllTags(Tags.Get<TextFieldFocused>()).ToEntityList())
            CommandBuffer.RemoveTag<TextFieldFocused>(field.Id);
    }

    /// <summary>The pointer's part; returns whether a press focused (true) or unfocused (false) the editor.</summary>
    private bool? Point(ref TextEditor editor, PointerInput input, bool pressed, bool secondary, ref bool breaksRun)
    {
        TextBuffer buffer = editor.Buffer;
        TextEditorLayout layout = editor.Layout;
        if (!input.Pressed)
            (editor.Dragging, editor.Box, editor.Scrubbing) = (false, null, false);

        // A right press puts the caret where it lands (a selection it lands in stays), so a menu on the editor acts there.
        if (secondary && layout.Area.HasPoint(input.Position) && layout.Hit(buffer, input.Position) is { } spot)
        {
            if (!buffer.HasSelection || spot.CompareTo(buffer.Selection.Start) < 0 || spot.CompareTo(buffer.Selection.End) > 0)
                buffer.Place(spot.Line, spot.Column);
            breaksRun = true;
            return true;
        }

        if (pressed)
        {
            if (!layout.Area.HasPoint(input.Position))
                return false;

            if (layout.Editor.Asks(new TextPressed(buffer, input.Position)))
            {
                breaksRun = true;
                return true;
            }

            if (TextEditorView.Ruler(layout.Area).HasPoint(input.Position))
            {
                layout.ScrollToRuler(buffer, input.Position.Y);
                editor.Scrubbing = true;
                breaksRun = true;
                return true;
            }

            if (layout.FoldUnder(buffer, input.Position) is { } fold)
            {
                layout.ToggleFold(buffer, fold);
                breaksRun = true;
                return true;
            }

            if (FixIndent(editor, input.Position))
            {
                breaksRun = true;
                return true;
            }

            if (layout.Hit(buffer, input.Position) is { } hit)
            {
                bool quick = _clock - editor.LastClick < DoubleClick && editor.LastClickAt == hit;
                // A fourth click starts over rather than reselecting the line.
                editor.Clicks = quick && editor.Clicks < 3 ? editor.Clicks + 1 : 1;
                bool shift = input.Shift || _keyboard.IsPressed(Key.Shift), alt = input.Alt || _keyboard.IsPressed(Key.Alt);
                if (editor.Clicks == 1 && TextEditorCarets.Click(ref editor, hit, alt, shift))
                {
                    // Alt held on: the drag is a box.
                    (editor.Dragging, editor.Box) = (alt && !shift, alt && !shift ? (hit, hit) : null);
                    editor.LastClick = -1;
                    breaksRun = true;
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

                editor.LastClick = _clock;
                editor.LastClickAt = hit;
                editor.Dragging = true;
                bool ctrl = input.Ctrl || _keyboard.IsPressed(Key.Ctrl) || _keyboard.IsPressed(Key.Meta);
                if (editor.Clicks == 1 && ctrl && layout.Editor.Asks(new TextCtrlClicked(buffer)))
                {
                    editor.Dragging = false;
                    editor.LastClick = -1;
                }
            }

            return true;
        }
        else if (editor.Scrubbing)
            layout.ScrollToRuler(buffer, input.Position.Y);
        else if (editor.Dragging && layout.Hit(buffer, input.Position, dragging: true) is { } to)
        {
            // An Alt+drag makes a box; after a double or triple click the drag grows by whole words or lines.
            if (editor.Box is var (from, was) && (to.Line, layout.ColumnPastEnd(buffer, to.Line, input.Position.X)) is var corner && corner != was)
            {
                editor.Box = (from, corner);
                TextEditorCarets.Box(ref editor, from, corner);
            }
            else if (editor.Box is not null)
                return null;
            else if (editor.Clicks > 1)
                buffer.SelectUnits(editor.LastClickAt, to, lines: editor.Clicks == 3);
            else if (to != (buffer.Line, buffer.Column))
                buffer.Place(to.Line, to.Column, extend: true);
        }

        return null;
    }

    /// <summary>A press on the marked indent of a line off the steps moves its text to where it belongs.</summary>
    private static bool FixIndent(in TextEditor editor, Vector2 point)
    {
        TextBuffer buffer = editor.Buffer;
        TextEditorLayout layout = editor.Layout;
        if (layout.Hit(buffer, point) is not { } hit)
            return false;
        string line = buffer.Lines[hit.Line];
        if (!TextIndent.Misaligned(line) || point.X >= layout.TextLeft + TextIndent.Of(line) * layout.CharWidth)
            return false;
        int wanted = layout.Editor.WantedIndent(buffer, hit.Line);
        buffer.Reindent(hit.Line, wanted);
        buffer.Place(hit.Line, wanted);
        return true;
    }

    private void Keys(ref TextEditor editor, float delta, ref bool breaksRun, ref bool stepped, ref bool refused)
    {
        TextBuffer buffer = editor.Buffer;
        Entity owner = editor.Layout.Editor;
        bool ctrl = _keyboard.IsPressed(Key.Ctrl) || _keyboard.IsPressed(Key.Meta);
        bool shift = _keyboard.IsPressed(Key.Shift);
        bool alt = _keyboard.IsPressed(Key.Alt);
        ITextEntry entry = HostPlatform.TextEntry;
        string typed = entry.Claimed ? entry.TakeTyped() : "";

        if (TextEditorCarets.Keys(ref editor, _keys, typed, ctrl, shift, alt, delta, ref breaksRun))
            return;
        TextEditorShortcuts.HandleNavigation(editor, _keys, _selections, ctrl, shift, alt);

        if (editor.ReadOnly)
        {
            ReadOnlyKeys(ref editor, delta, typed, ctrl, shift, alt, ref refused);
            return;
        }

        // Undo (Ctrl+Z) and redo (Ctrl+Shift+Z) take the whole frame, so nothing else edits around them.
        if (ctrl && !alt && _keys.Pressed.Contains(Key.Z))
        {
            if (!shift)
                editor.History.Undo();
            else
                editor.History.Redo();
            stepped = true;
            return;
        }

        // Anything typed over a selection replaces it: its own step, not part of a run.
        breaksRun = buffer.HasSelection;

        if (typed.Length > 0 && !ctrl && !alt && !owner.Asks(new TextTyped(buffer, typed)))
            TextPairs.Type(buffer, typed);
        if (ctrl && !shift && !alt && _keys.Pressed.Contains(Key.A))
            buffer.SelectAll();
        if (ctrl && !shift && !alt && (_keys.Pressed.Contains(Key.C) || _keys.Pressed.Contains(Key.X)))
        {
            bool cut = _keys.Pressed.Contains(Key.X);
            if (buffer.HasSelection)
            {
                entry.Clipboard = buffer.SelectedText;
                if (cut)
                {
                    buffer.DeleteSelection();
                    breaksRun = true;
                }
            }
            else
            {
                entry.Clipboard = buffer.CopyOrCutLine(cut);
                if (cut)
                    breaksRun = true;
            }
        }

        if (ctrl && !shift && !alt && _keys.Pressed.Contains(Key.V) && entry.Clipboard is { Length: > 0 } clip)
        {
            buffer.Insert(clip);
            breaksRun = true;
        }

        breaksRun |= TextEditorShortcuts.HandleEditShortcuts(editor, _keys, ctrl, shift, alt);
        breaksRun |= TextEditorShortcuts.ForwardOwnerNavigation(owner, buffer, _keys, ctrl, shift, alt);
        breaksRun |= TextEditorShortcuts.ForwardOwnerEdit(owner, buffer, _keys, ctrl, shift, alt);

        foreach (Key key in TextEditorShortcuts.Repeating)
        {
            if (!_keys.Fires(key, delta))
                continue;
            int version = buffer.Version;
            if (owner.Asks(new TextKey(buffer, key, shift, ctrl, alt)))
            {
                breaksRun |= buffer.Version != version;
                continue;
            }

            breaksRun |= TextEditorShortcuts.Press(editor, key, shift, ctrl, alt);
        }
    }

    /// <summary>Keys for a read-only editor: moves, selecting, copying, folding and navigation go ahead; anything that edits is refused.</summary>
    private void ReadOnlyKeys(ref TextEditor editor, float delta, string typed, bool ctrl, bool shift, bool alt, ref bool refused)
    {
        TextBuffer buffer = editor.Buffer;
        Entity owner = editor.Layout.Editor;
        refused |= typed.Length > 0 && !ctrl && !alt;
        refused |= TextEditorShortcuts.RefusedEdit(_keys, ctrl, shift, alt);
        if (ctrl && !shift && !alt && _keys.Pressed.Contains(Key.A))
            buffer.SelectAll();
        if (ctrl && !shift && !alt && _keys.Pressed.Contains(Key.C))
            HostPlatform.TextEntry.Clipboard = buffer.HasSelection ? buffer.SelectedText : buffer.CopyOrCutLine(cut: false);
        TextEditorShortcuts.ForwardOwnerNavigation(owner, buffer, _keys, ctrl, shift, alt);

        foreach (Key key in TextEditorShortcuts.Repeating)
        {
            if (!_keys.Fires(key, delta))
                continue;
            if (owner.Asks(new TextKey(buffer, key, shift, ctrl, alt)))
                continue;
            if (key is Key.Backspace or Key.Delete or Key.Enter or Key.KpEnter or Key.Tab
                || (alt && shift && key is Key.Up or Key.Down))
            {
                refused = true;
                continue;
            }

            TextEditorShortcuts.Press(editor, key, shift, ctrl, alt);
        }
    }
}
