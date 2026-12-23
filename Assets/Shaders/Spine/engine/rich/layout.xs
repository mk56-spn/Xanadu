module engine.rich.layout;
using engine.rich.glyphs;
using engine.rich.markup;
using engine.rich.dispatch;
using engine.font.sfnt;
using engine.font.files;
using engine.font.variations;
using engine.font.cache;
using engine.font.otl;
using engine.font.shape;

// One text laid out, on one thread: its markup read, styled, shaped, wrapped and aligned into glyphs, shared style spans,
// per-span effect records and packed 1-word quads.

pool Buffer shapeDigests { type: uint4, rows: 512 };

singleton Shaping { uint ready; }

public void PrepareShaping()
{
    if (Shaping.ready == 0) MakeShapeDigests();
}

[Threads(512)]
void MakeShapeDigests(uint i)
{
    uint* f = fontSans.slot(0);
    FontFace face = fontFace(f);
    uint table = i < 256 ? face.gsub : face.gpos;
    uint l = i & 255;
    uint4 d = uint4(0);
    if (table != 0 && l < fontOtU16(f, table + fontOtU16(f, table + 8)))
        d = fontOtDigestOf(f, fontOtLookup(f, table, l), i < 256 ? 7 : 9);
    shapeDigests[i] = d;
    if (i == 0) Shaping.ready = 1;
}

/// Single scan over markup returning upper bounds for (glyphs, spans, effects).
public uint3 countMarkupRoom(uint* words, uint length)
{
    uint outside = 0, tags = 0;
    uint i = 0;
    while (i < length) {
        uint b = markupByte(words, i);
        if (b == '[') {
            tags++;
            uint p = i + 1;
            while (p < length && p - (i + 1) < 64 && markupByte(words, p) != ']') p++;
            if (p < length && markupByte(words, p) == ']') { i = p + 1; continue; }
        }
        outside++;
        i++;
    }
    uint spans = tags + 1;
    return uint3(max(outside + tags, 1u), spans, max(spans * 2u, 4u));
}

public struct LayoutOptions {
    float size;
    float spacing;
    float4 colour;
    float charsPerSecond;
    uint align;
    uint code;
    float weight;
    float width;
    bool alwaysShown;
};

public struct LaidText {
    uint glyphs;
    uint spans;
    uint effects;
    uint quads;
    float height;
    float typedAt;
    float revealedAt;
    bool links;
    bool complex;           // needs RichComplex look (Ink/Under effects, reveal Ink effects, spoiler)
    bool alwaysShown;       // keep unrevealed glyphs drawn (karaoke)
    bool missed;
};

struct Lines {
    RichGlyph* out;
    RichSpan* spans;
    RichEffect* fxOut;
    uint room;
    uint spanRoom;
    uint fxRoom;
    uint count;
    uint spanCount;
    uint fxCount;
    uint curSpan;
    bool spanDirty;
    uint start;
    uint breakAt;
    float x, inkX;
    float breakX, breakInk;
    float y;
    float indent;
    uint align;
    bool open, canBreak, wrapped;
    float typeAt, clusterAt, revealedAt;
    bool links;
    bool complex;
    bool alwaysShown;
    float width, spacing;
    float2 metrics;
};

void placeLine(inout Lines L, uint from, uint to, float content, bool paragraphEnd, float emptySize)
{
    float asc = 0, desc = 0;
    uint spaces = 0;
    for (uint k = from; k < to; k++) {
        RichGlyph g = L.out[k];
        float sz = L.spans[glyphSpan(g)].size;
        asc = max(asc, L.metrics.x * sz - g.at.y);
        desc = max(desc, L.metrics.y * sz + g.at.y);
        if ((glyphFlags(g) & GlyphSpace) != 0 && g.at.x < content) spaces++;
    }
    if (to == from) { asc = L.metrics.x * emptySize; desc = L.metrics.y * emptySize; }
    float height = (asc + desc) * L.spacing;
    float free = max(L.width - L.indent - content, 0);
    float shift = L.align == 1 ? free * 0.5 : L.align == 2 ? free : 0;
    float extra = (L.align == 3 && !paragraphEnd && spaces > 0) ? free / float(spaces) : 0;
    float baseline = L.y + (height - asc - desc) * 0.5 + asc;
    uint seen = 0;
    uint packedHeight = packLineHeight(height);
    for (uint k = from; k < to; k++) {
        RichGlyph g = L.out[k];
        float x = L.indent + shift + g.at.x + extra * float(seen);
        float adv = glyphAdvance(g);
        if ((glyphFlags(g) & GlyphSpace) != 0 && g.at.x < content) { adv += extra; seen++; }
        g.at = float2(x, baseline + g.at.y + g.lineTop);
        g.lineTop = L.y;
        g.sourceAdvance = packSourceAdvance(glyphSource(g), adv);
        g.lineHeight = packedHeight;
        L.out[k] = g;
    }
    L.y += height;
}

void breakLine(inout Lines L, float emptySize)
{
    placeLine(L, L.start, L.count, L.inkX, true, emptySize);
    L.start = L.count;
    L.x = 0;
    L.inkX = 0;
    L.canBreak = false;
    L.open = false;
    L.wrapped = false;
}

void wrapLine(inout Lines L, float emptySize)
{
    if (L.canBreak && L.breakAt > L.start) {
        placeLine(L, L.start, L.breakAt, L.breakInk, false, emptySize);
        for (uint k = L.breakAt; k < L.count; k++) L.out[k].at.x -= L.breakX;
        L.x -= L.breakX;
        L.inkX -= L.breakX;
        L.start = L.breakAt;
    } else {
        placeLine(L, L.start, L.count, L.inkX, false, emptySize);
        L.x = 0;
        L.inkX = 0;
        L.start = L.count;
    }
    L.canBreak = false;
    L.wrapped = true;
}

uint ensureSpan(inout Lines L, SpanStyle st)
{
    if (L.spanDirty) {
        if (L.spanCount < L.spanRoom) {
            uint fxOff = L.fxCount;
            uint fxWritten = 0;
            for (uint k = 0; k < st.effectCount; k++) {
                if (L.fxCount < L.fxRoom) {
                    L.fxOut[L.fxCount++] = st.effects[k];
                    fxWritten++;
                }
            }
            RichSpan sp = packSpan(st, fxOff);
            sp.effects = packSpanEffects(fxOff, fxWritten);
            L.curSpan = L.spanCount++;
            L.spans[L.curSpan] = sp;
            if ((sp.flags & (RichSpanHasInk | RichSpanHasUnder | RichSpoiler | RichAlwaysShown)) != 0) L.complex = true;
            if (sp.reveal != 0 && (_richEffectKinds(sp.reveal) & 2u) != 0u) L.complex = true;
            if ((sp.flags & RichAlwaysShown) != 0) L.alwaysShown = true;
        }
        L.spanDirty = false;
    }
    return L.curSpan;
}

struct Piece {
    uint code;
    uint slot;
    float advance;
    float2 offset;
    bool first, last;
    uint source;
    bool hanging;
};

void addPiece(inout Lines L, SpanStyle st, Piece p)
{
    bool space = p.code == ' ' && p.first;
    if (space && L.wrapped && L.count == L.start) return;
    if (!L.open) { L.open = true; L.indent = st.indent; L.align = st.align; }
    if (!space && !p.hanging && p.first && L.x > 0 && L.x + p.advance > L.width - L.indent) wrapLine(L, st.size);
    if (p.first) {
        L.clusterAt = L.typeAt;
        if (!space && st.cps > 0) {
            L.typeAt += 1 / st.cps;
            if (p.code == '.' || p.code == '!' || p.code == '?') L.typeAt += 6 / st.cps;
            else if (p.code == ',' || p.code == ';' || p.code == ':') L.typeAt += 2.5 / st.cps;
        }
    }
    uint span = ensureSpan(L, st);
    RichGlyph g = {};
    g.at = float2(p.hanging ? -st.size * 0.8 : L.x + p.offset.x, st.rise);
    g.slot = p.slot;
    g.revealAt = L.clusterAt;
    g.colour = packColour(st.colour);
    g.lineTop = p.offset.y;
    g.spanFlags = packSpanFlags(span, space ? GlyphSpace : 0);
    g.sourceAdvance = packSourceAdvance(p.source, p.hanging ? st.size * 0.6 : p.advance);
    g.lineHeight = 0;
    L.revealedAt = max(L.revealedAt, L.clusterAt);
    L.links = L.links || st.link != 0;
    if (L.count < L.room) { L.out[L.count] = g; L.count++; }
    if (p.hanging) return;
    L.x += p.advance;
    if (!space) { L.inkX = L.x; L.wrapped = false; }
    if (p.last && (p.code == ' ' || p.code == '-')) {
        L.canBreak = true;
        L.breakAt = L.count;
        L.breakX = L.x;
        L.breakInk = p.code == ' ' ? L.inkX : L.x;
    }
}

uint outlineSlot(FontSet fonts, FontFaces faces, uint font, uint gid, float weight, inout bool missed)
{
    if (fontGlyphData(fontOf(fonts, font), fontFaceOf(faces, font), gid).y == 0) return NoGlyph;
    uint slot = requestGlyph(glyphKey(font, gid, font == FontSans ? weight : 0));
    if (slot == NoGlyph) missed = true;
    return slot;
}

float advanceOf(FontSet fonts, FontFaces faces, uint font, uint gid, float size)
{
    FontFace face = fontFaceOf(faces, font);
    return float(fontMetrics(fontOf(fonts, font), face, gid).x) * size / float(max(face.upem, 1));
}

bool plainPiece(FontSet fonts, FontFaces faces, uint cp, bool code, float size, float weight, inout Piece p, inout bool missed)
{
    uint gid = code ? fontGlyph(fonts.mono, faces.mono, cp) : 0;
    uint2 pick = gid != 0 ? uint2(FontMono, gid) : fontFallback(fonts, faces, cp, 0);
    if (pick.x == FontNone) return false;
    p.code = cp;
    p.slot = outlineSlot(fonts, faces, pick.x, pick.y, weight, missed);
    p.advance = advanceOf(fonts, faces, pick.x, pick.y, size);
    p.offset = float2(0, 0);
    return true;
}

struct Run {
    FontShaped glyphs;
    uint next;
    uint length;
    uint points[64];
    uint sources[64];
};

uint gatherRun(inout Run run, uint* words, uint length, uint first, uint source, uint from, bool alone, float weight)
{
    fontShapeClear(run.glyphs);
    fontShapeAdd(run.glyphs, first);
    run.points[0] = first;
    run.sources[0] = source;
    uint script = fontShapeScript(first);
    uint end = alone ? length : from;
    uint spaceEnd = 0, spaceCount = 0;
    while (end < length && run.glyphs.count < FontShapeRunMost) {
        uint b = markupByte(words, end);
        if (b == '[' || b == '\n' || b == 13) break;
        uint2 cp = b >= 0x80 ? fontUtf8(words, end, length) : uint2(b < 32 ? '?' : b, 1);
        uint s = fontShapeScript(cp.x);
        if (s != 0 && script != 0 && s != script) break;
        script = max(script, s);
        run.points[run.glyphs.count] = cp.x;
        run.sources[run.glyphs.count] = end;
        fontShapeAdd(run.glyphs, cp.x);
        end += cp.y;
        if (cp.x == ' ') { spaceEnd = end; spaceCount = run.glyphs.count; }
    }
    if (!alone && run.glyphs.count == FontShapeRunMost && spaceCount > 0 && end < length && markupByte(words, end) != '['
        && markupByte(words, end) != '\n' && run.points[FontShapeRunMost - 1] != ' ') {
        run.glyphs.count = spaceCount;
        end = spaceEnd;
    }
    run.length = run.glyphs.count;
    uint* f = fontSans.slot(0);
    FontFace face = fontFace(f);
    fontShape(f, face, fontCoords(f, face, weight), shapeDigests.slot(0), run.glyphs);
    run.next = 0;
    return alone ? from : end;
}

Piece runPiece(inout Run run, FontSet fonts, FontFaces faces, float size, float weight, inout bool missed)
{
    uint i = run.next++;
    uint cluster = min(run.glyphs.cluster[i], FontShapeRunMost - 1);
    Piece p = {};
    p.code = run.points[cluster];
    p.source = run.sources[cluster];
    p.first = i == 0 || run.glyphs.cluster[i - 1] != run.glyphs.cluster[i];
    p.last = i + 1 >= run.glyphs.count || run.glyphs.cluster[i + 1] != run.glyphs.cluster[i];
    FontFace face = faces.sans;
    float unit = size / float(max(face.upem, 1));
    int4 at = run.glyphs.pos[i];
    p.advance = float(at.x) * unit;
    p.offset = float2(float(at.y), -float(at.z)) * unit;
    uint gid = run.glyphs.info[i] & 0xFFFF;
    bool blank = p.code == ' ' || (run.glyphs.info[i] & FontInfoIgnorable) != 0;
    p.slot = NoGlyph;
    if (blank) return p;
    if (gid != 0) {
        p.slot = outlineSlot(fonts, faces, FontSans, gid, weight, missed);
        return p;
    }
    uint follows = cluster + 1 < run.length ? run.points[min(cluster + 1, FontShapeRunMost - 1)] : 0;
    uint2 pick = fontFallback(fonts, faces, p.code, follows);
    if (pick.x == FontNone) { p.advance = 0; return p; }
    if (pick.x != FontSans) {
        p.advance = advanceOf(fonts, faces, pick.x, pick.y, size);
        p.offset = float2(0, 0);
    }
    p.slot = outlineSlot(fonts, faces, pick.x, pick.y, weight, missed);
    return p;
}

void closeSpan(inout Lines L, SpanStyle st, uint name)
{
    uint n = L.count;
    if (name == TagGradient && st.gradientEnd.a >= 0 && n > st.gradientFrom) {
        float span = max(float(n - st.gradientFrom) - 1, 1);
        for (uint q = st.gradientFrom; q < n; q++)
            L.out[q].colour = packColour(lerp(st.colour, st.gradientEnd, float(q - st.gradientFrom) / span));
    }
    if ((name == 0xC77AE4A0u || name == TagSpoiler) && n > st.spanFrom) { // mark or spoiler
        L.out[st.spanFrom].spanFlags |= GlyphSpanStart << 16;
        L.out[n - 1].spanFlags |= GlyphSpanEnd << 16;
    }
    if (name == 0xA5F4FD0Au && n > st.spanFrom) { // rotate: stash [from, to) temporarily
        for (uint s = st.rotSpan; s < L.spanCount; s++) {
            L.spans[s].middle = asfloat(st.spanFrom);
            L.spans[s].turn = asfloat(n);
        }
    }
}

uint writeQuads(RichGlyph* glyphs, RichSpan* spans, uint first, uint count)
{
    RichQuad* quads = richQuads.slot(0) + 3 * first;
    uint q = 0;
    for (uint layer = 0; layer < 3; layer++) {
        for (uint k = 0; k < count; k++) {
            RichSpan sp = spans[glyphSpan(glyphs[k])];
            uint flags = sp.flags, link = sp.link;
            bool drawn = glyphs[k].slot != NoGlyph;
            bool need;
            if (layer == 0) need = (sp.back >> 24) != 0 || link != 0 || (flags & RichCursor) != 0;
            else if (layer == 1) need = drawn && ((sp.shadow >> 24) != 0 || (sp.glow >> 24) != 0 || (flags & RichSpanHasUnder) != 0);
            else need = drawn || (flags & (RichUnder | RichStrike)) != 0 || link != 0;
            if (!need) continue;
            quads[q++] = packQuad(first + k, layer);
        }
    }
    return q;
}

public LaidText layOutText(uint* words, uint length, LayoutOptions options, uint first, uint room, uint spanFirst, uint spanRoom, uint fxFirst, uint fxRoom)
{
    FontSet fonts = fontSet();
    FontFaces faces = fontFaces(fonts);
    FontFace sans = faces.sans;
    Lines L = {};
    L.out = richGlyphs.slot(0) + first;
    L.spans = richSpans.slot(0) + spanFirst;
    L.fxOut = richEffects.slot(0) + fxFirst;
    L.room = room;
    L.spanRoom = spanRoom;
    L.fxRoom = fxRoom;
    L.spanDirty = true;
    L.width = options.width;
    L.spacing = options.spacing;
    L.alwaysShown = options.alwaysShown;
    L.metrics = float2(float(sans.ascender), float(-sans.descender)) / float(max(sans.upem, 1));

    SpanStyle st = {};
    st.colour = options.colour;
    st.accent = float4(0, 0, 0, 1);
    st.shadowOffset = float2(2, 3);
    st.gradientEnd = float4(0, 0, 0, -1);
    st.size = options.size;
    st.cps = options.charsPerSecond;
    st.align = options.align;
    st.code = options.code;
    st.weight = options.weight;
    L.align = st.align;
    SpanStyle stack[MarkupDepth];
    uint names[MarkupDepth];
    uint depth = 0;

    Run run;
    run.glyphs.count = 0;
    run.next = 0;
    bool missed = false;
    uint i = 0;
    while (i < length || run.next < run.glyphs.count) {
        if (run.next < run.glyphs.count) {
            addPiece(L, st, runPiece(run, fonts, faces, st.size, st.weight, missed));
            continue;
        }
        uint source = i;
        uint c = markupByte(words, i);
        i++;
        uint emit = 0;
        bool tagged = false, hanging = false;
        MarkupTag tag;
        if (c == '[' && readTag(words, source, length, tag)) {
            i = tag.end;
            tagged = true;
            if (tag.closing) {
                uint k = depth;
                while (k > 0 && names[k - 1] != tag.name) k--;
                if (k > 0) {
                    closeSpan(L, st, tag.name);
                    st = stack[k - 1];
                    depth = k - 1;
                    if (tagChangesStyle(tag.name)) L.spanDirty = true;
                }
                continue;
            }
            if (tag.name == TagLb) emit = '[';
            else if (tag.name == TagRb) emit = ']';
            else if (tag.name == TagBullet) { emit = 0x2022; hanging = true; }
            else if (tag.name == TagBr) { breakLine(L, st.size); continue; }
            else if (tag.name == TagWait) { L.typeAt += tag.value; continue; }
            else {
                if (depth < MarkupDepth) { stack[depth] = st; names[depth] = tag.name; depth++; }
                applyTag(words, st, tag, L.count, L.spanCount);
                if (tagChangesStyle(tag.name)) L.spanDirty = true;
                continue;
            }
        } else if (c == '\n') { breakLine(L, st.size); continue; }
        else if (c == 13) continue;
        else if (c >= 0x80) {
            uint2 cp = fontUtf8(words, source, length);
            i = source + cp.y;
            emit = cp.x;
        } else emit = c < 32 ? '?' : c;

        if (st.code == 0 && !hanging) {
            i = gatherRun(run, words, length, emit, source, i, tagged, st.weight);
            continue;
        }
        Piece p = {};
        p.first = true;
        p.last = true;
        p.source = source;
        p.hanging = hanging;
        if (plainPiece(fonts, faces, emit, st.code != 0, st.size, st.weight, p, missed)) addPiece(L, st, p);
    }
    while (depth > 0) {
        depth--;
        closeSpan(L, st, names[depth]);
        st = stack[depth];
    }
    if (L.open || L.count > L.start) placeLine(L, L.start, L.count, L.inkX, true, st.size);

    for (uint s = 0; s < L.spanCount; s++) {
        uint toG = asuint(L.spans[s].turn);
        if (toG != 0) {
            uint a = asuint(L.spans[s].middle);
            uint b = min(toG, L.count) - 1;
            L.spans[s].middle = (L.out[a].at.x + L.out[b].at.x + glyphAdvance(L.out[b])) * 0.5;
            L.spans[s].turn = 1.0; // flag: span has a shared rotate middle
        }
    }

    LaidText laid = {};
    laid.glyphs = L.count;
    laid.spans = L.spanCount;
    laid.effects = L.fxCount;
    laid.quads = writeQuads(L.out, L.spans, first, L.count);
    laid.height = L.y;
    laid.typedAt = L.typeAt;
    laid.revealedAt = L.revealedAt;
    laid.links = L.links;
    laid.complex = L.complex;
    laid.alwaysShown = L.alwaysShown;
    laid.missed = missed;
    return laid;
}
