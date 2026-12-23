module ui.document;
using engine.text as text;
using engine.input;
using ui.ui2d as ui;
using ui.theme;

// A document in a column that scrolls: rows of styled pieces of text, as a host or a system lays them out. A row has a height,
// a line below it, a fill, and a key its click emits; a piece has a face, a size, a theme colour or a colour for each of its
// characters (code), and may be a number to drag. Only RowSlots rows are widgets, between two spacers the height of the rest.
//
//     void Start() { Built.page = document.addDocument(Panel, 0); }
//     // fill document 0 with setRow and setPiece, then setCounts
//     void Frame() { ui.HandleInput(); document.HandleInput(); HearChosen(); document.Update(); ui.Layout(); }

public const uint MaxDocuments = 3, MaxRows = 384, MaxPieces = 1152;
const uint AllRows = 1152, AllPieces = 3456;       // MaxDocuments times those
const uint RowSlots = 56, PieceSlots = 7;

/// Row.flags: a hairline below, a line of ink below, the row can be clicked, the row is the one shown.
public const uint RowLine = 1, RowInk = 2, RowClicks = 4, RowLit = 8;
/// Piece.style, from bit 16: takes the room that is left, set to the right of its width, `syntax` colours it, can be dragged.
public const uint PieceGrow = 1 << 16, PieceRight = 1 << 17, PieceCode = 1 << 18, PieceDrag = 1 << 19, PieceClicks = 1 << 20;

/// A row: its height and how far down the document it is, its width, the theme colour behind it (ThemeNone for none), its first
/// piece and how many it has, what its click emits, and Row… flags.
public struct Row { float height; float top; float width; uint fill; uint firstPiece; uint pieces; uint key; uint flags; };

/// A piece: up to 64 characters (engine.text's codes, four per uint), four bits of Inks.colours for each, its width (0: as wide
/// as its text), its size, and face | theme colour << 8 | Piece… flags. `key` is what dragging it emits.
public struct Piece { uint4 chars[4]; uint4 syntax[2]; float width; float size; uint style; uint key; };

/// The colours of code.
public singleton Inks { float4 colours[16]; }

public component DocumentView { uint which; uint rows; uint first; Entity before; Entity after; }
component RowSlot { uint which; uint slot; uint row; }
component PieceSlot { uint slot; uint key; uint style; }
component Syntax { uint4 roles[2]; uint coloured; }
tag Underlined;

/// A row with RowClicks, or a piece with PieceClicks, was clicked.
public event RowChosen { Entity document; uint key; uint buttons; }

/// The number being dragged: its key + 1 (0: none), a count that goes up with each drag, and how far to the right it is.
public singleton NumberDrag { uint key; uint count; float distance; }

pool Buffer documentRows { type: Row, rows: AllRows };
pool Buffer documentPieces { type: Piece, rows: AllPieces };

prefab DocumentList : ui.List { DocumentView; ui.Stack(ui.Vertical, 0, 0); ui.Style(ThemeNone, ThemeText, 0); }
prefab Spacer : ui.Widget { }
prefab RowWidget : ui.Row { RowSlot; ui.Hidden; ui.Stack(ui.Horizontal, 0, 0.5); ui.Style(ThemeNone, ThemeText, 0); ui.Border(ThemeHairline, ui.Bottom, 0); }
prefab PieceWidget : ui.Label { PieceSlot; Syntax; ui.Hidden; ui.CustomDraw; ui.Style(ThemeNone, ThemeText, 0); }

/// Creates a document as a child of `parent`. `which` is below MaxDocuments, each its own.
public Entity addDocument(Entity parent, uint which)
{
    Entity list = cmd.SpawnChild(parent, DocumentList);
    Entity before = cmd.SpawnChild(list, Spacer);
    for (uint r = 0; r < RowSlots; r++) {
        Entity row = cmd.SpawnChild(list, RowWidget, RowSlot(which: which, slot: r, row: MaxRows));
        for (uint p = 0; p < PieceSlots; p++) cmd.SpawnChild(row, PieceWidget, PieceSlot(slot: p));
    }
    Entity after = cmd.SpawnChild(list, Spacer);
    cmd.Add(list, DocumentView(which: which, before: before, after: after));
    return list;
}

public void setRow(uint which, uint i, Row row) { if (which < MaxDocuments && i < MaxRows) documentRows[which * MaxRows + i] = row; }
public void setPiece(uint which, uint i, Piece piece) { if (which < MaxDocuments && i < MaxPieces) documentPieces[which * MaxPieces + i] = piece; }
public void setCount(Entity document, uint rows) { at<DocumentView>(document)->rows = min(rows, MaxRows); }
public void scrollToTop(Entity document) { at<ui.Scroll>(document)->offset = 0; }

/// Emits RowChosen, and follows a dragged number. Call it after ui.HandleInput.
public void HandleInput() { EmitChosen(); EmitPieceChosen(); StartDrag(); FollowDrag(); }

/// Binds the rows in view to their widgets. Call it before ui.Layout.
public void Update() { FindView(); BindRows(); BindPieces(); }

void EmitChosen(Entity e, in RowSlot r, ui.Clicked[] clicks)
{
    if (r.row >= MaxRows) return;
    Row row = documentRows[r.which * MaxRows + r.row];
    if ((row.flags & RowClicks) != 0) cmd.Emit(RowChosen(parentOf(e), row.key, clicks[0].buttons));
}

void EmitPieceChosen(Entity e, in PieceSlot p, ui.Clicked[] clicks)
{
    if ((p.style & PieceClicks) != 0) cmd.Emit(RowChosen(parentOf(parentOf(e)), p.key, clicks[0].buttons));
}

void StartDrag()
{
    if ((Pointer.pressed & 1) == 0 || !has<PieceSlot>(ui.PointerState.active)) return;
    if ((get<PieceSlot>(ui.PointerState.active).style & PieceDrag) == 0) return;
    NumberDrag.key = get<PieceSlot>(ui.PointerState.active).key + 1;
    NumberDrag.count++;
    NumberDrag.distance = 0;
}

void FollowDrag()
{
    if (NumberDrag.key == 0) return;
    if ((Pointer.held & 1) != 0) NumberDrag.distance += Pointer.moved.x;
    else NumberDrag.key = 0;
}

void FindView(ref DocumentView v, in ui.Box b, in ui.Scroll s)
{
    uint count = min(v.rows, MaxRows), first = 0, base = v.which * MaxRows;
    while (first + 1 < count && documentRows[base + first + 1].top <= s.offset) first++;
    v.first = first;
    uint end = min(first + RowSlots, count);
    float below = 0;
    if (count > 0 && end > 0) {
        Row last = documentRows[base + count - 1], shown = documentRows[base + end - 1];
        below = last.top + last.height - shown.top - shown.height;
    }
    at<ui.Box>(v.before)->minSize = float2(0, count > 0 ? documentRows[base + first].top : 0);
    at<ui.Box>(v.after)->minSize = float2(0, below);
}

void BindRows(Entity e, ref RowSlot r, ref ui.Box b, ref ui.Style style, ref ui.Border border)
{
    DocumentView v = get<DocumentView>(parentOf(e));
    uint place = v.first + r.slot;
    bool shows = place < min(v.rows, MaxRows);
    r.row = shows ? place : MaxRows;
    cmd.Set(e, ui.Hidden, !shows);
    if (!shows) return;
    Row row = documentRows[r.which * MaxRows + place];
    b.minSize = float2(row.width, row.height);
    bool clicks = (row.flags & RowClicks) != 0;
    cmd.Set(e, ui.Control, clicks);
    style.background = row.fill == ThemeNone ? ThemeClear : row.fill;   // ThemeNone would keep what the last row bound here had
    border.colour = (row.flags & RowInk) != 0 ? ThemeEdge : ThemeHairline;
    border.width = (row.flags & (RowInk | RowLine)) != 0 ? 1 : 0;
}

void BindPieces(Entity e, ref PieceSlot p, ref Syntax syntax, ref ui.Box b, ref ui.Style style, ref text.Text t)
{
    RowSlot r = get<RowSlot>(parentOf(e));
    Row row = {};
    if (r.row < MaxRows) row = documentRows[r.which * MaxRows + r.row];
    bool shows = r.row < MaxRows && p.slot < row.pieces;
    cmd.Set(e, ui.Hidden, !shows);
    if (!shows) return;
    Piece piece = documentPieces[r.which * MaxPieces + row.firstPiece + p.slot];
    uint count = 0;
    while (count < text.MaxTextChars && ((piece.chars[count >> 4][(count >> 2) & 3] >> ((count & 3) * 8)) & 0xFF) != 0) count++;
    t.chars = piece.chars;
    t.count = count;
    t.size = piece.size;
    t.face = piece.style & 0xFF;
    t.align = (piece.style & PieceRight) != 0 ? text.TextRight : text.TextLeft;
    style.textColour = (piece.style >> 8) & 0xFF;
    b.minSize = float2(piece.width, row.height);
    syntax.roles = piece.syntax;
    syntax.coloured = (piece.style & PieceCode) != 0 ? 1 : 0;
    p.key = piece.key;
    p.style = piece.style;
    bool takes = (piece.style & (PieceDrag | PieceClicks)) != 0;
    cmd.Set(e, Underlined, takes);
    cmd.Set(e, ui.Control, takes);
    cmd.Set(e, ui.ClipText, piece.width > 0 || (piece.style & PieceGrow) != 0);
    if ((piece.style & PieceGrow) != 0) cmd.Add(e, ui.Grow(1)); else cmd.Remove(e, ui.Grow);
}

float4 pieceInk(in Syntax syntax, in text.Text t, float x)
{
    if (syntax.coloured == 0) return t.colour;
    uint i = uint(clamp(x / (text.TextAdvance * t.size / text.TextEm), 0, 63));
    return Inks.colours[(syntax.roles[i >> 5][(i >> 3) & 3] >> ((i & 7) * 4)) & 15];
}

colour PieceLook(in Syntax syntax, in text.Text t, in ui.Box b, PieceWidget, !Underlined, Pixel px)
{
    float2 at = b.rect.xy + 0.5 * b.rect.zw + px.local;
    float4 c = pieceInk(syntax, t, at.x - b.rect.x);
    return float4(c.rgb, c.a * text.textCoverage(t, b.rect, at));
}

/// A number to drag and a piece to click have a line under them, and are lit while the pointer is on it.
colour NumberLook(Entity e, in Syntax syntax, in text.Text t, in ui.Box b, PieceWidget, Underlined, Pixel px)
{
    float2 at = b.rect.xy + 0.5 * b.rect.zw + px.local;
    float4 c = pieceInk(syntax, t, at.x - b.rect.x), accent = Theme.colours[ThemeAccent];
    float ink = c.a * text.textCoverage(t, b.rect, at), low = 0.5 * b.rect.w + 0.5 * text.textHeight(t.size) - 2;
    float rule = at.y - b.rect.y >= low && at.y - b.rect.y < low + 2 ? 1 : 0, lit = ui.PointerState.hovered == e || ui.PointerState.active == e ? 0.16 : 0;
    float4 under = float4(accent.rgb, max(rule, lit));
    return float4(lerp(under.rgb, c.rgb, ink), max(under.a, ink));
}
