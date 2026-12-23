module engine.rich.rich;
using engine.input as input;
using engine.sound as sound;
using engine.font.cache as cache;
using engine.font.field as fontField;
using engine.rich.glyphs;
using engine.rich.glyphs as glyphs;
using engine.rich.layout;
using engine.rich.layout as layout;
using engine.rich.shade;
using engine.rich.pose;
using engine.rich.path;
using engine.rich.kinetic;

// Rich text: markup in, glyphs from real font outlines out, wrapped in the entity's DrawRect and drawn after the frame.
// Two looks (A4): RichPlain (no Ink/Under effects, no spoiler, no bent path) and RichComplex (full effect dispatch).

public const uint MaxMarkupBytes = 128;
public const uint MaxLongMarkupBytes = 2048;
public const uint RichLeft = 0, RichCentre = 1, RichRight = 2, RichJustify = 3;
public const uint SansFont = 0, CodeFont = 1;
public const uint NoSound = 0xFFFFFFFF;

/// Short inline markup (up to 128 bytes of UTF-8). 132 bytes.
public component Markup {
    uint length;
    uint words[32];
}

/// Long inline markup (up to 2,048 bytes of UTF-8). 2,052 bytes.
public component LongMarkup {
    uint length;
    uint words[512];
}

public component RichStyle {
    float size = 32;
    float4 colour = float4(1, 1, 1, 1);
    uint align = 0;
    float lineSpacing = 1;
    float charsPerSecond = 0;
    uint font = 0;
    float weight = 400;
    uint typeSound = 0xFFFFFFFF;
    bool alwaysShown;
}

public component RichState {
    float clock;
    uint hover;
    uint clicked;
    float clickedAt;
    float height;
    uint glyphs;
    uint shown;
    bool typing;
    uint key;
    uint first;
    uint room;
    uint epoch;
    uint spanFirst;
    uint spanRoom;
    uint spanEpoch;
    uint effectFirst;
    uint effectRoom;
    uint effectEpoch;
    uint quads;
    float typedAt;
    uint links;
    uint flags;             // bit 0: complex look, bit 1: alwaysShown
}

public prefab RichText { Markup; RichStyle; RichState; DrawRect; DrawOrder; DynamicMesh; RichPlain; }
public prefab LongRichText { LongMarkup; RichStyle; RichState; DrawRect; DrawOrder; DynamicMesh; RichPlain; }

public event LinkClicked { Entity text; uint link; }

public void Update()
{
    cache.PrepareGlyphs();
    glyphs.PrepareRichMemory();
    layout.PrepareShaping();
    LayoutRichText();
    LayoutLongRichText();
    cache.DecodeGlyphs();
    fontField.BakeGlyphFields();
    UpdateRichText();
}

void putByte(inout Markup m, uint b)
{
    if (m.length >= MaxMarkupBytes) return;
    uint i = m.length++;
    uint shift = (i & 3) * 8;
    m.words[i >> 2] = (m.words[i >> 2] & ~(0xFF << shift)) | (b << shift);
}

void putLongByte(inout LongMarkup m, uint b)
{
    if (m.length >= MaxLongMarkupBytes) return;
    uint i = m.length++;
    uint shift = (i & 3) * 8;
    m.words[i >> 2] = (m.words[i >> 2] & ~(0xFF << shift)) | (b << shift);
}

public void addCharacter(inout Markup m, uint point)
{
    uint size = point < 0x80 ? 1 : point < 0x800 ? 2 : point < 0x10000 ? 3 : 4;
    if (m.length + size > MaxMarkupBytes) return;
    if (size == 1) { putByte(m, point); return; }
    static const uint lead[5] = { 0, 0, 0xC0, 0xE0, 0xF0 };
    putByte(m, lead[size] | (point >> (6 * (size - 1))));
    for (uint k = size - 1; k > 0; k--) putByte(m, 0x80 | ((point >> (6 * (k - 1))) & 0x3F));
}

public void addTextCharacter(inout Markup m, uint point)
{
    if (point != '[' && point != ']') { addCharacter(m, point); return; }
    if (m.length + 4 > MaxMarkupBytes) return;
    putByte(m, '[');
    putByte(m, point == '[' ? 'l' : 'r');
    putByte(m, 'b');
    putByte(m, ']');
}

public void addText(inout Markup m, Characters words) { for (uint i = 0; i < words.count; i++) addTextCharacter(m, words.points[i]); }
public void addMarkup(inout Markup m, Characters words) { for (uint i = 0; i < words.count; i++) addCharacter(m, words.points[i]); }
public void addMarkup(inout Markup m, uint words[], uint length) { for (uint i = 0; i < length; i++) putByte(m, (words[i >> 2] >> ((i & 3) * 8)) & 0xFF); }
public void addNumber(inout Markup m, uint v) { uint p = 1; while (v / p >= 10) p *= 10; for (; p > 0; p /= 10) putByte(m, '0' + (v / p) % 10); }

public void addCharacter(inout LongMarkup m, uint point)
{
    uint size = point < 0x80 ? 1 : point < 0x800 ? 2 : point < 0x10000 ? 3 : 4;
    if (m.length + size > MaxLongMarkupBytes) return;
    if (size == 1) { putLongByte(m, point); return; }
    static const uint lead[5] = { 0, 0, 0xC0, 0xE0, 0xF0 };
    putLongByte(m, lead[size] | (point >> (6 * (size - 1))));
    for (uint k = size - 1; k > 0; k--) putLongByte(m, 0x80 | ((point >> (6 * (k - 1))) & 0x3F));
}

public void addTextCharacter(inout LongMarkup m, uint point)
{
    if (point != '[' && point != ']') { addCharacter(m, point); return; }
    if (m.length + 4 > MaxLongMarkupBytes) return;
    putLongByte(m, '[');
    putLongByte(m, point == '[' ? 'l' : 'r');
    putLongByte(m, 'b');
    putLongByte(m, ']');
}

public void addText(inout LongMarkup m, Characters words) { for (uint i = 0; i < words.count; i++) addTextCharacter(m, words.points[i]); }
public void addMarkup(inout LongMarkup m, Characters words) { for (uint i = 0; i < words.count; i++) addCharacter(m, words.points[i]); }
public void addMarkup(inout LongMarkup m, uint words[], uint length) { for (uint i = 0; i < length; i++) putLongByte(m, (words[i >> 2] >> ((i & 3) * 8)) & 0xFF); }
public void addNumber(inout LongMarkup m, uint v) { uint p = 1; while (v / p >= 10) p *= 10; for (; p > 0; p /= 10) putLongByte(m, '0' + (v / p) % 10); }

public Markup markup(uint words[], uint length) { Markup m = {}; addMarkup(m, words, length); return m; }
public Markup markup(Characters words) { Markup m = {}; addMarkup(m, words); return m; }
public LongMarkup longMarkup(uint words[], uint length) { LongMarkup m = {}; addMarkup(m, words, length); return m; }
public LongMarkup longMarkup(Characters words) { LongMarkup m = {}; addMarkup(m, words); return m; }

public void setMarkup(Entity e, uint words[], uint length)
{
    Markup* m = at<Markup>(e);
    m->length = 0;
    addMarkup(*m, words, length);
    restartTyping(e);
}

public void setMarkup(Entity e, Characters words)
{
    Markup* m = at<Markup>(e);
    m->length = 0;
    addMarkup(*m, words);
    restartTyping(e);
}

public void restartTyping(Entity e)
{
    RichState* s = at<RichState>(e);
    s->clock = 0;
    s->shown = 0;
    s->clicked = 0;
}

uint mixKey(uint h, uint v) { return (h ^ v) * 16777619; }

uint layoutKey(uint* words, uint length, RichStyle style, float width)
{
    uint h = mixKey(0x811C9DC5, length);
    for (uint w = 0; w < length / 4; w++) h = mixKey(h, words[w]);
    if ((length & 3) != 0) h = mixKey(h, words[length / 4] & ((1u << ((length & 3) * 8)) - 1));
    h = mixKey(mixKey(h, asuint(style.size)), asuint(style.lineSpacing));
    h = mixKey(mixKey(h, packColour(style.colour)), style.align | (style.font << 2));
    h = mixKey(mixKey(h, asuint(style.charsPerSecond)), asuint(style.weight));
    h = mixKey(mixKey(h, asuint(width)), cache.GlyphCache.epoch);
    h = mixKey(h, RichMemory.epoch);
    h = mixKey(h, RichMemory.spanEpoch);
    h = mixKey(h, RichMemory.effectEpoch);
    return max(h, 1);
}

void layoutEntity(Entity e, uint* words, uint length, RichStyle style, inout RichState s, DrawRect r)
{
    uint key = layoutKey(words, length, style, r.rect.z);
    if (s.key == key) {
        RichMemory.live += s.room;
        RichMemory.spanLive += s.spanRoom;
        RichMemory.effectLive += s.effectRoom;
        return;
    }
    uint3 need = countMarkupRoom(words, length);
    if (s.epoch != RichMemory.epoch || s.room < need.x) {
        uint room = richRoomFor(need.x, 16);
        RichMemory.live += room;
        uint first = (RichMemory.top += room);
        if (first + room > RichMemory.rows) { s.key = 0; s.room = 0; s.glyphs = 0; s.quads = 0; return; }
        s.first = first; s.room = room; s.epoch = RichMemory.epoch;
    } else RichMemory.live += s.room;

    if (s.spanEpoch != RichMemory.spanEpoch || s.spanRoom < need.y) {
        uint sroom = richRoomFor(need.y, 4);
        RichMemory.spanLive += sroom;
        uint sfirst = (RichMemory.spanTop += sroom);
        if (sfirst + sroom > RichMemory.spanRows) { s.key = 0; s.spanRoom = 0; s.glyphs = 0; s.quads = 0; return; }
        s.spanFirst = sfirst; s.spanRoom = sroom; s.spanEpoch = RichMemory.spanEpoch;
    } else RichMemory.spanLive += s.spanRoom;

    if (s.effectEpoch != RichMemory.effectEpoch || s.effectRoom < need.z) {
        uint eroom = richRoomFor(need.z, 4);
        RichMemory.effectLive += eroom;
        uint efirst = (RichMemory.effectTop += eroom);
        if (efirst + eroom > RichMemory.effectRows) { s.key = 0; s.effectRoom = 0; s.glyphs = 0; s.quads = 0; return; }
        s.effectFirst = efirst; s.effectRoom = eroom; s.effectEpoch = RichMemory.effectEpoch;
    } else RichMemory.effectLive += s.effectRoom;

    LayoutOptions options = {};
    options.size = style.size;
    options.spacing = style.lineSpacing;
    options.colour = style.colour;
    options.charsPerSecond = style.charsPerSecond;
    options.align = style.align;
    options.code = style.font;
    options.weight = style.weight;
    options.width = r.rect.z;
    options.alwaysShown = style.alwaysShown;
    LaidText laid = layOutText(words, length, options, s.first, s.room, s.spanFirst, s.spanRoom, s.effectFirst, s.effectRoom);
    s.glyphs = laid.glyphs;
    s.quads = laid.quads;
    s.height = laid.height;
    s.typedAt = laid.typedAt;
    s.links = laid.links ? 1 : 0;
    bool complex = laid.complex || (has<RichPath>(e) && has<RichPathBends>(e));
    bool always = laid.alwaysShown || style.alwaysShown;
    s.flags = (complex ? 1u : 0u) | (always ? 2u : 0u);
    if (complex != has<RichComplex>(e)) {
        cmd.Set(e, RichComplex, complex);
        cmd.Set(e, RichPlain, !complex);
    }
    s.key = laid.missed ? 0 : key;
}

void LayoutRichText(Entity e, Markup, in RichStyle style, ref RichState s, in DrawRect r)
{
    Markup* m = at<Markup>(e);
    assert(m->length <= MaxMarkupBytes);
    layoutEntity(e, &m->words[0], min(m->length, MaxMarkupBytes), style, s, r);
}

void LayoutLongRichText(Entity e, LongMarkup, in RichStyle style, ref RichState s, in DrawRect r)
{
    LongMarkup* m = at<LongMarkup>(e);
    assert(m->length <= MaxLongMarkupBytes);
    layoutEntity(e, &m->words[0], min(m->length, MaxLongMarkupBytes), style, s, r);
}

void UpdateRichText(Entity e, in RichStyle style, ref RichState s, in DrawRect r, ref DynamicMesh mesh)
{
    s.clock += dt;
    RichGlyph* glyphs = richGlyphs.slot(0) + s.first;
    RichSpan* spans = richSpans.slot(0) + s.spanFirst;
    uint shown = 0, end = s.glyphs;
    while (shown < end) {
        uint mid = (shown + end) / 2;
        if (glyphs[mid].revealAt <= s.clock) shown = mid + 1; else end = mid;
    }
    bool typed = shown > s.shown && style.charsPerSecond > 0;
    s.shown = shown;
    s.typing = shown < s.glyphs;
    if (typed && style.typeSound != NoSound && (glyphFlags(glyphs[shown - 1]) & GlyphSpace) == 0)
        sound.playSound(style.typeSound, 0.3, 0.92 + 0.16 * richHash(shown, e.id));

    float2 p = input.Pointer.position - r.rect.xy;
    bool inside = all(p >= 0) && all(p < r.rect.zw);
    uint hover = 0;
    if (inside && s.links != 0)
        for (uint k = 0; k < shown; k++) {
            uint link = spans[glyphSpan(glyphs[k])].link;
            if (link == 0) continue;
            float2 lo = float2(glyphs[k].at.x, glyphs[k].lineTop);
            float2 hi = float2(glyphs[k].at.x + glyphAdvance(glyphs[k]), glyphs[k].lineTop + glyphLineHeight(glyphs[k]));
            if (all(p >= lo) && all(p < hi)) { hover = link; break; }
        }
    s.hover = hover;
    if (inside && (input.Pointer.pressed & 1) != 0) {
        if (s.typing) s.clock = max(s.clock, s.typedAt);
        else if (hover != 0) {
            s.clicked = hover;
            s.clickedAt = s.clock;
            if (hover < RichSpoilerLink) cmd.Emit(LinkClicked(e, hover));
        }
    }

    FrameSlice<RichQuad> slice;
    slice.baseAddr = uint64_t(richQuads.slot(0) + 3 * s.first);
    slice.count = s.quads;
    mesh = DynamicMesh(slice);
}

uint pathKind(Entity e)
{
    return has<RichOnArc>(e) ? 0 : has<RichOnQuadratic>(e) ? 1 : has<RichOnCubic>(e) ? 2 : has<RichOnSine>(e) ? 3 : 4;
}

RichGlyph onTarget(uint glyph, float2 corner)
{
    RichGlyph g = richGlyphs[glyph];
    g.at += corner;
    g.lineTop += corner.y;
    return g;
}

[Corners(6)]
void PlaceRichQuad(Corner c, RichQuad quad, Entity e, in RichState s, in DrawRect r)
{
    static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
    float2 uv = corners[c.index];
    uint glyphRow = quadGlyph(quad);
    uint layer = quadLayer(quad);
    uint idx = glyphRow - s.first;
    RichGlyph g = onTarget(glyphRow, r.rect.xy);
    RichSpan sp = richSpans[s.spanFirst + glyphSpan(g)];
    float4 box = layer == 0 ? backBox(g, sp, (sp.flags & RichCursor) != 0 && idx + 1 == s.shown) : inkBox(g, sp, s.effectFirst, layer);
    float reveal = s.clock - g.revealAt;
    if (reveal < 0 && (s.flags & 2u) == 0u) {
        c.place(g.at, uv, float2(0), float2(0));
        return;
    }
    float2 lo = box.xy, hi = box.zw;
    float2 local = lerp(lo, hi, uv);
    RichPose pose = richPose(g, sp, s.effectFirst, idx, s.glyphs, reveal, layer == 0, r.rect);
    bool path = has<RichPath>(e);
    float2 spot;
    if (path && has<RichPathBends>(e)) {
        RichPath curve = get<RichPath>(e.id);
        uint kind = pathKind(e);
        float lengths[RichPathSteps + 1u];
        if (kind != 0) richPathTable(curve, kind, lengths);
        float2 bent[9];
        for (uint k = 0; k < 9; k++)
            bent[k] = richPathBend(curve, kind, has<RichPathLoops>(e), lengths, r.rect, g, richPosed(pose, lerp(lo, hi, float2(float(k % 3), float(k / 3)) * 0.5)));
        float2 at = bent[4];
        float2 along = normalize(bent[5] - bent[3] + float2(1e-6, 0));
        float2 across = float2(-along.y, along.x);
        float2 mn = float2(1e9), mx = float2(-1e9);
        for (uint k = 0; k < 9; k++) {
            float2 f = float2(dot(bent[k] - at, along), dot(bent[k] - at, across));
            mn = min(mn, f);
            mx = max(mx, f);
        }
        float pad = 1.5 + 0.3 * max(length(bent[1] - (bent[0] + bent[2]) * 0.5), length(bent[7] - (bent[6] + bent[8]) * 0.5));
        float2 f = lerp(mn - pad, mx + pad, uv);
        spot = at + along * f.x + across * f.y;
        local = spot;
        lo = mn - pad;
        hi = mx + pad;
    } else {
        spot = richPosed(pose, local);
        if (path) spot = richPathPlace(get<RichPath>(e.id), pathKind(e), has<RichPathLoops>(e), r.rect, g.at, glyphAdvance(g), g.lineTop, spot);
        if (has<RichTilt>(e)) spot = richTiltPlace(get<RichTilt>(e.id), r.rect, spot);
    }
    if (any(r.axes != float4(0, 0, 0, 0)))
        spot = float2(r.axes.x * spot.x + r.axes.z * spot.y, r.axes.y * spot.x + r.axes.w * spot.y) + r.move;
    c.place(spot, uv, local, hi - lo);
}

/// Fast look (A4): plain rich text with no Ink/Under effects, no spoiler, no bent path.
colour RichPlainLook(Entity e, in RichState s, in DrawRect r, DynamicMesh mesh, RichPlain, Pixel px)
{
    float2 on = px.screenUv * screenSize;
    if (any(r.axes != float4(0, 0, 0, 0)) && (any(on < r.outside.xy) || any(on >= r.outside.zw))) discard;
    if (any(r.axes == float4(0, 0, 0, 0)) && (any(on < r.cut.xy) || any(on >= r.cut.zw))) discard;
    RichQuad quad = mesh.at<RichQuad>(px.primId);
    uint glyphRow = quadGlyph(quad);
    uint layer = quadLayer(quad);
    uint idx = glyphRow - s.first;
    RichGlyph g = onTarget(glyphRow, r.rect.xy);
    RichSpan sp = richSpans[s.spanFirst + glyphSpan(g)];
    RichView v = {};
    v.clock = s.clock;
    v.hover = s.hover;
    v.clicked = s.clicked;
    v.clickedAt = s.clickedAt;
    v.shown = s.shown;
    v.typing = s.typing;
    v.alwaysShown = (s.flags & 2u) != 0u;
    v.effectBase = s.effectFirst;
    v.rect = r.rect;
    g.at -= r.rect.xy;
    g.lineTop -= r.rect.y;
    return plainQuadColour(g, sp, idx, layer, px.local, v);
}

/// Full look (A4): Ink/Under effects, spoilers and bent paths.
colour RichLook(Entity e, in RichState s, in DrawRect r, DynamicMesh mesh, RichComplex, Pixel px)
{
    float2 on = px.screenUv * screenSize;
    if (any(r.axes != float4(0, 0, 0, 0)) && (any(on < r.outside.xy) || any(on >= r.outside.zw))) discard;
    if (any(r.axes == float4(0, 0, 0, 0)) && (any(on < r.cut.xy) || any(on >= r.cut.zw))) discard;
    RichQuad quad = mesh.at<RichQuad>(px.primId);
    uint glyphRow = quadGlyph(quad);
    uint layer = quadLayer(quad);
    uint idx = glyphRow - s.first;
    RichGlyph g = onTarget(glyphRow, r.rect.xy);
    RichSpan sp = richSpans[s.spanFirst + glyphSpan(g)];
    float2 local = px.local;
    bool bent = has<RichPath>(e) && has<RichPathBends>(e);
    if (bent) {
        RichPath curve = get<RichPath>(e.id);
        uint kind = pathKind(e);
        float lengths[RichPathSteps + 1u];
        if (kind != 0) richPathTable(curve, kind, lengths);
        RichPose pose = richPose(g, sp, s.effectFirst, idx, s.glyphs, s.clock - g.revealAt, layer == 0, r.rect);
        float middle = richPosed(pose, float2(glyphAdvance(g) * 0.5, -sp.size * 0.35)).x;
        local = richUnposed(pose, richPathFlat(curve, kind, has<RichPathLoops>(e), lengths, r.rect, g, middle, glyphAdvance(g) * 0.5 + sp.size, px.local));
    }
    RichView v = {};
    v.clock = s.clock;
    v.hover = s.hover;
    v.clicked = s.clicked;
    v.clickedAt = s.clickedAt;
    v.shown = s.shown;
    v.typing = s.typing;
    v.alwaysShown = (s.flags & 2u) != 0u;
    v.effectBase = s.effectFirst;
    v.rect = r.rect;
    g.at -= r.rect.xy;
    g.lineTop -= r.rect.y;
    return quadColour(g, sp, idx, layer, local, bent, v);
}
