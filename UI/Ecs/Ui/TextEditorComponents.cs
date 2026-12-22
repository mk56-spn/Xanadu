using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// A multi-line text editor: the text, its undo, where it draws, and what its
/// systems keep between frames. It knows nothing about what the text is; an
/// owner that does (a code editor) colours it, adds marks and takes keys first
/// by hearing the signals in <c>TextEditorSignals.cs</c>. <see cref="TextEditors.Create"/> makes one.
/// </summary>
/// <remarks>
/// <c>TextEditorInputSystem</c> turns keys, typing and the pointer into edits
/// for the focused one (<see cref="TextEditorFocused"/>); <c>TextEditorDrawSystem</c>
/// draws every one. Owners read <see cref="Buffer"/> and <see cref="Frame"/> after
/// the systems have run.
/// </remarks>
public struct TextEditor : IComponent
{
    public TextBuffer Buffer;
    public TextHistory History;

    /// <summary>What starts a line comment in this text (<c>//</c>), for Ctrl+/ and folding; null where there are none.</summary>
    public string? LineComment;

    /// <summary>
    /// The owner's own version, written on <see cref="TextVersionDue"/>: it moves whenever what the owner would
    /// prepare or decorate changes for a reason other than the text and the caret (problems from a compile, a
    /// rename), so the editor redraws only when something it draws from moved.
    /// </summary>
    public int OwnerVersion;

    /// <summary>The owner's answer to the last asking signal: it took the key, typing or press itself.</summary>
    public bool Taken;

    /// <summary>The owner's answer to <see cref="TextIndentRequested"/>; null leaves it to the indent steps.</summary>
    public int? Indent;

    /// <summary>
    /// The caret moves, selects and copies, but nothing edits: typing, cutting, pasting, undo and the
    /// editing keys are refused (<see cref="TextEditorFrame.Refused"/>), and the owner never hears them.
    /// </summary>
    public bool ReadOnly;

    /// <summary>The carets beyond the buffer's own (Alt+click, Alt+J): edits and moves happen at every one.</summary>
    public TextCarets Carets;

    /// <summary>A find whose matches are drawn behind the text, the selected one brighter; null draws none.</summary>
    public TextSearch? Search;

    /// <summary>The canvas item it draws into, clipped to its area.</summary>
    public Handle Item;

    /// <summary>Its area, scroll and the rows drawn last frame: where things are on screen.</summary>
    public TextEditorLayout Layout;

    /// <summary>The Spine world that draws, scrolls and hit-tests it; null while it is drawn on the canvas.</summary>
    public TextEditorWorld? World;

    /// <summary>What its owner lays over the text from frame to frame; cheap to change, as no line is decorated again.</summary>
    public TextOver Over;

    /// <summary>What the input system did this frame.</summary>
    public TextEditorFrame Frame;

    /// <summary>Seconds since the caret last moved or the text changed: solid while moving, blinking once still.</summary>
    public float SinceCaretMove;

    /// <summary>A press began in the text and is still held: moving drags the selection.</summary>
    public bool Dragging;

    /// <summary>A press began on the overview ruler and is still held: moving scrolls the text to the line under it.</summary>
    public bool Scrubbing;

    /// <summary>An Alt+drag's corners (line, column past the line's end too): a caret and selection on every line between.</summary>
    public ((int Line, int Column) From, (int Line, int Column) To)? Box;

    /// <summary>When and where the last click landed, and how many quick clicks led to it (1 place, 2 word, 3 line).</summary>
    public float LastClick;
    public (int Line, int Column) LastClickAt;
    public int Clicks;
}

/// <summary>The text editor that keys and typing go to.</summary>
public struct TextEditorFocused : ITag;

/// <summary>What happened to a text editor in the input system this frame, for its owner; <see cref="Refused"/>: an edit was tried on a read-only one.</summary>
public readonly record struct TextEditorFrame(bool Edited, bool CaretMoved, bool SteppedHistory, bool Refused = false);

/// <summary>A place in the text.</summary>
public readonly record struct TextCell(int Line, int Column);

/// <summary>A stretch of one line filled behind its text: <see cref="Length"/> columns from <see cref="Column"/>.</summary>
public readonly record struct TextSpan(int Line, int Column, int Length, Color Fill);

/// <summary>A name drawn as a link, in its colour and underlined (a Ctrl+click would follow it), and a stretch lit for a moment (where a jump landed).</summary>
public readonly record struct TextOver(TextSpan? Link, TextSpan? Flash);

/// <summary>A faint box wrapped behind lines [<see cref="FirstLine"/>, <see cref="LastLine"/>], inset by <see cref="Inset"/> px from the text edges.</summary>
public readonly record struct TextBand(int FirstLine, int LastLine, Color Fill, Color Edge, int Inset = 0);

/// <summary>Columns [<see cref="Start"/>, <see cref="End"/>) of a line drawn in a colour; text no run covers is plain.</summary>
public readonly record struct TextRun(int Start, int End, Color Colour);

/// <summary>
/// A label drawn in front of a column that isn't in the text (a parameter name);
/// the caret steps over it. With a <see cref="Swatch"/> it is drawn as a small
/// square of that colour instead, taking the label's room.
/// </summary>
public readonly record struct TextInlay(int Column, string Label, Color? Swatch = null)
{
    /// <summary>A colour square in front of a column, one column wide plus its gap.</summary>
    public static TextInlay ColourSwatch(int column, Color colour) => new(column, " ", colour);
}

/// <summary>
/// A line marked for attention: tinted (a clear tint leaves the line as it is), the word from
/// <see cref="Underline"/> underlined (-1 for none), solid or <see cref="Dotted"/>, and a note on a row of its own under it.
/// </summary>
public readonly record struct TextLineMark(Color Tint, Color Colour, int Underline = -1, string? Note = null, bool Dotted = false);

/// <summary>What an owner adds to one line as it is drawn. Reused from line to line.</summary>
public sealed class TextLineDecor
{
    /// <summary>Colour runs in column order, not overlapping.</summary>
    public readonly List<TextRun> Runs = [];

    /// <summary>Inlays in column order.</summary>
    public readonly List<TextInlay> Inlays = [];

    public TextLineMark? Mark;

    /// <summary>Optional right-aligned annotation on the line (e.g. GPU pass time or cycle count).</summary>
    public (string Text, Color Colour)? RightNote;

    public void Clear()
    {
        Runs.Clear();
        Inlays.Clear();
        Mark = null;
        RightNote = null;
    }
}

/// <summary>Making and focusing text editors.</summary>
public static class TextEditors
{
    /// <summary>The code size new editors start at and Ctrl+0 gives back: the library's default unless a tool starts them zoomed.</summary>
    public static int FirstSize { get; set; } = TextEditorView.DefaultSize;

    /// <summary>A text editor over <paramref name="area"/>, drawing into a new canvas item under <paramref name="parent"/>, focused.</summary>
    public static Entity Create(EntityStore store, Handle parent, Rect2 area, string text)
    {
        Handle item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(item, parent);
        CanvasServer.Current.SetCustomRect(item, true, area);
        CanvasServer.Current.SetClip(item, true);

        var buffer = new TextBuffer();
        buffer.Load(text);
        Entity entity = store.CreateEntity(new TextSize(FirstSize), new TextEditor
        {
            Buffer = buffer,
            History = new TextHistory(buffer),
            Carets = new TextCarets(),
            Item = item,
            Layout = new TextEditorLayout(area),
            LastClick = -1,
            LastClickAt = (-1, -1),
        });
        entity.GetComponent<TextEditor>().Layout.Editor = entity;
        entity.AddTag<TextEditorFocused>();
        return entity;
    }

    /// <summary>
    /// A text editor on a laid-out node: it takes its area from the node's box
    /// every frame (<see cref="Follow"/>), so it moves and resizes with the
    /// layout in the same frame. Draws into a new canvas item under <paramref name="parent"/>, focused.
    /// </summary>
    public static Entity Create(UiNode node, Handle parent, string text)
    {
        Rect2 area = UiLayout.Box(node.Entity);
        Handle item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(item, parent);
        CanvasServer.Current.SetCustomRect(item, true, area);
        CanvasServer.Current.SetClip(item, true);

        var buffer = new TextBuffer();
        buffer.Load(text);
        node.Entity.AddComponent(new TextSize(FirstSize));
        node.Entity.AddComponent(new TextEditor
        {
            Buffer = buffer,
            History = new TextHistory(buffer),
            Carets = new TextCarets(),
            Item = item,
            Layout = new TextEditorLayout(area) { Editor = node.Entity },
            LastClick = -1,
            LastClickAt = (-1, -1),
        });
        node.Entity.AddTag<TextEditorFocused>();
        return node.Entity;
    }

    /// <summary>
    /// An editor takes its <see cref="TextSize"/> as its code's size; one on a laid-out node takes the node's box as
    /// its area (and its item's clip), a free one keeps its own.
    /// </summary>
    public static void Follow(Entity entity, ref TextEditor editor)
    {
        if (entity.TryGetComponent(out TextSize size))
            editor.Layout.FontSize = size.Value;
        if (!entity.HasComponent<Laid>())
            return;

        Rect2 area = UiLayout.Box(entity);
        if (area == editor.Layout.Area)
            return;

        editor.Layout.Area = area;
        CanvasServer.Current.SetCustomRect(editor.Item, true, area);
    }

    /// <summary>
    /// Zooms an editor's code <paramref name="steps"/> sizes up (down when negative) the type scale
    /// (<see cref="TextEditorView.Sizes"/>), or back to <see cref="FirstSize"/> when <paramref name="reset"/>, keeping the caret in view.
    /// </summary>
    public static void Zoom(Entity entity, int steps, bool reset = false)
    {
        ref TextEditor editor = ref entity.GetComponent<TextEditor>();
        ref TextSize size = ref entity.GetComponent<TextSize>();
        size.Value = reset ? FirstSize : TextEditorView.Zoom(size.Value, steps);
        editor.Layout.FontSize = size.Value;
        editor.Layout.Reveal(editor.Buffer, editor.Buffer.Line);
        editor.Layout.RevealColumn(editor.Buffer, editor.Buffer.Line, editor.Buffer.Column);
    }

    /// <summary>Removes a text editor and its canvas item; one made on a node leaves the node to its owner.</summary>
    public static void Delete(Entity entity)
    {
        if (entity.IsNull)
            return;
        CanvasServer.Current.Free(entity.GetComponent<TextEditor>().Item);
        if (entity.HasComponent<Rectangle>())
        {
            entity.RemoveComponent<TextEditor>();
            entity.RemoveComponent<TextSize>();
            entity.RemoveTag<TextEditorFocused>();
            return;
        }

        entity.DeleteEntity();
    }
}
