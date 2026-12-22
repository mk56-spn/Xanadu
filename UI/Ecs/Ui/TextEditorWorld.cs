using System.Collections.Generic;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>What the pointer did in a text editor a Spine world draws.</summary>
public enum TextPointerAction { Press = 1, Drag, Release, Fold, Zoom, Secondary, Middle }

/// <summary>
/// A pointer event of a text editor a Spine world draws: the line, the column nearest the pointer as drawn (inlays
/// counted; a zoom's steps), whether it was on the note under the line, and the modifiers held.
/// </summary>
public readonly record struct TextPointerEvent(TextPointerAction Action, int Line, int Visual, bool Note, bool Shift, bool Ctrl, bool Alt);

/// <summary>
/// A text editor's other end when a Spine world draws it (<c>ui.ui2d_code</c>): the world scrolls, hit-tests and draws;
/// its pointer events are applied to the text by <c>TextEditorInputSystem</c>, and its scroll is copied into
/// <see cref="TextEditorLayout.Scroll"/>.
/// </summary>
public sealed class TextEditorWorld
{
    /// <summary>Pointer events not applied yet, oldest first.</summary>
    public Queue<TextPointerEvent> Events { get; } = new();

    /// <summary>The character under the pointer and the top and bottom of its row; null off the text.</summary>
    public (int Line, int Column, float Top, float Bottom)? Hovered { get; set; }

    /// <summary>The owner took the press under way (a popup over the text), so its event is dropped.</summary>
    public bool Swallows { get; set; }
}
