module engine.rich.layout;
using engine.rich.glyphs;
using engine.rich.markup;
using engine.font.sfnt;
using engine.font.files;
using engine.font.variations;
using engine.font.cache;
using engine.font.otl;
using engine.font.shape;

// One text laid out, on one thread: its markup read, styled, shaped, wrapped and aligned into glyphs and their quads.
//
// Source Sans text is gathered into runs and shaped (engine.font.shape: kerning, ligatures, marks); a run ends at a tag,
// a line break, a change of script or FontShapeRunMost code points, cut back to its last space. The code font and
// characters Source Sans lacks are a code point a glyph, from the first engine font that has it. A line is placed when
// it closes; until then a glyph's x is from the line's start and lineTop holds a shaped glyph's own y offset. A line
// breaks after a space or a hyphen, between clusters.

pool Buffer shapeDigests { type: uint4, rows: 512 };

singleton Shaping { uint ready; }

/// Makes the shaper's per-lookup digests. Call it before texts are laid out; it works once.
public void PrepareShaping()
{
    if (Shaping.ready == 0) MakeShapeDigests();
}

/// A thread a lookup: GSUB's from 0 and GPOS's from 256, the glyphs each can start at.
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

/// What a text is laid out by.
public struct LayoutOptions {
    float size;
    float spacing;
    float4 colour;
    float charsPerSecond;
    uint align;
    uint code;
    float weight;
    float width;            // the box it wraps in
    bool shadows;           // every glyph takes a shadow quad (a 3D extrusion)
};

/// What laying a text out found.
public struct LaidText {
    uint glyphs;
    uint quads;
    float height;
    float typedAt;          // the clock when the typewriter is done
    float revealedAt;       // the clock when the last glyph shows
    bool links;
    bool missed;            // a glyph found no room in the cache: lay it out again
};

/// The layout so far.
struct Lines {
    RichGlyph* out;
    uint room;
    uint count;
    uint start;             // the open line's first glyph
    uint breakAt;           // the glyph the open line could break before
    float x, inkX;          // the pen, and past the last glyph that isn't a space
    float breakX, breakInk;
    float y;                // the open line's top
    float indent;
    uint align;
    bool open, canBreak, wrapped;
    float typeAt, clusterAt, revealedAt;
    bool links;
    float width, spacing;
    float2 metrics;         // ascent and descent of a line, in ems
};

/// Places glyphs [from, to) as one line: its height from the tallest on it, its alignment and indent, a justified
/// line's spaces stretched. `content` is how wide it is without its trailing spaces.
void placeLine(inout Lines L, uint from, uint to, float content, bool paragraphEnd, float emptySize)
{
    float asc = 0, desc = 0;
    uint spaces = 0;
    for (uint k = from; k < to; k++) {
        RichGlyph g = L.out[k];
        asc = max(asc, L.metrics.x * g.size - g.at.y);
        desc = max(desc, L.metrics.y * g.size + g.at.y);
        if ((g.flags & RichSpace) != 0 && g.at.x < content) spaces++;
    }
    if (to == from) { asc = L.metrics.x * emptySize; desc = L.metrics.y * emptySize; }
    float height = (asc + desc) * L.spacing;
    float free = max(L.width - L.indent - content, 0);
    float shift = L.align == 1 ? free * 0.5 : L.align == 2 ? free : 0;
    float extra = (L.align == 3 && !paragraphEnd && spaces > 0) ? free / float(spaces) : 0;
    float baseline = L.y + (height - asc - desc) * 0.5 + asc;
    uint seen = 0;
    for (uint k = from; k < to; k++) {
        RichGlyph g = L.out[k];
        float x = L.indent + shift + g.at.x + extra * float(seen);
        if ((g.flags & RichSpace) != 0 && g.at.x < content) { g.advance += extra; seen++; }
        g.at = float2(x, baseline + g.at.y + g.lineTop);
        g.lineTop = L.y;
        g.lineHeight = height;
        L.out[k] = g;
    }
    L.y += height;
}

/// A line break the markup asks for.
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

/// Wraps the open line before a glyph `advance` wide that doesn't fit it.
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

/// One glyph to lay: what the shaper or the cmap made of one character or cluster.
struct Piece {
    uint code;              // the character, or a cluster's first
    uint slot;              // NoGlyph draws nothing
    float advance;
    float2 offset;
    bool first, last;       // of its cluster: lines wrap and the typewriter steps only between clusters
    uint source;            // the markup byte its cluster starts at
    bool hanging;           // a bullet, hung left of the pen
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
    RichGlyph g = {};
    g.at = float2(p.hanging ? -st.size * 0.8 : L.x + p.offset.x, st.rise);
    g.size = st.size;
    g.slot = p.slot;
    g.lineTop = p.offset.y;
    g.advance = p.hanging ? st.size * 0.6 : p.advance;
    g.index = L.count;
    g.flags = st.flags | (space ? RichSpace : 0);
    g.link = st.link;
    g.revealAt = L.clusterAt;
    g.outline = st.outline;
    g.colour = packColour(st.colour);
    g.accent = packColour(st.accent);
    g.back = packColour(st.back);
    g.glow = packColour(st.glow);
    g.shadow = packColour(st.shadow);
    g.inner = packColour(st.inner);
    g.motion = st.motion;
    g.shadowOffset = st.shadowOffset;
    g.turn = st.turn;
    g.source = p.source;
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

/// The slot of glyph `gid` of `font`, asked for; NoGlyph for one with no outline.
uint outlineSlot(FontSet fonts, FontFaces faces, uint font, uint gid, float weight, inout bool missed)
{
    if (fontGlyphData(fontOf(fonts, font), fontFaceOf(faces, font), gid).y == 0) return NoGlyph;
    uint slot = requestGlyph(glyphKey(font, gid, font == FontSans ? weight : 0));
    if (slot == NoGlyph) missed = true;
    return slot;
}

/// The advance in pixels, at `size` to the em, of a font and glyph.
float advanceOf(FontSet fonts, FontFaces faces, uint font, uint gid, float size)
{
    FontFace face = fontFaceOf(faces, font);
    return float(fontMetrics(fontOf(fonts, font), face, gid).x) * size / float(max(face.upem, 1));
}

/// A code point from the fonts themselves, unshaped: the code font first when `code`, else whichever has it. Returns
/// false for a character that takes no room.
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

/// A code point of the shaper's run and where in the markup it came from.
struct Run {
    FontShaped glyphs;
    uint next;              // the next glyph to lay
    uint length;            // code points
    uint points[64];
    uint sources[64];
};

/// Gathers the run that starts with `first` (at byte `source`; the text after it starts at `from`) and shapes it,
/// returning the byte it ends before. A run a tag printed ([lb]) is that character alone.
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
    // A run the limit cut mid-word ends at its last space instead, so no word is shaped in two halves.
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

/// The next shaped glyph of the run.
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
    // Source Sans has no glyph for it: the next font that has one draws it, at its own advance.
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

/// What a tag's close does to the glyphs of its span, `st` being the style inside it.
void closeSpan(inout Lines L, SpanStyle st, uint name)
{
    uint n = L.count;
    if (name == TagGradient && st.gradientEnd.a >= 0 && n > st.gradientFrom) {
        float span = max(float(n - st.gradientFrom) - 1, 1);
        for (uint q = st.gradientFrom; q < n; q++)
            L.out[q].colour = packColour(lerp(st.colour, st.gradientEnd, float(q - st.gradientFrom) / span));
    }
    if ((name == TagMark || name == TagSpoiler) && n > st.spanFrom) {
        L.out[st.spanFrom].flags |= RichSpanStart;
        L.out[n - 1].flags |= RichSpanEnd;
    }
    if (name == TagRotate && n > st.spanFrom) {
        // a turned span pivots on its middle
        float middle = (L.out[st.spanFrom].at.x + L.out[n - 1].at.x + L.out[n - 1].advance) * 0.5;
        for (uint q = st.spanFrom; q < n; q++) L.out[q].fromMiddle = L.out[q].at.x - middle;
    }
}

/// The quads of glyphs [0, count), backgrounds first, then shadows, then ink, so each layer is under the next.
uint writeQuads(RichGlyph* glyphs, uint first, uint count, bool shadows)
{
    RichQuad* quads = richQuads.slot(0) + 3 * first;
    uint q = 0;
    for (uint layer = 0; layer < 3; layer++) {
        for (uint k = 0; k < count; k++) {
            uint flags = glyphs[k].flags, link = glyphs[k].link;
            bool drawn = glyphs[k].slot != NoGlyph;
            bool need;
            if (layer == 0) need = (glyphs[k].back >> 24) != 0 || link != 0 || (flags & RichCursor) != 0;
            else if (layer == 1) need = drawn && (shadows || (glyphs[k].shadow >> 24) != 0 || (glyphs[k].glow >> 24) != 0 || (flags & RichFire) != 0);
            else need = drawn || (flags & (RichUnder | RichStrike)) != 0 || link != 0;
            if (!need) continue;
            RichQuad quad = { first + k, layer };
            quads[q++] = quad;
        }
    }
    return q;
}

/// Lays the `length` bytes of markup at `words` into glyphs from richGlyphs[first], `room` at most, and their quads.
public LaidText layOutText(uint* words, uint length, LayoutOptions options, uint first, uint room)
{
    FontSet fonts = fontSet();
    FontFaces faces = fontFaces(fonts);
    FontFace sans = faces.sans;
    Lines L = {};
    L.out = richGlyphs.slot(0) + first;
    L.room = room;
    L.width = options.width;
    L.spacing = options.spacing;
    L.metrics = float2(float(sans.ascender), float(-sans.descender)) / float(max(sans.upem, 1));

    SpanStyle st = {};
    st.colour = options.colour;
    st.accent = float4(0, 0, 0, 1);
    st.motion = float2(4, 3);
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
                applyTag(st, tag, L.count);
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
    if (L.open || L.count > L.start) placeLine(L, L.start, L.count, L.inkX, true, st.size);

    LaidText laid = {};
    laid.glyphs = L.count;
    laid.quads = writeQuads(L.out, first, L.count, options.shadows);
    laid.height = L.y;
    laid.typedAt = L.typeAt;
    laid.revealedAt = L.revealedAt;
    laid.links = L.links;
    laid.missed = missed;
    return laid;
}
