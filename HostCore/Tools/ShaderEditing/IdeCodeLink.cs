using System.Collections.Generic;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Xanadu.GpuBridge;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary><c>ui.ui2d_code</c>'s <c>CodeHead</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct IdeCodeHead
{
    public const uint Focused = 1, Shows = 2;
    public uint Number, First, Rows, Pinned, Total, ScrollNumber;
    public float ScrollRow, ScrollColumn;
    public int Shift;
    public float Em;
    public uint Carets, Marks, Bands, Widest, CaretRow, CaretMoved;
    public Vector4 Rect;
    public float Ruler;
    public uint Flags, Pad0, Pad1;
}

/// <summary>A caret as the world draws it: the row (of the whole text) and the column as drawn.</summary>
internal readonly record struct IdeCodeCaret(uint Row, uint Column);

/// <summary>
/// The code's views across the bridge (<c>ide.code</c>): up to two text editors drawn by the IDE's world. In go each
/// one's head every frame and, one view a frame, the window of rows that changed, until the world acknowledges it; out
/// come where each is scrolled to, the character under the pointer, and the pointer's events.
/// </summary>
internal sealed class IdeCodeLink
{
    private const int MostEvents = 32;
    private static readonly InboxId<IdeDockRow> AtInbox = new("ideCodeAt");
    private static readonly InboxId<IdeCodeHead> HeadsInbox = new("ideCodeHeads");
    private static readonly InboxId<TextCellRow> RowsInbox = new("ideCodeRows");
    private static readonly InboxId<TextCellGlyph> CellsInbox = new("ideCodeCells");
    private static readonly InboxId<TextCellBand> BandsInbox = new("ideCodeBands");
    private static readonly InboxId<IdeCodeCaret> CaretsInbox = new("ideCodeCarets");
    private static readonly InboxId<IdeDockRow> MarksInbox = new("ideCodeMarks");
    private static readonly InboxId<Vector4> ColoursInbox = new("ideCodeColours");
    private static readonly OutboxId<uint> StateOutbox = new("ideCodeState");
    private static readonly OutboxId<uint> EventsOutbox = new("ideCodeEvents");

    private static readonly Color[] Inks =
    [
        UiCodeRole.Background, UiCodeRole.Gutter, UiCodeRole.Plain, UiCodeRole.CaretLine, UiCodeRole.Inlay, UiCodeRole.InlayPill,
        UiCodeRole.SwatchRing, UiCodeRole.IndentGuide, UiCodeRole.StrayIndent, UiCodeRole.OpenChevron, UiCodeRole.Box, UiRole.Accent, UiRole.EdgeSubtle,
    ];

    private readonly IdeCodeView[] _views = [new(), new()];
    private readonly PressOwner[] _presses = new PressOwner[2];
    private uint _done;

    /// <summary>The world was made again: every window is sent anew.</summary>
    public void Restart()
    {
        _done = 0;
        foreach (IdeCodeView view in _views)
            view.Restart();
    }

    /// <summary>The text editors drawn this frame, left to right; the others' views hide.</summary>
    public void Show(IReadOnlyList<Entity> editors)
    {
        for (int i = 0; i < _views.Length; i++)
            _views[i].Show(i < editors.Count ? editors[i] : default);
    }

    /// <summary>The editor the pointer is over or pressed in, so the world gets the pointer there; where it is on the window.</summary>
    public Vector2? Pointer()
    {
        Vector2? pointer = null;
        for (int i = 0; i < _views.Length; i++)
        {
            Entity editor = _views[i].Editor;
            if (!editor.IsNull && editor.TryGetComponent(out PointerAt at) && _presses[i].Follow(at, at.Over))
                pointer ??= at.In(UiLayout.Box(editor));
        }
        return pointer;
    }

    /// <summary>Takes where the views are scrolled and the events since the last call; <paramref name="origin"/> is the world's top left on the window.</summary>
    public void Read(IGpuBridge bridge, Vector2 origin)
    {
        if (bridge.ReadOutbox(StateOutbox) is { Length: >= 16 } state)
        {
            for (int i = 0; i < _views.Length; i++)
                _views[i].Read(state.Slice(i * 8, 8));
        }
        ReadOnlySpan<uint> events = bridge.ReadOutbox(EventsOutbox);
        uint newest = _done;
        for (int at = 0; at + 3 < events.Length; at += 4)
            newest = Math.Max(newest, events[at]);
        for (uint number = Math.Max(_done + 1, newest > MostEvents ? newest - MostEvents + 1 : 1); number <= newest; number++)
        {
            int at = (int)((number - 1) % MostEvents) * 4;
            if (events[at] == number && (events[at + 1] >> 8 & 255) is var view && view < _views.Length)
                _views[view].Did(events[at + 1], events[at + 2], events[at + 3]);
        }
        _done = newest;
    }

    public void Send(IGpuBridge bridge, Vector2 origin, int theme)
    {
        int sent = -1;
        Span<IdeCodeHead> heads = bridge.WriteInbox(HeadsInbox, _views.Length);
        Span<IdeDockRow> marks = bridge.WriteInbox(MarksInbox, _views.Length * IdeCodeView.MostMarks);
        Span<IdeCodeCaret> carets = bridge.WriteInbox(CaretsInbox, _views.Length * IdeCodeView.MostCarets);
        Span<TextCellBand> bands = bridge.WriteInbox(BandsInbox, _views.Length * TextEditorCells.MostBands);
        for (int i = 0; i < _views.Length; i++)
        {
            IdeCodeView view = _views[i];
            view.Make(origin, theme);
            heads[i] = view.Head;
            CollectionsMarshal.AsSpan(view.Marks).CopyTo(marks[(i * IdeCodeView.MostMarks)..]);
            CollectionsMarshal.AsSpan(view.Carets).CopyTo(carets[(i * IdeCodeView.MostCarets)..]);
            CollectionsMarshal.AsSpan(view.Cells.Bands).CopyTo(bands[(i * TextEditorCells.MostBands)..]);
            if (sent < 0 && view.Due)
                sent = i;
        }
        Span<Vector4> inks = bridge.WriteInbox(ColoursInbox, Inks.Length);
        for (int i = 0; i < Inks.Length; i++)
        {
            Color ink = UiPaint.Resolve(Inks[i], UiThemes.All[UiThemes.IndexOf(UiThemes.Tools)]);
            inks[i] = new Vector4(ink.R, ink.G, ink.B, ink.A);
        }
        Span<IdeDockRow> head = bridge.WriteInbox(AtInbox, 1);
        if (sent < 0)
        {
            head[0] = default;
            return;
        }
        TextEditorCells cells = _views[sent].Cells;
        head[0] = new IdeDockRow((uint)sent, (uint)cells.Rows.Count, (uint)cells.Cells.Count, 1);
        CollectionsMarshal.AsSpan(cells.Rows).CopyTo(bridge.WriteInbox(RowsInbox, cells.Rows.Count));
        CollectionsMarshal.AsSpan(cells.Cells).CopyTo(bridge.WriteInbox(CellsInbox, cells.Cells.Count));
    }
}
