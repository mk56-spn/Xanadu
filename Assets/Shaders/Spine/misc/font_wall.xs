module misc.font_wall;
use engine.font.sfnt;
use engine.font.fonts;
use engine.font.fallback;
use engine.font.outline;
use engine.font.stream;
use engine.font.decode;
use engine.font.render;

// The streaming glyph decoder (engine/font/stream.xs) and font fallback (fallback.xs) on one screen: a wall of big
// glyphs, emoji, symbols and JetBrains Mono's code ligatures, each a card of its own. The emoji and symbols are code
// points sent through the fallback (so U+2764 alone is Source Sans's heart, with U+FE0F Noto Emoji's); the ligatures
// are glyph ids, as GSUB would give them. Each card's colour says which font drew it: Sans white, Symbols 2 teal,
// Emoji gold, Mono pink.
// Open: ./run.sh game --stack=misc/font_wall

/// Which glyph of which engine font an entity shows, and the slot it is cached in (FontNoSlot until asked).
public component FontGlyph {
    uint font;
    uint id;
    uint slot = 0xFFFFFFFFu;
}

public tag FontWallCell;
public tag FontWallBackdrop;

const uint FontWallColumns = 8u;
const uint FontWallRows = 4u;

/// One thread, the first frame: the backdrop and a card a glyph, the code points sent through the fallback.
system font_wall_start
    once
{
    // a code point and the one after it, or (MonoGlyph | glyph id, 0)
    static const uint MonoGlyph = 0x80000000u;
    static const uint cells[64] = {
        0x1F600u, 0u, 0x1F409u, 0u, 0x1F680u, 0u, 0x1F3B8u, 0u, 0x1F30Bu, 0u, 0x1F989u, 0u, 0x1F355u, 0u, 0x1F4D3u, 0u,
        0x1F419u, 0u, 0x1F98Bu, 0u, 0x1F3F0u, 0u, 0x1F9E9u, 0u, 0x1F3A8u, 0u, 0x2764u, 0xFE0Fu, 0x2764u, 0u, 0x263Au, 0xFE0Fu,
        0x1F0ABu, 0u, 0x1F5FAu, 0u, 0x265Au, 0u, 0x265Eu, 0u, 0x26C0u, 0u, 0x2603u, 0u, 0x1F030u, 0u, 0x2618u, 0u,
        MonoGlyph | 881u, 0u, MonoGlyph | 1574u, 0u, MonoGlyph | 912u, 0u, MonoGlyph | 1611u, 0u,
        MonoGlyph | 1549u, 0u, MonoGlyph | 919u, 0u, MonoGlyph | 1620u, 0u, MonoGlyph | 1208u, 0u
    };
    list uint state[1];
    if (state[0] != 0u) return;
    state[0] = 1u;

    let back = spawn;
    add FontWallBackdrop to back;
    add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to back;
    add Target(FinalFrame) to back;
    add DrawOrder(0u) to back;

    FontSet fonts = fontSet(fontSans.slot(0u), fontSymbols2.slot(0u), fontEmoji.slot(0u), fontMono.slot(0u));
    FontFaces faces = fontFaces(fonts);
    float2 cell = float2(1920.0 - 120.0, 1080.0 - 120.0) / float2(FontWallColumns, FontWallRows);
    for (uint k = 0u; k < FontWallColumns * FontWallRows; k++) {
        uint code = cells[2u * k], next = cells[2u * k + 1u];
        uint2 pick = (code & MonoGlyph) != 0u ? uint2(FontMono, code & 0xFFFFu) : fontFallback(fonts, faces, code, next);
        float2 at = float2(60.0, 60.0) + float2(float(k % FontWallColumns), float(k / FontWallColumns)) * cell;
        let card = spawn;
        add FontWallCell to card;
        add FontGlyph(font: pick.x, id: pick.y) to card;
        add DrawRect(rect: float4(at + 10.0, cell - 20.0)) to card;
        add Target(FinalFrame) to card;
        add DrawOrder(1u) to card;
    }
}

/// Each card asks the big cache for its glyph every frame (found at once after the first, which queues it).
system font_wall_request
    after font_settle, font_wall_start
    each entity e (inout FontGlyph g) with FontWallCell
{
    if (g.font == FontNone) return;
    g.slot = fontSlotOf(font_cache.keys, font_cache.queue, fontKey(g.font, g.id, 0.0));
}

/// A slate wall with a faint grid.
system font_wall_backdrop
    each fragment px of entity e with FontWallBackdrop
{
    float2 p = px.uv * 2.0 - 1.0;
    float3 c = lerp(float3(0.10, 0.11, 0.15), float3(0.03, 0.035, 0.05), saturate(length(p * float2(0.7, 1.0))));
    float2 g = abs(frac(px.local / 24.0) - 0.5);
    c += float3(0.015, 0.02, 0.03) * step(min(g.x, g.y), 0.03);
    merge float4(c, 1.0) into e.target with blend mix;
}

float3 fontWallTint(uint font)
{
    if (font == FontSymbols2) return float3(0.35, 0.92, 0.85);
    if (font == FontEmoji) return float3(1.0, 0.80, 0.30);
    if (font == FontMono) return float3(1.0, 0.45, 0.72);
    return float3(0.92, 0.93, 1.0);
}

/// A card and its glyph: the glyph's box fitted to the card, its signed distance per pixel, an inked fill with a
/// lighter top, a dark rim and a soft glow of the font's colour.
system font_wall_look
    each fragment px of entity e (in FontGlyph g) with FontWallCell
{
    float3 tint = fontWallTint(g.font);
    float2 half = px.rectSize * 0.5;
    float2 q = abs(px.local) - (half - 16.0);
    float cardD = length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - 16.0;
    float cardIn = saturate(0.5 - cardD);
    float4 col = float4(lerp(float3(0.16, 0.17, 0.23), float3(0.10, 0.10, 0.14), px.uv.y), 0.9 * cardIn);
    col.rgb = lerp(col.rgb, tint, saturate(1.0 - abs(cardD + 1.5)) * 0.5);

    if (g.slot < FontSlots) {
        FontSlot s = font_cache.slots[g.slot];
        float2 size = max(s.box.zw - s.box.xy, float2(1.0, 1.0));
        if (s.ready != 0u && s.count != 0u) {
            float scale = min((px.rectSize.x - 56.0) / size.x, (px.rectSize.y - 56.0) / size.y);
            float2 p = (s.box.xy + s.box.zw) * 0.5 + float2(px.local.x, -px.local.y) / scale;
            float reach = 24.0 / scale;
            if (all(p > s.box.xy - reach) && all(p < s.box.zw + reach)) {
                float d = fontDistance(font_cache.curves, s, p) * scale;
                float ink = saturate(0.5 - d);
                float rim = saturate(1.2 - abs(d - 1.2)) * (1.0 - ink);
                float glow = exp(-max(d, 0.0) / 9.0) * 0.35 * (1.0 - ink);
                float y = (p.y - s.box.y) / size.y;
                float3 fill = tint * (0.7 + 0.45 * y);
                col.rgb = lerp(col.rgb, tint, glow);
                col.rgb = lerp(col.rgb, float3(0.02, 0.02, 0.03), rim * 0.8);
                col.rgb = lerp(col.rgb, fill, ink);
            }
        }
    }
    merge col into e.target with blend mix;
}
