module ui.ui2d_code_view;
use ui.ui2d;
use ui.ui2d_draw;
use ui.ui2d_click;
use ui.ui2d_code;
use engine.input;
use engine.text;

// How `ui.ui2d_code`'s views behave and look: scrolling, hitting, dragging and the one look that draws a view.

const float CodeInset = 10.0;               // over the first row, and between the gutter and the text
const int CodeWheelRows = 3, CodeWheelColumns = 8;
const uint CodeHeldText = 1u, CodeHeldRuler = 2u;

float codeColumnWidth(float em) { return TextAdvance * em / TextEm; }
float codeLineHeight(float em) { return round(em * 20.0 / 14.0); }
float codeGutter(float em) { return round(em * 44.0 / 14.0); }
float codeTextEdge(float em) { return codeGutter(em) + CodeInset; }
/// Where a line of text `size` pixels to the em starts down a row of `em`'s.
float codeLead(float em, float size) { return textTop((codeLineHeight(em) - textHeight(size)) * 0.5, size); }
/// How far `x` pixels along a run of text `size` pixels to the em is from where its cell draws character `code`'s pen.
float codeFromPen(float x, uint code, float size)
{
    float cw = codeColumnWidth(size);
    return x - textPen(floor(x / cw) * cw, code, 1u, size);
}
float4 codeUnpack(uint c) { return float4(float(c & 255u), float((c >> 8u) & 255u), float((c >> 16u) & 255u), float(c >> 24u)) / 255.0; }
float3 codeOver(float3 under, float4 c) { return lerp(under, c.rgb, c.a); }

void codeEmit(uint what, uint view, uint mods, uint place, uint column)
{
    uint n = codeEventCount[0];
    codeEventCount[0] = n + 1u;
    codeEvents[n % CodeMostEvents] = uint4(n + 1u, what | (view << 8u) | (mods << 16u), place, column);
}

/// The window's row at `y` pixels down the view (a pinned header's while it covers the rows), and how far down that row;
/// -1 over the first row or past the last one sent.
int codeRowAt(uint view, float y, out float into, out uint pinned)
{
    CodeHead h = codeHeads[view];
    CodeState st = codeStates[view];
    float lh = codeLineHeight(h.em);
    into = 0.0;
    pinned = 0u;
    int top = int(floor(st.top)) - int(h.first);
    if (top >= 0 && top < int(h.rows)) {
        CodeRow t = codeRows[view * CodeMostRows + uint(top)];
        uint pins = t.pinned1 != 0u ? 2u : t.pinned0 != 0u ? 1u : 0u;
        if (y < CodeInset + float(pins) * lh && pins > 0u) {
            pinned = pins;
            if (y < CodeInset) return -1;
            uint at = uint((y - CodeInset) / lh);
            into = y - CodeInset - float(at) * lh;
            return int(at == 0u ? t.pinned0 : t.pinned1) - 1;
        }
    }
    float down = y - CodeInset + round(st.top * lh);
    if (down < 0.0) return -1;
    float row = floor(down / lh);
    into = down - row * lh;
    int at = int(row) - int(h.first);
    return at >= 0 && at < int(h.rows) ? at : -1;
}

/// The column drawn at `x` pixels across the view, not rounded.
float codeColumnAt(uint view, float x)
{
    CodeHead h = codeHeads[view];
    return (max(x, codeTextEdge(h.em)) - codeTextEdge(h.em)) / codeColumnWidth(h.em) + codeStates[view].left;
}

uint codeMods(KeyBits k)
{
    return (keyHeld(k, KeyLeftShift) || keyHeld(k, KeyRightShift) ? UiModShift : 0u)
        | (keyHeld(k, KeyLeftCtrl) || keyHeld(k, KeyRightCtrl) ? UiModCtrl : 0u)
        | (keyHeld(k, KeyLeftAlt) || keyHeld(k, KeyRightAlt) ? CodeModAlt : 0u);
}

system ui2d_code_hover
    after ui2d_widget_win
    each entity e (in CodeView v) with UiHovered
{
    list uint hovered[2];
    hovered[min(v.which, CodeViews - 1u)] = 1u;
}

// Where each view goes: what the app asks for, the wheel, the ruler, a drag past its edge; then what the pointer does in it.
public system ui2d_code_point
    after ui2d_code_hover, input_ingest
    once
{
    uint input = input_ingest.state[0];
    if (input == 0u || !has<Pointer>(input - 1u)) return;
    Pointer p = get<Pointer>(input - 1u);
    uint mods = has<KeyBits>(input - 1u) ? codeMods(get<KeyBits>(input - 1u)) : 0u;
    for (uint v = 0u; v < CodeViews; v++) {
        CodeHead h = codeHeads[v];
        CodeState st = codeStates[v];
        bool over = ui2d_code_hover.hovered[v] != 0u;
        ui2d_code_hover.hovered[v] = 0u;
        st.hoverLine = 0u;
        if ((h.flags & CodeHeadShows) == 0u || h.em <= 0.0) { st.held = 0u; codeStates[v] = st; continue; }
        float lh = codeLineHeight(h.em);
        float2 size = h.rect.zw, at = p.at - h.rect.xy;
        st.fitRows = floor(max(size.y - CodeInset * 2.0, lh) / lh);
        st.fitColumns = floor(max(size.x - h.ruler - codeTextEdge(h.em) - CodeInset, 1.0) / codeColumnWidth(h.em));
        if (st.number != h.number + 1u) { st.top += float(h.shift); st.number = h.number + 1u; }
        if (st.scrollAck != h.scrollNumber) { st.scrollAck = h.scrollNumber; st.top = h.scrollRow; st.left = h.scrollColumn; }
        if (over && p.wheel != 0) {
            if ((mods & UiModCtrl) != 0u) codeEmit(CodeEventZoom, v, mods, 0u, uint(p.wheel));
            else if ((mods & UiModShift) != 0u) st.left -= float(p.wheel * CodeWheelColumns);
            else st.top -= float(p.wheel * CodeWheelRows);
        }
        bool ruler = at.x >= size.x - h.ruler;
        if (over && (p.pressed & 1u) != 0u) st.held = ruler ? CodeHeldRuler : CodeHeldText;
        bool press = over && !ruler && (p.pressed & 1u) != 0u;
        bool second = over && !ruler && (p.pressed & 2u) != 0u;
        if (st.held == CodeHeldRuler) st.top = floor(saturate(at.y / max(size.y, 1.0)) * float(h.total) - st.fitRows * 0.5);
        if (st.held == CodeHeldText && !press) {
            float past = at.y < 0.0 ? at.y : max(at.y - size.y, 0.0);
            st.top += (past == 0.0 ? 0.0 : sign(past) * 12.0 + past * 0.5) * dt;
        }
        st.left = clamp(st.left, 0.0, max(float(h.widest) + 4.0 - st.fitColumns, 0.0));
        st.top = clamp(st.top, 0.0, float(max(h.total, 1u) - 1u));
        codeStates[v] = st;

        float into;
        uint pinned;
        int row = codeRowAt(v, clamp(at.y, CodeInset, size.y - 1.0), into, pinned);
        float column = codeColumnAt(v, at.x);
        // Past the last row a press lands on it.
        if (row < 0 && h.rows > 0u && h.first + h.rows >= h.total) row = int(h.rows) - 1;
        if (row >= 0) {
            CodeRow r = codeRows[v * CodeMostRows + uint(row)];
            uint place = r.line | ((r.flags & CodeRowNote) != 0u ? CodeEventNote : 0u);
            uint nearest = uint(max(round(column), 0.0)), cell = uint(max(floor(column), 0.0));
            bool gutter = at.x < codeTextEdge(h.em);
            if (over && !gutter && !ruler && (r.flags & CodeRowNote) == 0u && cell < r.count) {
                st.hoverLine = r.line + 1u;
                st.hoverColumn = cell;
                st.hoverTop = at.y - into;
            }
            if (press || second) {
                bool pill = !gutter && cell < r.count && (codeCells[v * CodeMostCells + r.first + cell].glyph & CodeCellFold) != 0u;
                if (press && (r.flags & CodeRowFolds) != 0u && (gutter || pill)) { codeEmit(CodeEventFold, v, mods, place, 0u); st.held = 0u; }
                else codeEmit(second ? CodeEventSecondary : CodeEventPress, v, mods, place, nearest);
                st.lastRow = place;
                st.lastColumn = nearest;
            } else if (st.held == CodeHeldText && (place != st.lastRow || nearest != st.lastColumn)) {
                codeEmit(CodeEventDrag, v, mods, place, nearest);
                st.lastRow = place;
                st.lastColumn = nearest;
            }
        }
        if (st.held != 0u && (p.held & 1u) == 0u) {
            if (st.held == CodeHeldText) codeEmit(CodeEventRelease, v, mods, 0u, 0u);
            st.held = 0u;
        }
        st.caretIdle = st.caretMoved == h.caretMoved ? st.caretIdle + dt : 0.0;
        st.caretMoved = h.caretMoved;
        codeStates[v] = st;
    }
}

/// A row's cells at column `column` (not rounded), over `under`.
float3 codeText(uint view, CodeRow r, float column, float into, float em, float3 under)
{
    if (column < 0.0 || uint(column) >= r.count) return under;
    float cw = codeColumnWidth(em), lh = codeLineHeight(em), lead = codeLead(em, em);
    uint base = view * CodeMostCells + r.first, at = uint(column);
    CodeCell c = codeCells[base + at];
    float x = frac(column) * cw;
    float3 col = codeOver(under, codeUnpack(c.fill));
    if ((c.glyph & CodeCellStray) != 0u && into >= 1.0 && into < lh - 1.0) col = codeOver(col, codeColours[CodeInkStray]);
    if ((c.glyph & CodeCellBoxed) != 0u && into >= 1.0 && into < lh - 1.0) col = codeOver(col, codeColours[CodeInkBox]);
    if ((c.glyph & CodeCellSwatch) != 0u) {
        float side = round(lh * 0.5);
        float2 d = abs(float2(x - cw * 0.5, into - lh * 0.5));
        float m = max(d.x, d.y);
        if (m < side * 0.5) col = codeOver(col, codeColours[CodeInkRing]);
        if (m < side * 0.5 - 1.0) col = codeOver(codeColours[CodeInkBack].rgb, codeUnpack(c.ink));
        return col;
    }
    if ((c.glyph & CodeCellLabel) != 0u) {
        // A label: its run in a smaller face, centred in its room on a pill.
        uint place = (c.glyph >> 8u) & 255u, count = (c.glyph >> 16u) & 255u;
        float small = round(em * 11.0 / 14.0), sw = codeColumnWidth(small);
        float room = float(count + 1u) * cw, width = float(count) * sw;
        float lx = float(place) * cw + x - (room - width - cw) * 0.5;
        if (lx >= -4.0 && lx < width + 4.0 && into >= 3.0 && into < lh - 3.0) col = codeOver(col, codeColours[CodeInkPill]);
        if (lx >= 0.0 && lx < width) {
            uint k = uint(lx / sw);
            uint code = codeCells[base + at - place + k].glyph & 255u;
            float ink = textMonoInk(code, float2(codeFromPen(lx, code, small), into - codeLead(em, small)), small);
            col = codeOver(col, float4(codeColours[CodeInkLabel].rgb, codeColours[CodeInkLabel].a * ink));
        }
        return col;
    }
    if ((c.glyph & CodeCellFold) != 0u && into >= 2.0 && into < lh - 2.0) col = codeOver(col, codeColours[CodeInkPill]);
    bool dots = (c.glyph & CodeCellDots) != 0u;
    if (((c.glyph & CodeCellLine) != 0u || (dots && fmod(column * cw, 4.0) < 2.0)) && into >= lh - 3.0 && into < lh - 1.0)
        col = codeOver(col, codeUnpack(r.mark));
    float4 ink = codeUnpack(c.ink);
    return codeOver(col, float4(ink.rgb, ink.a * textMonoInk(c.glyph & 255u, float2(codeFromPen(column * cw, c.glyph & 255u, em), into - lead), em)));
}

/// The line numbers' column: the number against its right edge, and the chevron of a block that folds.
float3 codeGutterAt(CodeRow r, float x, float into, float em, bool lit, float3 col)
{
    float cw = codeColumnWidth(em), lh = codeLineHeight(em), gutter = codeGutter(em);
    float back = (gutter - 8.0 - x) / cw;
    uint n = r.line + 1u;
    if (back >= 0.0) {
        uint digit = uint(back);
        for (uint i = 0u; i < digit; i++) n /= 10u;
        if (n > 0u) {
            float4 ink = codeColours[lit ? CodeInkPlain : CodeInkNumber];
            col = codeOver(col, float4(ink.rgb, ink.a * textMonoInk(48u + n % 10u, float2(x - gutter + 8.0 - textPen(-float(digit + 1u) * cw, 48u + n % 10u, 1u, em), into - codeLead(em, em)), em)));
        }
    }
    if ((r.flags & CodeRowFolds) == 0u) return col;
    bool folded = (r.flags & CodeRowFolded) != 0u;
    float half = lh * 3.5 / 20.0;
    float2 q = float2(x - gutter - 1.0, into - lh * 0.5);
    if (folded) q = q.yx;
    // A triangle pointing along +y: from -half/2 to half.
    float inside = min(q.y + half * 0.5, (half - q.y) * 0.667 - abs(q.x));
    return codeOver(col, float4(codeColours[folded ? CodeInkPlain : CodeInkChevron].rgb, codeColours[folded ? CodeInkPlain : CodeInkChevron].a * saturate(inside + 0.5)));
}

/// The whole text down the right edge: the rows shown as a window on it, the app's marks, the caret's line.
float3 codeRuler(uint view, CodeHead h, float2 p, float2 size)
{
    CodeState st = codeStates[view];
    float3 col = codeColours[CodeInkBack].rgb;
    float x = p.x - (size.x - h.ruler), total = float(max(h.total, 1u)), least = 4.0;
    if (x < 1.0) return codeOver(col, codeColours[CodeInkEdge]);
    float from = size.y * st.top / total;
    if (p.y >= from && p.y < from + max(least, size.y * min(st.fitRows, total) / total)) col = codeOver(col, codeColours[CodeInkGuide]);
    for (uint i = 0u; i < min(h.marks, CodeMostMarks); i++) {
        uint4 m = codeMarks[view * CodeMostMarks + i];
        float high = max(float(m.w), size.y / total), y = min(size.y * float(m.x) / total, size.y - float(m.w));
        if (p.y >= y && p.y < y + high && x >= float(m.z) && x < h.ruler - float(m.z)) col = codeOver(col, codeUnpack(m.y));
    }
    return col;
}

/// The gutter and the text at `p` pixels from the view's top left.
float3 codeBody(uint v, CodeHead h, float2 p, float2 size)
{
    CodeState st = codeStates[v];
    float3 col = codeColours[CodeInkBack].rgb;
    float em = h.em, lh = codeLineHeight(em), cw = codeColumnWidth(em), edge = codeTextEdge(em), right = size.x - h.ruler;
    float into;
    uint pinned;
    int at = codeRowAt(v, p.y, into, pinned);
    if (at >= 0) {
        CodeRow r = codeRows[v * CodeMostRows + uint(at)];
        bool note = (r.flags & CodeRowNote) != 0u;
        uint row = h.first + uint(at);
        bool gutter = p.x < edge;
        if (pinned == 0u && !gutter) {
            for (uint b = 0u; b < min(h.bands, CodeMostBands); b++) {
                if ((r.bands & (1u << b)) == 0u) continue;
                CodeBand band = codeBands[v * CodeMostBands + b];
                float l = edge + band.inset, w = right - 4.0 - edge - band.inset * 2.0, x = p.x - l;
                if (x < 0.0 || x >= w) continue;
                col = codeOver(col, codeUnpack(band.fill));
                float4 line = codeUnpack(band.edge);
                if (x < 2.0) col = codeOver(col, line);
                else if (x >= w - 1.0 || (row == band.first && into < 1.0) || (row == band.last && into >= lh - 1.0)) col = codeOver(col, float4(line.rgb, line.a * 0.45));
            }
        }
        bool caretRow = row == h.caretRow && pinned == 0u;
        if (r.tint != 0u) col = codeOver(col, codeUnpack(r.tint));
        else if (caretRow && (h.flags & CodeHeadFocused) != 0u) col = codeOver(col, codeColours[CodeInkCaretLine]);
        if (gutter) {
            if (!note) col = codeGutterAt(r, p.x, into, em, caretRow, col);
        } else {
            float across = p.x - edge + round(st.left * cw), column = across / cw;
            if (across < float(r.guides) * cw && fmod(across, cw * 4.0) < 1.0) col = codeOver(col, codeColours[CodeInkGuide]);
            col = codeText(v, r, column, into, em, col);
            if (r.noteCount > 0u) {
                float start = round(max(edge + (float(r.count) + 2.0) * cw - round(st.left * cw), right - CodeInset - float(r.noteCount) * cw));
                float k = (p.x - start) / cw;
                if (start + float(r.noteCount) * cw <= right && k >= 0.0 && k < float(r.noteCount)) {
                    CodeCell c = codeCells[v * CodeMostCells + r.noteFirst + uint(k)];
                    float4 ink = codeUnpack(c.ink);
                    col = codeOver(col, float4(ink.rgb, ink.a * textMonoInk(c.glyph & 255u, float2(codeFromPen(p.x - start, c.glyph & 255u, em), into - codeLead(em, em)), em)));
                }
            }
            if (pinned == 0u && !note && (h.flags & CodeHeadFocused) != 0u && into >= 2.0 && into < lh - 2.0 && (st.caretIdle < 0.5 || frac(st.caretIdle) < 0.5)) {
                for (uint i = 0u; i < min(h.carets, CodeMostCarets); i++) {
                    uint2 caret = codeCarets[v * CodeMostCarets + i];
                    float x = across - float(caret.y) * cw;
                    if (caret.x == row && x >= -1.0 && x < 1.0) col = codeOver(col, codeColours[CodeInkCaret]);
                }
            }
        }
    }
    // The rule under the pinned headers.
    if (pinned == 0u) {
        uint above;
        float unused;
        codeRowAt(v, p.y - 1.0, unused, above);
        if (above > 0u) col = codeOver(col, codeColours[CodeInkGuide]);
    }
    return col;
}

system ui2d_code_look
    each fragment px of entity e (in CodeView view)
{
    uint v = min(view.which, CodeViews - 1u);
    CodeHead h = codeHeads[v];
    if ((h.flags & CodeHeadShows) == 0u || h.em <= 0.0) discard;
    float2 size = max(px.rectSize, float2(1.0, 1.0)), p = px.uv * size;
    merge float4(p.x >= size.x - h.ruler ? codeRuler(v, h, p, size) : codeBody(v, h, p, size), 1.0) into e.target with blend mix;
}
