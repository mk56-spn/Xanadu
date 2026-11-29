// Every instance's primitives placed for the frame, a group for every 64 of them (`chunk` lists the groups, so a long
// text isn't left to one group's 64 threads while the rest are done): in pixels, tinted, clipped, their
// depth and run slot, in order. A primitive outside its clip becomes a skip (the vertex stage folds it away), so
// order needs no scan. Plain opaque rects leave the ordered list for the pre-pass list: a slot per placed primitive,
// holding its opaque cut or a skip, drawn whole.

static const uint KindRect = 0, KindTriangle = 3, KindSkip = 0xFF;
static const uint FlagExact = 1 << 9;
static const uint NoTexture = 0xFFFF;
/// A slot with this bit already names a glyph page's layer: it passes through unmapped.
static const uint GlyphLayer = 0x8000;

float4 unpackColour(uint rg, uint ba)
{
    return float4(f16tof32(rg & 0xFFFF), f16tof32(rg >> 16), f16tof32(ba & 0xFFFF), f16tof32(ba >> 16));
}

uint2 packColour(float4 c)
{
    return uint2(f32tof16(c.r) | (f32tof16(c.g) << 16), f32tof16(c.b) | (f32tof16(c.a) << 16));
}

bool whole(float v) { return abs(v - round(v)) < 1e-3; }

static const uint StateHovered = 1, StatePicked = 2, StateDisabled = 4;
/// Colours per slot in `paints`: at rest, picked, greyed out (UiPaint.Columns).
static const uint PaintColumns = 3;

/// A recorded colour as drawn (UI/Ecs/Ui/UiPaint.cs): a plain one as it is; a role from the node's theme, at rest or
/// picked, or two of them mixed; and a lit one (a role or a colour) faded towards white while hovered, flashed white on a press, or darkened
/// while greyed out, all from the node's state and the frame's clock.
float4 painted(float4 c, uint4 paint)
{
    if (c.a > -0.5)
        return c;

    uint row = paint.x * paintStride * PaintColumns;
    // The column: greyed out, else picked, else at rest; a lit role darkens from its own instead of greying.
    uint column = (paint.y & StateDisabled) != 0 ? 2 : (paint.y & StatePicked) != 0 ? 1 : 0;
    // Two roles mixed: slots in r and g, how far in b.
    if (c.a < -3.5)
        return lerp(paints[row + uint(round(c.r)) * PaintColumns + column], paints[row + uint(round(c.g)) * PaintColumns + column], c.b);

    bool lit = true;
    if (c.a > -1.5)
    {
        lit = c.b > 0.5;
        float alpha = c.g;
        uint own = lit && column == 2 ? ((paint.y & StatePicked) != 0 ? 1 : 0) : column;
        c = paints[row + uint(round(c.r)) * PaintColumns + own];
        c.a *= alpha;
    }
    else
    {
        c.a = -2.0 - c.a;
    }

    if (!lit)
        return c;

    float4 motion = paints[row + (paintStride - 1) * PaintColumns];
    if ((paint.y & StateDisabled) != 0)
        return float4(c.rgb * (1.0 - motion.y), c.a);

    float since = saturate((time - asfloat(paint.z)) / max(motion.z, 1e-4));
    float hover = (paint.y & StateHovered) != 0 ? since : 1.0 - since;
    c = lerp(c, float4(1.0), motion.x * hover);
    float flash = 1.0 - saturate((time - asfloat(paint.w)) / max(motion.w, 1e-4));
    return lerp(c, float4(1.0), flash);
}

// ---- Drawings against their box (UI/Systems/Canvas/CanvasAnchor.cs) ----------------------------------------------

static const uint AnchorFixed = 1u << 31;
/// Which part of its box a point follows: the start (0), the middle (0.5) or the end (1), by the third it sits in.
float2 thirds(float2 at, float4 drawn)
{
    float2 size = max(drawn.zw - drawn.xy, float2(1e-4, 1e-4));
    float2 t = (at - drawn.xy) / size;
    return select(t < 1.0 / 3.0, float2(0, 0), select(t > 2.0 / 3.0, float2(1, 1), float2(0.5, 0.5)));
}

/// A primitive drawn against `drawn`, shown in `box`: each edge (a triangle: each corner) follows the third of the box
/// it was drawn in, so a fill or border spanning the box stretches, padding kept, and something small moves whole.
/// Glyphs, halos and turned boxes move whole by their centre; a pinned one with its point.
Drawn followed(Drawn p, uint kind, float4 drawn, float4 box)
{
    uint anchor = asuint(p.extra.y);
    bool pinned = (anchor & AnchorFixed) != 0;
    float2 point = float2(anchor & 0xFF, (anchor >> 8) & 0xFF) / 255.0;
    float2 shift = box.xy - drawn.xy;
    float2 grow = (box.zw - box.xy) - (drawn.zw - drawn.xy);

    if (kind == KindTriangle)
    {
        p.a.xy += shift + (pinned ? point : thirds(p.a.xy, drawn)) * grow;
        p.a.zw += shift + (pinned ? point : thirds(p.a.zw, drawn)) * grow;
        p.b.xy += shift + (pinned ? point : thirds(p.b.xy, drawn)) * grow;
        return p;
    }

    float2 centre = p.a.xy;
    float2 reach = abs(p.a.zw) + abs(p.b.xy);
    float2 lo = centre - reach, hi = centre + reach;
    bool glyph = p.more.w != NoTexture && (p.more.w & GlyphLayer) != 0;
    bool stretchy = !pinned && !glyph && kind != KindHalo && p.a.w == 0 && p.b.x == 0;
    float2 whole = pinned ? point : thirds(centre, drawn);
    float2 newLo = lo + shift + (stretchy ? thirds(lo, drawn) : whole) * grow;
    float2 newHi = hi + shift + (stretchy ? thirds(hi, drawn) : whole) * grow;
    p.a.xy = (newLo + newHi) * 0.5;
    if (stretchy)
    {
        float2 scale = select(reach > 0, (newHi - newLo) / max(hi - lo, float2(1e-4, 1e-4)), float2(1, 1));
        p.a.z *= scale.x;
        p.b.y *= scale.y;
    }
    return p;
}

uint2 paintedPack(uint rg, uint ba, uint4 paint, float4 tint) { return packColour(painted(unpackColour(rg, ba), paint) * tint); }

[Pass(1, groups: 1)]
void clearChunks(uint i) { chunkCount[0] = 0; }

[Pass(over: instanceCount)]
void chunk(uint i)
{
    uint wanted = (instances[i].range.y + 63) / 64;
    if (wanted == 0)
        return;
    uint first = add(chunkCount, 0, wanted);
    for (uint n = 0; n < wanted && first + n < chunkBound; n++)
        chunks[first + n] = uint2(i, n * 64);
}

[Pass(groups: chunkBound)]
void expand(uint i)
{
    if (i / 64 >= chunkCount[0])
        return;
    uint2 work = chunks[i / 64];
    Placing at = instances[work.x];
    Affine place = Affine(at.basis, at.origin.xy);
    uint k = work.y + i % 64;
    if (k < at.range.y)
    {
        Drawn p = pool[at.range.x + k];
        uint kind = p.more.z & 0xFF;
        if (any(at.drawn != at.box))
            p = followed(p, kind, at.drawn, at.box);
        float2 lo, hi;
        if (kind == KindTriangle)
        {
            float2 a = place.apply(p.a.xy), b = place.apply(p.a.zw), c = place.apply(p.b.xy);
            p.a = float4(a, b);
            p.b = float4(c, p.b.zw);
            lo = min(a, min(b, c));
            hi = max(a, max(b, c));
        }
        else
        {
            float2 centre = place.apply(p.a.xy);
            float2 x = place.turn(p.a.zw), y = place.turn(p.b.xy);
            p.a = float4(centre, x);
            p.b = float4(y, p.b.zw * at.origin.z);
            float2 reach = abs(x) + abs(y);
            lo = centre - reach;
            hi = centre + reach;
        }

        p.colours.xy = paintedPack(p.colours.x, p.colours.y, at.paint, at.tint);
        p.colours.zw = paintedPack(p.colours.z, p.colours.w, at.paint, at.tint);
        p.more.xy = paintedPack(p.more.x, p.more.y, at.paint, at.tint);
        p.clip = at.clip;
        p.extra = float4(1.0 - float(at.more.w + k + 1) * DepthStep, 0, 0, 0);
        uint local = p.more.w;
        if (local != NoTexture && (local & GlyphLayer) == 0)
            p.more.w = (at.more.x & ResidentSlots) != 0 ? runSlots[at.range.w + local] : slots[at.range.w + local];

        uint out = at.range.z + k;
        // A pixel of slack for a smoothed edge.
        bool outside = hi.x + 1 <= at.clip.x || hi.y + 1 <= at.clip.y || lo.x - 1 >= at.clip.z || lo.y - 1 >= at.clip.w;
        float4 c0 = unpackColour(p.colours.x, p.colours.y);
        bool solid = kind == KindRect && local == NoTexture && p.b.z == 0 && p.b.w == 0
            && p.a.w == 0 && p.b.x == 0 && c0.a >= 1.0 && all(p.colours.xy == p.colours.zw)
            && whole(lo.x) && whole(lo.y) && whole(hi.x) && whole(hi.y);

        Drawn cut = p;
        cut.more.z = KindSkip;
        if (!outside && solid && (at.more.x & AllowOpaque) != 0)
        {
            // Cut to the clip here, so the pre-pass never needs to discard.
            float2 cutLo = max(lo, at.clip.xy), cutHi = min(hi, at.clip.zw);
            if (all(cutHi > cutLo))
            {
                cut.a = float4((cutLo + cutHi) * 0.5, (cutHi.x - cutLo.x) * 0.5, 0);
                cut.b = float4(0, (cutHi.y - cutLo.y) * 0.5, 0, 0);
                cut.more.z = KindRect | FlagExact;
            }

            outside = true;
        }

        opaque[at.more.y + k] = cut;
        if (outside)
            p.more.z = KindSkip;
        placed[out] = p;
    }
}
