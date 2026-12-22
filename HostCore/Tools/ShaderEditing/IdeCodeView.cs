using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// One of the code's views in the IDE's world (<see cref="IdeCodeLink"/>): the window of rows around where the world is
/// scrolled, made again when the text or anything drawn with it changed, and the world's scroll and pointer events
/// handed to the editor. A scroll set on the host (the caret revealed, a tab shown) is sent as a request; until the world
/// applied it, the world's own is not taken.
/// </summary>
internal sealed class IdeCodeView
{
    public const int MostMarks = 256, MostCarets = 32;

    /// <summary>Rows made above the top one, and the least left past either end before the window is made again.</summary>
    private const int Above = 80, Spare = 16;

    private readonly Dictionary<Color, uint> _packed = [];
    private Window? _made;
    private TextBuffer? _buffer;
    private (int Line, int Column, int Version)? _caret;
    private (int Line, int Column) _scrolled = (-1, -1);
    private uint _ack;
    private int _theme = -1;
    private float _top;
    private bool _requested;
    private int _topLine;

    /// <summary>All a window is made from: when none of it changed, the one sent stands.</summary>
    private readonly record struct Window(TextBuffer Buffer, int Version, (int, int)? Anchor, int Line, int Column, int Owner, int Folds,
        int Search, int Carets, int Theme, int First, TextOver Over);

    public IdeCodeView() => Cells = new TextEditorCells(SpineFontStrip.CodeOf, Packed);

    public Entity Editor { get; private set; }
    public TextEditorCells Cells { get; }
    public List<IdeDockRow> Marks { get; } = [];
    public List<IdeCodeCaret> Carets { get; } = [];
    public IdeCodeHead Head;

    /// <summary>Whether the window in <see cref="Cells"/> is still to be taken by the world.</summary>
    public bool Due => (Head.Flags & IdeCodeHead.Shows) != 0 && _ack != Head.Number + 1;

    public void Restart() => (_ack, _requested, _scrolled) = (0, true, (-1, -1));

    public void Show(Entity editor)
    {
        if (editor == Editor)
            return;
        Editor = editor;
        (_made, _buffer, _requested) = (null, null, true);
    }

    /// <summary>The world's state: (window acknowledged, scroll request applied, top row, left column), (line under the pointer + 1, column, its row's top, held).</summary>
    public void Read(ReadOnlySpan<uint> state)
    {
        _ack = state[0];
        if (Editor.IsNull || !Editor.HasComponent<TextEditor>())
            return;
        ref TextEditor editor = ref Editor.GetComponent<TextEditor>();
        TextEditorLayout layout = editor.Layout;
        if (editor.World is not { } world || editor.Buffer != _buffer)
            return;
        _requested |= (layout.Scroll, layout.FirstColumn) != _scrolled;
        if (_requested || state[1] != Head.ScrollNumber || _ack != Head.Number + 1)
            return;
        _top = BitConverter.UInt32BitsToSingle(state[2]);
        _topLine = layout.Scroll = Cells.LineAt((int)_top);
        layout.FirstColumn = (int)MathF.Round(BitConverter.UInt32BitsToSingle(state[3]));
        _scrolled = (layout.Scroll, layout.FirstColumn);

        int line = (int)state[4] - 1;
        float top = layout.Area.Position.Y + BitConverter.UInt32BitsToSingle(state[6]);
        world.Hovered = line >= 0 && line < editor.Buffer.Lines.Count && layout.CharacterAt(editor.Buffer, line, (int)state[5]) is { } column
            ? (line, column, top, top + layout.LineHeight) : null;
    }

    /// <summary>An event's words: what | mods &lt;&lt; 16, the line | the note's bit, the column.</summary>
    public void Did(uint what, uint place, uint column)
    {
        if (Editor.IsNull || !Editor.TryGetComponent(out TextEditor editor) || editor.World is not { } world)
            return;
        uint mods = what >> 16;
        world.Events.Enqueue(new TextPointerEvent((TextPointerAction)(what & 255), (int)(place & 0x7FFFFFFF), (int)column, place >> 31 != 0,
            (mods & 1) != 0, (mods & 2) != 0, (mods & 4) != 0));
    }

    public void Make(Vector2 origin, int theme)
    {
        if (Editor.IsNull || !Editor.Enabled || !Editor.HasComponent<TextEditor>())
        {
            Head.Flags = 0;
            return;
        }
        ref TextEditor editor = ref Editor.GetComponent<TextEditor>();
        TextBuffer buffer = editor.Buffer;
        TextEditorLayout layout = editor.Layout;
        if (_theme != theme)
            _packed.Clear();
        _theme = theme;
        bool other = _buffer != buffer;
        _requested |= other || (layout.Scroll, layout.FirstColumn) != _scrolled;
        _buffer = buffer;

        // Rows that came or went above the top one move it along, so the text shown stays where it is.
        int was = Cells.RowOf(_topLine);
        int shift = Cells.Place(editor) && !other && !_requested ? Cells.RowOf(_topLine) - was : 0;
        if (_requested)
        {
            _requested = false;
            _scrolled = (layout.Scroll, layout.FirstColumn);
            _topLine = layout.Scroll;
            _top = Cells.RowOf(layout.Scroll);
            Head.ScrollNumber++;
            (Head.ScrollRow, Head.ScrollColumn) = (_top, layout.FirstColumn);
        }
        _top += shift;
        MakeWindow(editor, shift);
        MakeHead(editor, layout, origin);
    }

    private void MakeWindow(in TextEditor editor, int shift)
    {
        TextBuffer buffer = editor.Buffer;
        int top = (int)_top, fits = editor.Layout.VisibleRows + 1;
        bool covered = _made is not null && (top >= Cells.First + Spare || Cells.First == 0)
            && (top + fits + Spare <= Cells.First + Cells.Count || Cells.First + Cells.Count >= Cells.Total);
        int first = covered ? Cells.First : Math.Max(0, top - Above);
        var now = new Window(buffer, buffer.Version, buffer.Anchor, buffer.HasSelection ? buffer.Line : -1, buffer.HasSelection ? buffer.Column : -1,
            editor.OwnerVersion, editor.Layout.Folds(buffer).Version, editor.Search?.Version ?? -1, editor.Carets.Version, _theme, first, editor.Over);
        // The name at the caret and a bracket's pair are lit by the owner, from the caret's place.
        bool moved = _caret is not var (line, column, version) || (line, column, version) != (buffer.Line, buffer.Column, buffer.Version);
        if (moved)
            Head.CaretMoved++;
        _caret = (buffer.Line, buffer.Column, buffer.Version);
        if (_made == now && !moved)
            return;
        _made = now;
        // A shift the world hasn't applied yet goes on in the window that takes its place.
        Head.Shift = (_ack == Head.Number + 1 ? 0 : Head.Shift) + shift;
        Head.Number++;
        Cells.Make(editor, first);
        Marks.Clear();
        int lastMatch = -1;
        foreach (TextMatch match in editor.Search?.Matches ?? [])
        {
            if (match.Line != lastMatch)
                Mark(lastMatch = match.Line, UiCodeRole.CurrentMatch, 3, 3);
        }
        foreach ((int marked, Color colour) in Cells.Marks)
            Mark(marked, colour, 2, 3);
        Mark(buffer.Line, UiRole.Accent, 0, 2);
    }

    private void Mark(int line, Color colour, uint inset, uint height)
    {
        // The caret's, made last, is always in.
        if (Marks.Count == MostMarks)
            Marks.RemoveAt(MostMarks - 1);
        Marks.Add(new IdeDockRow((uint)Cells.RowOf(line), Packed(colour), inset, height));
    }

    private void MakeHead(in TextEditor editor, TextEditorLayout layout, Vector2 origin)
    {
        TextBuffer buffer = editor.Buffer;
        Carets.Clear();
        int caretColumn = Drawn(buffer, buffer.Line, buffer.Column);
        Carets.Add(new IdeCodeCaret((uint)Cells.RowOf(buffer.Line), (uint)caretColumn));
        if (editor.Carets.Any(buffer))
            Carets.AddRange(editor.Carets.Extra.Take(MostCarets - 1).Select(caret =>
                new IdeCodeCaret((uint)Cells.RowOf(caret.Line), (uint)Drawn(buffer, caret.Line, caret.Column))));
        float y = layout.Area.Position.Y + TextEditorLayout.Inset + (Cells.RowOf(buffer.Line) - _top) * layout.LineHeight;
        layout.CaretRect = y >= layout.Area.Position.Y && y + layout.LineHeight <= layout.Area.End.Y
            ? new Rect2(layout.TextLeft + caretColumn * layout.CharWidth - 1, y, 2, layout.LineHeight) : null;

        (Head.First, Head.Rows, Head.Pinned) = ((uint)Cells.First, (uint)Cells.Count, (uint)(Cells.Rows.Count - Cells.Count));
        (Head.Total, Head.Widest, Head.CaretRow) = ((uint)Cells.Total, (uint)Cells.Widest, (uint)Cells.RowOf(buffer.Line));
        (Head.Carets, Head.Marks, Head.Bands) = ((uint)Carets.Count, (uint)Marks.Count, (uint)Cells.Bands.Count);
        (Head.Em, Head.Ruler) = (layout.FontSize, TextEditorView.RulerWidth);
        Head.Rect = new Vector4(layout.Area.Position.X - origin.X, layout.Area.Position.Y - origin.Y, layout.Area.Size.X, layout.Area.Size.Y);
        Head.Flags = IdeCodeHead.Shows | (Editor.Tags.Has<TextEditorFocused>() ? IdeCodeHead.Focused : 0);

        int Drawn(TextBuffer text, int line, int column) => TextEditorLayout.VisualColumn(layout.Decorate(text, line).Inlays, column);
    }

    private uint Packed(Color paint)
    {
        if (!_packed.TryGetValue(paint, out uint colour))
            _packed[paint] = colour = IdeRowsBuilder.Packed(UiPaint.Resolve(paint, UiThemes.All[UiThemes.IndexOf(UiThemes.Tools)]));
        return colour;
    }
}
