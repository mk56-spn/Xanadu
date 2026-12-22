module ui.code_view;
using engine.input;
using engine.text as text;
using ui.ui2d as ui;

// Cell-grid code view on ui.ui2d: one widget per view, drawn in one look pass over the rows and cells the host sends.
// Handles wheel scrolling (Shift horizontally, Ctrl zoom), ruler dragging, drag-scrolling past the edges, pinned block
// headers, fold chevrons, inline pills/swatches/underlines/indent guides/bands, and caret blink. Pointer interactions are
// recorded in `codeEvents`; each view's scroll and hover state live in `codeStates`.

public const uint Views = 2, MostRows = 272, MostCells = 24576, MostBands = 32, MostCarets = 32, MostMarks = 256, MostEvents = 32;

public const uint RowNote = 1, RowFolds = 2, RowFolded = 4;
public struct CodeRow {
    uint line; uint flags; uint first; uint count;
    uint tint; uint mark; uint noteFirst; uint noteCount;
    uint pinned0; uint pinned1; uint guides; uint bands;
};

public const uint CellLabel = 1 << 24, CellSwatch = 1 << 25, CellLine = 1 << 26, CellDots = 1 << 27,
    CellBoxed = 1 << 28, CellFold = 1 << 29, CellStray = 1 << 30, CellLink = 1 << 31;
public struct CodeCell { uint glyph; uint ink; uint fill; };
public struct CodeBand { uint first; uint last; uint fill; uint edge; float inset; };

public const uint HeadFocused = 1, HeadShows = 2;
public struct CodeHead {
    uint number; uint first; uint rows; uint pinned; uint total;
    uint scrollNumber; float scrollRow; float scrollColumn; int shift;
    float em; uint carets; uint marks; uint bands; uint widest;
    uint caretRow; uint caretMoved; float4 rect; float ruler;
    uint flags; uint pad0; uint pad1;
};

public struct CodeState {
    float top; float left; float fitRows; float fitColumns;
    uint number; uint scrollAck; uint hoverLine; uint hoverColumn;
    uint held; uint lastRow; uint lastColumn; uint caretMoved;
    float caretIdle; float hoverTop;
};

public const uint EventPress = 1, EventDrag = 2, EventRelease = 3, EventFold = 4, EventZoom = 5, EventSecondary = 6, EventMiddle = 7;
public const uint EventNote = 1 << 31;
const uint ModShift = 1, ModCtrl = 2, ModAlt = 4;

public const uint InkBack = 0, InkNumber = 1, InkPlain = 2, InkCaretLine = 3, InkLabel = 4, InkPill = 5,
    InkRing = 6, InkGuide = 7, InkStray = 8, InkChevron = 9, InkBox = 10, InkCaret = 11, InkEdge = 12, Inks = 13;

const float Inset = 10;
const int WheelRows = 3, WheelColumns = 8;
const uint HeldText = 1, HeldRuler = 2;

public component CodeView { uint which; }

public pool Buffer heads { type: CodeHead, rows: 2 };
public pool Buffer states { type: CodeState, rows: 2 };
public pool Buffer rows { type: CodeRow, rows: 544 };
public pool Buffer cells { type: CodeCell, rows: 49152 };
public pool Buffer bands { type: CodeBand, rows: 64 };
public pool Buffer carets { type: uint2, rows: 64 };
public pool Buffer marks { type: uint4, rows: 512 };
public pool Buffer colours { type: float4, rows: 13 };
public pool Buffer events { type: uint4, rows: 32 };
pool Buffer eventCount { type: uint, rows: 1 };

singleton ViewWork { Entity views[2]; }

public prefab ViewWidget : ui.Widget {
    CodeView; ui.Hidden; ui.Control; ui.CustomDraw; ui.Position;
    ui.Box(float2(64, 64)); ui.Style(255, 255, 0);
}

/// Registers a view widget entity so HandleInput places and updates it.
public void bindView(uint which, Entity view)
{
    if (which < Views) ViewWork.views[which] = view;
}

/// Updates scroll, hover, drag, fold and zoom events from input, and places each view widget at its head rect.
public void HandleInput() { UpdateViews(); }

float columnWidth(float em) { return text.TextAdvance * em / text.TextEm; }
float lineHeight(float em) { return round(em * 20.0 / 14); }
float gutterWidth(float em) { return round(em * 44.0 / 14); }
float textEdge(float em) { return gutterWidth(em) + Inset; }
float lead(float em, float size) { return text.snappedTop((lineHeight(em) - text.textHeight(size)) * 0.5, size); }
float fromPen(float x, uint code, float size)
{
    float cw = columnWidth(size);
    return x - text.snapPen(floor(x / cw) * cw, code, 1, size);
}
float4 unpack(uint c) { return float4(float(c & 255), float((c >> 8) & 255), float((c >> 16) & 255), float(c >> 24)) / 255; }
float3 over(float3 under, float4 c) { return lerp(under, c.rgb, c.a); }

void emitEvent(uint what, uint view, uint mods, uint place, uint column)
{
    uint n = eventCount[0];
    eventCount[0] = n + 1;
    events[n % MostEvents] = uint4(n + 1, what | (view << 8) | (mods << 16), place, column);
}

int rowAt(uint view, float y, out float into, out uint pinned)
{
    CodeHead h = heads[view];
    CodeState st = states[view];
    float lh = lineHeight(h.em);
    into = 0;
    pinned = 0;
    int top = int(floor(st.top)) - int(h.first);
    if (top >= 0 && top < int(h.rows)) {
        CodeRow t = rows[view * MostRows + uint(top)];
        uint pins = t.pinned1 != 0 ? 2 : t.pinned0 != 0 ? 1 : 0;
        if (y < Inset + float(pins) * lh && pins > 0) {
            pinned = pins;
            if (y < Inset) return -1;
            uint at = uint((y - Inset) / lh);
            into = y - Inset - float(at) * lh;
            return int(at == 0 ? t.pinned0 : t.pinned1) - 1;
        }
    }
    float down = y - Inset + round(st.top * lh);
    if (down < 0) return -1;
    float row = floor(down / lh);
    into = down - row * lh;
    int at = int(row) - int(h.first);
    return at >= 0 && at < int(h.rows) ? at : -1;
}

float columnAt(uint view, float x)
{
    CodeHead h = heads[view];
    return (max(x, textEdge(h.em)) - textEdge(h.em)) / columnWidth(h.em) + states[view].left;
}

void UpdateViews()
{
    uint mods = (keyHeld(KeyLeftShift) || keyHeld(KeyRightShift) ? ModShift : 0)
        | (keyHeld(KeyLeftCtrl) || keyHeld(KeyRightCtrl) ? ModCtrl : 0)
        | (keyHeld(KeyLeftAlt) || keyHeld(KeyRightAlt) ? ModAlt : 0);
    for (uint v = 0; v < Views; v++) {
        Entity view = ViewWork.views[v];
        CodeHead h = heads[v];
        CodeState st = states[v];
        bool shows = (h.flags & HeadShows) != 0 && h.em > 0;
        if (has<CodeView>(view)) {
            cmd.Set(view, ui.Hidden, !shows);
            at<ui.Position>(view)->offset = h.rect.xy;
            at<ui.Box>(view)->minSize = max(h.rect.zw, float2(1, 1));
        }
        bool overView = has<CodeView>(view) && ui.PointerState.hovered == view;
        st.hoverLine = 0;
        if (!shows) { st.held = 0; states[v] = st; continue; }

        float lh = lineHeight(h.em);
        float2 size = max(h.rect.zw, float2(1, 1)), at = Pointer.position - h.rect.xy;
        st.fitRows = floor(max(size.y - Inset * 2, lh) / lh);
        st.fitColumns = floor(max(size.x - h.ruler - textEdge(h.em) - Inset, 1) / columnWidth(h.em));
        if (st.number != h.number + 1) { st.top += float(h.shift); st.number = h.number + 1; }
        if (st.scrollAck != h.scrollNumber) { st.scrollAck = h.scrollNumber; st.top = h.scrollRow; st.left = h.scrollColumn; }
        if (overView && Pointer.wheel != 0) {
            if ((mods & ModCtrl) != 0) emitEvent(EventZoom, v, mods, 0, uint(Pointer.wheel));
            else if ((mods & ModShift) != 0) st.left -= float(Pointer.wheel * WheelColumns);
            else st.top -= float(Pointer.wheel * WheelRows);
        }
        bool ruler = at.x >= size.x - h.ruler;
        if (overView && (Pointer.pressed & 1) != 0) st.held = ruler ? HeldRuler : HeldText;
        bool press = overView && !ruler && (Pointer.pressed & 1) != 0;
        bool second = overView && !ruler && (Pointer.pressed & 2) != 0;
        if (st.held == HeldRuler) st.top = floor(saturate(at.y / size.y) * float(h.total) - st.fitRows * 0.5);
        if (st.held == HeldText && !press) {
            float past = at.y < 0 ? at.y : max(at.y - size.y, 0);
            st.top += (past == 0 ? 0 : sign(past) * 12 + past * 0.5) * dt;
        }
        st.left = clamp(st.left, 0, max(float(h.widest) + 4 - st.fitColumns, 0));
        st.top = clamp(st.top, 0, float(max(h.total, 1) - 1));
        states[v] = st;

        float into;
        uint pinned;
        int row = rowAt(v, clamp(at.y, Inset, size.y - 1), into, pinned);
        float column = columnAt(v, at.x);
        if (row < 0 && h.rows > 0 && h.first + h.rows >= h.total) row = int(h.rows) - 1;
        if (row >= 0) {
            CodeRow r = rows[v * MostRows + uint(row)];
            uint place = r.line | ((r.flags & RowNote) != 0 ? EventNote : 0);
            uint nearest = uint(max(round(column), 0)), cell = uint(max(floor(column), 0));
            bool gutter = at.x < textEdge(h.em);
            if (overView && !gutter && !ruler && (r.flags & RowNote) == 0 && cell < r.count) {
                st.hoverLine = r.line + 1;
                st.hoverColumn = cell;
                st.hoverTop = at.y - into;
            }
            if (press || second) {
                bool pill = !gutter && cell < r.count && (cells[v * MostCells + r.first + cell].glyph & CellFold) != 0;
                if (press && (r.flags & RowFolds) != 0 && (gutter || pill)) { emitEvent(EventFold, v, mods, place, 0); st.held = 0; }
                else emitEvent(second ? EventSecondary : EventPress, v, mods, place, nearest);
                st.lastRow = place;
                st.lastColumn = nearest;
            } else if (overView && !ruler && (Pointer.pressed & 4) != 0) emitEvent(EventMiddle, v, mods, place, nearest);
            else if (st.held == HeldText && (place != st.lastRow || nearest != st.lastColumn)) {
                emitEvent(EventDrag, v, mods, place, nearest);
                st.lastRow = place;
                st.lastColumn = nearest;
            }
        }
        if (st.held != 0 && (Pointer.held & 1) == 0) {
            if (st.held == HeldText) emitEvent(EventRelease, v, mods, 0, 0);
            st.held = 0;
        }
        st.caretIdle = st.caretMoved == h.caretMoved ? st.caretIdle + dt : 0;
        st.caretMoved = h.caretMoved;
        states[v] = st;
    }
}

float3 drawTextCell(uint view, CodeRow r, float column, float into, float em, float3 under)
{
    if (column < 0 || uint(column) >= r.count) return under;
    float cw = columnWidth(em), lh = lineHeight(em), l = lead(em, em);
    uint base = view * MostCells + r.first, at = uint(column);
    CodeCell c = cells[base + at];
    float x = frac(column) * cw;
    float3 col = over(under, unpack(c.fill));
    if ((c.glyph & CellStray) != 0 && into >= 1 && into < lh - 1) col = over(col, colours[InkStray]);
    if ((c.glyph & CellBoxed) != 0 && into >= 1 && into < lh - 1) col = over(col, colours[InkBox]);
    if ((c.glyph & CellSwatch) != 0) {
        float side = round(lh * 0.5);
        float2 d = abs(float2(x - cw * 0.5, into - lh * 0.5));
        float m = max(d.x, d.y);
        if (m < side * 0.5) col = over(col, colours[InkRing]);
        if (m < side * 0.5 - 1) col = over(colours[InkBack].rgb, unpack(c.ink));
        return col;
    }
    if ((c.glyph & CellLabel) != 0) {
        uint place = (c.glyph >> 8) & 255, count = (c.glyph >> 16) & 255;
        float small = round(em * 11.0 / 14), sw = columnWidth(small);
        float room = float(count + 1) * cw, width = float(count) * sw;
        float lx = float(place) * cw + x - (room - width - cw) * 0.5;
        if (lx >= -4 && lx < width + 4 && into >= 3 && into < lh - 3) col = over(col, colours[InkPill]);
        if (lx >= 0 && lx < width) {
            uint k = uint(lx / sw);
            uint code = cells[base + at - place + k].glyph & 255;
            float ink = text.glyphCoverage(code, 1, float2(fromPen(lx, code, small), into - lead(em, small)), small);
            col = over(col, float4(colours[InkLabel].rgb, colours[InkLabel].a * ink));
        }
        return col;
    }
    if ((c.glyph & CellFold) != 0 && into >= 2 && into < lh - 2) col = over(col, colours[InkPill]);
    bool dots = (c.glyph & CellDots) != 0;
    if (((c.glyph & CellLine) != 0 || (dots && fmod(column * cw, 4) < 2)) && into >= lh - 3 && into < lh - 1)
        col = over(col, unpack(r.mark));
    float4 ink = unpack(c.ink);
    if ((c.glyph & CellLink) != 0 && into >= lh - 3 && into < lh - 2) col = over(col, ink);
    uint code = c.glyph & 255;
    return over(col, float4(ink.rgb, ink.a * text.glyphCoverage(code, 1, float2(fromPen(column * cw, code, em), into - l), em)));
}

float3 drawGutter(CodeRow r, float x, float into, float em, bool lit, float3 col)
{
    float cw = columnWidth(em), lh = lineHeight(em), gutter = gutterWidth(em);
    float back = (gutter - 8 - x) / cw;
    uint n = r.line + 1;
    if (back >= 0) {
        uint digit = uint(back);
        for (uint i = 0; i < digit; i++) n /= 10;
        if (n > 0) {
            float4 ink = colours[lit ? InkPlain : InkNumber];
            uint code = '0' + n % 10;
            float gx = x - gutter + 8 - text.snapPen(-float(digit + 1) * cw, code, 1, em);
            col = over(col, float4(ink.rgb, ink.a * text.glyphCoverage(code, 1, float2(gx, into - lead(em, em)), em)));
        }
    }
    if ((r.flags & RowFolds) == 0) return col;
    bool folded = (r.flags & RowFolded) != 0;
    float halfSize = lh * 3.5 / 20;
    float2 q = float2(x - gutter - 1, into - lh * 0.5);
    if (folded) q = q.yx;
    float inside = min(q.y + halfSize * 0.5, (halfSize - q.y) * 0.667 - abs(q.x));
    return over(col, float4(colours[folded ? InkPlain : InkChevron].rgb, colours[folded ? InkPlain : InkChevron].a * saturate(inside + 0.5)));
}

float3 drawRuler(uint view, CodeHead h, float2 p, float2 size)
{
    CodeState st = states[view];
    float3 col = colours[InkBack].rgb;
    float x = p.x - (size.x - h.ruler), total = float(max(h.total, 1));
    if (x < 1) return over(col, colours[InkEdge]);
    float from = size.y * st.top / total;
    if (p.y >= from && p.y < from + max(4, size.y * min(st.fitRows, total) / total)) col = over(col, colours[InkGuide]);
    for (uint i = 0; i < min(h.marks, MostMarks); i++) {
        uint4 m = marks[view * MostMarks + i];
        float high = max(float(m.w), size.y / total), y = min(size.y * float(m.x) / total, size.y - float(m.w));
        if (p.y >= y && p.y < y + high && x >= float(m.z) && x < h.ruler - float(m.z)) col = over(col, unpack(m.y));
    }
    return col;
}

float3 drawBody(uint v, CodeHead h, float2 p, float2 size)
{
    CodeState st = states[v];
    float3 col = colours[InkBack].rgb;
    float em = h.em, lh = lineHeight(em), cw = columnWidth(em), edge = textEdge(em), right = size.x - h.ruler;
    float into;
    uint pinned;
    int at = rowAt(v, p.y, into, pinned);
    if (at >= 0) {
        CodeRow r = rows[v * MostRows + uint(at)];
        bool note = (r.flags & RowNote) != 0;
        uint row = h.first + uint(at);
        bool gutter = p.x < edge;
        if (pinned == 0 && !gutter) {
            for (uint b = 0; b < min(h.bands, MostBands); b++) {
                if ((r.bands & (1 << b)) == 0) continue;
                CodeBand band = bands[v * MostBands + b];
                float l = edge + band.inset, w = right - 4 - edge - band.inset * 2, x = p.x - l;
                if (x < 0 || x >= w) continue;
                col = over(col, unpack(band.fill));
                float4 line = unpack(band.edge);
                if (x < 2) col = over(col, line);
                else if (x >= w - 1 || (row == band.first && into < 1) || (row == band.last && into >= lh - 1))
                    col = over(col, float4(line.rgb, line.a * 0.45));
            }
        }
        bool caretRow = row == h.caretRow && pinned == 0;
        if (r.tint != 0) col = over(col, unpack(r.tint));
        else if (caretRow && (h.flags & HeadFocused) != 0) col = over(col, colours[InkCaretLine]);
        if (gutter) {
            if (!note) col = drawGutter(r, p.x, into, em, caretRow, col);
        } else {
            float across = p.x - edge + round(st.left * cw), column = across / cw;
            if (across < float(r.guides) * cw && fmod(across, cw * 4) < 1) col = over(col, colours[InkGuide]);
            col = drawTextCell(v, r, column, into, em, col);
            if (r.noteCount > 0) {
                float start = round(max(edge + (float(r.count) + 2) * cw - round(st.left * cw), right - Inset - float(r.noteCount) * cw));
                float k = (p.x - start) / cw;
                if (start + float(r.noteCount) * cw <= right && k >= 0 && k < float(r.noteCount)) {
                    CodeCell c = cells[v * MostCells + r.noteFirst + uint(k)];
                    float4 ink = unpack(c.ink);
                    uint code = c.glyph & 255;
                    col = over(col, float4(ink.rgb, ink.a * text.glyphCoverage(code, 1, float2(fromPen(p.x - start, code, em), into - lead(em, em)), em)));
                }
            }
            if (pinned == 0 && !note && (h.flags & HeadFocused) != 0 && into >= 2 && into < lh - 2 && (st.caretIdle < 0.5 || frac(st.caretIdle) < 0.5)) {
                for (uint i = 0; i < min(h.carets, MostCarets); i++) {
                    uint2 caret = carets[v * MostCarets + i];
                    float x = across - float(caret.y) * cw;
                    if (caret.x == row && x >= -1 && x < 1) col = over(col, colours[InkCaret]);
                }
            }
        }
    }
    if (pinned == 0) {
        uint above;
        float unused;
        rowAt(v, p.y - 1, unused, above);
        if (above > 0) col = over(col, colours[InkGuide]);
    }
    return col;
}

colour CodeViewLook(in CodeView view, in ui.Box b, Pixel px)
{
    uint v = min(view.which, Views - 1);
    CodeHead h = heads[v];
    if ((h.flags & HeadShows) == 0 || h.em <= 0) return float4(0);
    float2 size = max(b.rect.zw, float2(1, 1)), p = px.local + 0.5 * size;
    return float4(p.x >= size.x - h.ruler ? drawRuler(v, h, p, size) : drawBody(v, h, p, size), 1);
}
