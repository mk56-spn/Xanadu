module engine.rich;
using engine.input as input;
using engine.sound as sound;
using engine.font.cache as cache;
using engine.rich.glyphs;
using engine.rich.glyphs as glyphs;
using engine.rich.layout;
using engine.rich.layout as layout;
using engine.rich.shade;

// Rich text: markup in, glyphs from real font outlines out, wrapped in the entity's DrawRect and drawn after the frame.
//
//     string Intro = "[size=48][color=gold]Night[/color][/size] falls. [wait=0.4][wave]Listen.[/wave]";
//     prefab Story : rich.RichText { rich.markup(Intro, IntroLength); DrawRect(float4(100, 100, 800, 400)); DrawOrder(2); }
//     void Frame() { …; rich.Update(); ChooseLink(); }
//
// engine/rich/markup.xs lists the tags. Text is any Unicode the four engine fonts cover (Source Sans 3, Noto Sans Symbols
// 2, Noto Emoji, JetBrains Mono). setMarkup replaces an entity's text and starts its typewriter again; addMarkup appends
// to it. A click while it types shows the rest at once; a click on a [link] emits LinkClicked.

public const uint MaxMarkupBytes = 2048;
public const uint RichLeft = 0, RichCentre = 1, RichRight = 2, RichJustify = 3;
public const uint SansFont = 0, CodeFont = 1;
public const uint NoSound = 0xFFFFFFFF;

/// A text's markup, `length` bytes of UTF-8 packed four to a word, low byte first.
public component Markup {
    uint length;
    uint words[512];
}

/// How a text is set: the em in pixels, the colour and alignment outside any tag, the space between lines as a factor,
/// the typewriter's characters a second (0: all at once), the font and weight outside any tag, and the sound a typed
/// character makes.
public component RichStyle {
    float size = 32;
    float4 colour = float4(1, 1, 1, 1);
    uint align = 0;
    float lineSpacing = 1;
    float charsPerSecond = 0;
    uint font = 0;
    float weight = 400;
    uint typeSound = 0xFFFFFFFF;
}

/// What a text is doing: seconds since it started typing, the link under the pointer and the one last clicked (0: none)
/// and when, the laid text's height in pixels, its glyphs and how many show, and whether it is still typing. The rest is
/// what Update keeps between frames.
public component RichState {
    float clock;
    uint hover;
    uint clicked;
    float clickedAt;
    float height;
    uint glyphs;
    uint shown;
    bool typing;
    uint key;               // the hash of what was laid, 0: nothing
    uint first;             // its slice of richGlyphs
    uint room;
    uint epoch;
    uint quads;
    float typedAt;          // the clock when the typewriter is done
    uint links;
}

/// Text from markup, drawn in the entity's DrawRect.
public prefab RichText { Markup; RichStyle; RichState; DrawRect; DrawOrder; DynamicMesh; }

/// A [link=n] of `text` was clicked.
public event LinkClicked { Entity text; uint link; }

/// Every RichText is laid out, its typewriter and pointer are up to date and it is ready to draw.
public void Update()
{
    cache.PrepareGlyphs();
    glyphs.PrepareRichMemory();
    layout.PrepareShaping();
    LayoutRichText();
    cache.DecodeGlyphs();
    UpdateRichText();
}

void putByte(inout Markup m, uint b)
{
    if (m.length >= MaxMarkupBytes) return;
    uint i = m.length++;
    uint shift = (i & 3) * 8;
    m.words[i >> 2] = (m.words[i >> 2] & ~(0xFF << shift)) | (b << shift);
}

/// Appends a character by code point. Does nothing when the markup is full.
public void addCharacter(inout Markup m, uint point)
{
    uint size = point < 0x80 ? 1 : point < 0x800 ? 2 : point < 0x10000 ? 3 : 4;
    if (m.length + size > MaxMarkupBytes) return;
    if (size == 1) { putByte(m, point); return; }
    static const uint lead[5] = { 0, 0, 0xC0, 0xE0, 0xF0 };
    putByte(m, lead[size] | (point >> (6 * (size - 1))));
    for (uint k = size - 1; k > 0; k--) putByte(m, 0x80 | ((point >> (6 * (k - 1))) & 0x3F));
}

/// Appends characters as typed: a '[' or ']' is written as its tag, so it never opens one.
public void addText(inout Markup m, Characters words)
{
    for (uint i = 0; i < words.count; i++) addTextCharacter(m, words.points[i]);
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

public void addMarkup(inout Markup m, Characters words)
{
    for (uint i = 0; i < words.count; i++) addCharacter(m, words.points[i]);
}

/// Appends a `string` declaration: addMarkup(m, Intro, IntroLength).
public void addMarkup(inout Markup m, uint words[], uint length)
{
    for (uint i = 0; i < length; i++) putByte(m, (words[i >> 2] >> ((i & 3) * 8)) & 0xFF);
}

public void addNumber(inout Markup m, uint v)
{
    uint p = 1;
    while (v / p >= 10) p *= 10;
    for (; p > 0; p /= 10) putByte(m, '0' + (v / p) % 10);
}

/// A Markup of a `string` declaration, for a prefab or a spawn.
public Markup markup(uint words[], uint length)
{
    Markup m = {};
    addMarkup(m, words, length);
    return m;
}

public Markup markup(Characters words)
{
    Markup m = {};
    addMarkup(m, words);
    return m;
}

/// Replaces an entity's markup; its typewriter starts again.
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

/// The hash of all a layout depends on; never 0.
uint layoutKey(Markup* m, uint length, RichStyle style, float width)
{
    uint h = mixKey(0x811C9DC5, length);
    for (uint w = 0; w < length / 4; w++) h = mixKey(h, m->words[w]);
    if ((length & 3) != 0) h = mixKey(h, m->words[length / 4] & ((1u << ((length & 3) * 8)) - 1));
    h = mixKey(mixKey(h, asuint(style.size)), asuint(style.lineSpacing));
    h = mixKey(mixKey(h, packColour(style.colour)), style.align | (style.font << 2));
    h = mixKey(mixKey(h, asuint(style.charsPerSecond)), asuint(style.weight));
    h = mixKey(mixKey(h, asuint(width)), cache.GlyphCache.epoch);
    h = mixKey(h, RichMemory.epoch);
    return max(h, 1);
}

/// Lays out each text whose markup, style or width changed.
void LayoutRichText(Entity e, Markup, in RichStyle style, ref RichState s, in DrawRect r)
{
    Markup* m = at<Markup>(e);
    uint length = min(m->length, MaxMarkupBytes);
    uint key = layoutKey(m, length, style, r.rect.z);
    if (s.key == key) { RichMemory.live += s.room; return; }
    if (s.epoch != RichMemory.epoch || s.room < length) {
        uint room = richRoomFor(length);
        RichMemory.live += room;
        uint first = (RichMemory.top += room);
        if (first + room > RichMemory.rows) {
            s.key = 0;
            s.room = 0;
            s.glyphs = 0;
            s.quads = 0;
            return;
        }
        s.first = first;
        s.room = room;
        s.epoch = RichMemory.epoch;
    } else RichMemory.live += s.room;

    LayoutOptions options = {};
    options.size = style.size;
    options.spacing = style.lineSpacing;
    options.colour = style.colour;
    options.charsPerSecond = style.charsPerSecond;
    options.align = style.align;
    options.code = style.font;
    options.weight = style.weight;
    options.width = r.rect.z;
    LaidText laid = layOutText(&m->words[0], length, options, s.first, s.room);
    s.glyphs = laid.glyphs;
    s.quads = laid.quads;
    s.height = laid.height;
    s.typedAt = laid.typedAt;
    s.links = laid.links ? 1 : 0;
    s.key = laid.missed ? 0 : key;
}

/// The clock, the glyphs shown, the pointer's hover and click, the typewriter's tick and the mesh drawn.
void UpdateRichText(Entity e, in RichStyle style, ref RichState s, in DrawRect r, ref DynamicMesh mesh)
{
    s.clock += dt;
    RichGlyph* glyphs = richGlyphs.slot(0) + s.first;
    // revealAt never goes down, so the glyphs shown are those before the first still to come
    uint shown = 0, end = s.glyphs;
    while (shown < end) {
        uint mid = (shown + end) / 2;
        if (glyphs[mid].revealAt <= s.clock) shown = mid + 1; else end = mid;
    }
    bool typed = shown > s.shown && style.charsPerSecond > 0;
    s.shown = shown;
    s.typing = shown < s.glyphs;
    if (typed && style.typeSound != NoSound && (glyphs[shown - 1].flags & RichSpace) == 0)
        sound.playSound(style.typeSound, 0.3, 0.92 + 0.16 * richHash(shown, e.id));

    float2 p = input.Pointer.position - r.rect.xy;
    bool inside = all(p >= 0) && all(p < r.rect.zw);
    uint hover = 0;
    if (inside && s.links != 0)
        for (uint k = 0; k < shown; k++) {
            uint link = glyphs[k].link;
            if (link == 0) continue;
            float2 lo = float2(glyphs[k].at.x, glyphs[k].lineTop);
            float2 hi = float2(glyphs[k].at.x + glyphs[k].advance, glyphs[k].lineTop + glyphs[k].lineHeight);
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

[Corners(6)]
void PlaceRichQuad(Corner c, RichQuad quad, in RichState s, in DrawRect r)
{
    static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
    float2 uv = corners[c.index];
    RichGlyph g = richGlyphs[quad.glyph];
    float4 box = quad.layer == 0 ? backBox(g, (g.flags & RichCursor) != 0 && g.index + 1 == s.shown) : inkBox(g, quad.layer);
    if (s.clock < g.revealAt) box = float4(0);
    float2 local = lerp(box.xy, box.zw, uv);
    c.place(r.rect.xy + g.at + local, uv, local, box.zw - box.xy);
}

colour RichLook(in RichState s, in DrawRect r, DynamicMesh mesh, Pixel px)
{
    float2 on = px.screenUv * screenSize;
    if (any(on < r.cut.xy) || any(on >= r.cut.zw)) discard;
    RichQuad quad = mesh.at<RichQuad>(px.primId);
    RichGlyph g = richGlyphs[quad.glyph];
    float2 local = px.local;
    float scale = g.size / FieldEm;
    float2 q = local / scale;
    float2 fw = fwidth(q);
    float texel = max(max(fw.x, fw.y), 1e-3);
    float edge = 0.75 * texel / (2 * FieldSpread);
    bool bold = (g.flags & RichBold) != 0;
    bool linked = g.link != 0 && (g.flags & RichSpoiler) == 0;
    bool hovered = linked && s.hover == g.link;
    float flash = linked && s.clicked == g.link ? saturate(1 - (s.clock - s.clickedAt) / 0.5) : 0;
    float4 col = float4(0);

    if (quad.layer == 0) {
        col = unpackColour(g.back);
        if (hovered) col = richOver(float4(0.45, 0.78, 1, 0.18), col);
        if (flash > 0) col = richOver(float4(1, 1, 1, 0.45 * flash), col);
    } else if (quad.layer == 1) {
        float4 glow = unpackColour(g.glow), shadow = unpackColour(g.shadow);
        float body = glyphField(g.slot, bold, q, fieldReach(0.02, 0.02));
        float halo = pow(smoothstep(0.02, 0.5, body), 2.2) * glow.a;
        float shade = smoothstep(0.34, 0.54, glyphField(g.slot, bold, q - g.shadowOffset / scale, fieldReach(0.34, 0.54))) * shadow.a;
        col = richOver(float4(glow.rgb, halo), float4(shadow.rgb, shade));
    } else {
        float4 fill = unpackColour(g.colour);
        if (hovered) fill.rgb = lerp(fill.rgb, float3(1), 0.45);
        float ink = smoothstep(0.5 - edge, 0.5 + edge, glyphField(g.slot, bold, q, fieldReach(0.5 - edge, 0.5 + edge)));
        float wide = g.outline * FieldEm / (2 * FieldSpread);
        float rim = 0;
        if (g.outline > 0)
            rim = smoothstep(0.5 - wide - edge, 0.5 - wide + edge, glyphField(g.slot, bold, q, fieldReach(0.5 - wide - edge, 0.5 - wide + edge)));
        float4 accent = unpackColour(g.accent);
        col = richOver(float4(fill.rgb, fill.a * ink), float4(accent.rgb, accent.a * rim));

        float advance = g.advance / scale;
        float inX = step(-0.5, q.x) * step(q.x, advance + 0.5);
        float thick = max(2.6, texel);
        if ((g.flags & RichUnder) != 0 || hovered) col = richOver(float4(fill.rgb, fill.a * inX * saturate(1 - abs(q.y - 7) / thick * 2 + 0.5)), col);
        if ((g.flags & RichStrike) != 0) col = richOver(float4(fill.rgb, fill.a * inX * saturate(1 - abs(q.y + 12) / thick * 2 + 0.5)), col);
        if (flash > 0) col.rgb = lerp(col.rgb, float3(1), flash * 0.7);
    }
    return col;
}
