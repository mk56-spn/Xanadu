module mockups.arcade;
using engine.text;
using ui.ui2d as ui;
using ui.icons as icons;
using ui.theme;
using mockups.kit as kit;

// Widgets after the arcade screens of beatmania IIDX, drawn here from scratch: heavy lettering, segmented numbers and gauges, a
// turntable with its seven keys, and slanted slabs. Tricoro and Empress share them, each in its own colours.

float hash(float n) { return frac(sin(n * 78.233 + 2.1) * 43758.5453); }
float hash2(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

/// Coverage of a slab whose sides lean by `lean` pixels over its height.
public float slab(float2 at, float2 size, float lean)
{
    float x = at.x + lean * at.y / max(size.y, 1);
    float side = (0.5 * (size.x - abs(lean)) - abs(x)) / sqrt(1 + lean * lean / (size.y * size.y));
    return saturate(0.5 + side) * saturate(0.5 + 0.5 * size.y - abs(at.y));
}

/// The colour `paint` with its alpha scaled, over `under`.
public float4 put(float4 under, float4 paint, float cover) { return ui.over(float4(paint.rgb, paint.a * cover), under); }

// ── Lettering ──

/// Heavy lettering with two outlines. `look` is one of the constants below.
public component Lettering { uint look; float slant; float grow; float inner; float outer; }
public const uint Tricolour = 0, Jewel = 1, Ink = 2;
prefab LetteringBox : ui.Widget { ui.CustomDraw; Lettering; }

public Entity lettering(Entity parent, Characters words, float size, float2 box, uint look, float slant, float grow, float inner, float outer, float tracking = 0)
{
    return cmd.SpawnChild(parent, LetteringBox, makeText(words, size, TextLeft, SansBold, tracking), Lettering(look, slant, grow, inner, outer), ui.Box(box));
}

colour LetteringLook(in Lettering l, in Text t, in ui.Box b, LetteringBox, Pixel px)
{
    float s = t.size / TextEm, base = 41 * s, reach = l.grow + l.inner + l.outer;
    float2 p = px.local + 0.5 * b.rect.zw - float2(reach + 2, round(0.5 * (b.rect.w - 53 * s)));
    p.x += (p.y - base) * l.slant;
    float d = -99;
    uint nearest = 0;
    for (uint i = 0; i < min(t.count, 24u); i++) {
        float2 cell = float2(p.x - textGapAt(t, i), p.y) / s + 16;
        if (any(cell < 0) || cell.x > 76 || cell.y > 85) continue;
        float here = textDistance(charAt(t, i), t.face, cell) * s;
        if (here > d) { d = here; nearest = i; }
    }
    d += l.grow;
    float height = saturate((base - p.y) / (26.4 * s));       // 0 at the baseline, 1 at the capitals' top
    float stripe = hash2(float2(floor(p.y / 3), floor((p.x + 40 * hash(floor(p.y / 3))) / 34)));
    float4 c = float4(0, 0, 0, 0);
    if (l.look == Tricolour) {
        float3 fill = nearest * 3 < t.count ? float3(0.89, 0.05, 0.13) : nearest * 3 < 2 * t.count ? float3(1.0, 0.80, 0.0) : float3(0.0, 0.46, 0.83);
        fill = lerp(fill, height > 0.46 ? fill * 1.0 + 0.10 : fill * 0.84, 0.9);
        fill += t.size > 60 && stripe > 0.72 ? 0.16 : 0;
        c = put(c, float4(0.07, 0.07, 0.09, 1), saturate(d + l.inner + l.outer + 0.5));
        c = put(c, float4(1, 1, 1, 1), saturate(d + l.inner + 0.5));
        c = put(c, float4(saturate(fill), 1), saturate(d + 0.5));
    }
    if (l.look == Jewel) {
        float3 fill = lerp(float3(1.0, 0.42, 0.72), float3(0.55, 0.02, 0.22), smoothstep(0.05, 0.85, height));
        fill += 0.10 * step(0.5, frac(p.y * 0.5)) * (1 - height);
        c = put(c, float4(0.20, 0.02, 0.09, 1), saturate(d + l.inner + l.outer + 0.5));
        c = put(c, float4(lerp(float3(1, 0.80, 0.62), float3(1, 0.96, 0.90), height), 1), saturate(d + l.inner + 0.5));
        c = put(c, float4(fill, 1), saturate(d + 0.5));
    }
    if (l.look == Ink) c = put(c, Theme.colours[ThemeTextBright], saturate(d + 0.5));
    return c;
}

// ── Numbers ──

/// A number in slanted segments, with leading zeros left dark. `decimals` of the digits are after the point.
public component Segments { uint value; uint digits; uint decimals; float slant = 0.12; uint lit = ThemeTextBright; float unlit = 0.10; }
prefab SegmentBox : ui.Widget { ui.CustomDraw; Segments; }

public Entity number(Entity parent, uint value, uint digits, uint decimals, float2 size, uint lit = ThemeTextBright, float unlit = 0.10)
{
    return cmd.SpawnChild(parent, SegmentBox, Segments(value, digits, decimals, 0.12, lit, unlit), ui.Box(size));
}

/// Coverage of a segment from `a` to `b` with pointed ends, `wide` pixels thick.
float bar(float2 p, float2 a, float2 b, float wide)
{
    float2 way = normalize(b - a), q = p - 0.5 * (a + b);
    float along = abs(dot(q, way)), across = abs(dot(q, float2(-way.y, way.x)));
    return saturate(0.5 + min(0.5 * wide - across, (0.5 * length(b - a) - along - across) * 0.707 + 0.2 * wide));
}

colour SegmentLook(in Segments n, in ui.Box b, SegmentBox, Pixel px)
{
    static const uint shapes[10] = { 0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F };
    float2 size = b.rect.zw, p = px.local + 0.5 * size;
    p.x += (p.y - size.y) * n.slant;
    float point = n.decimals > 0 ? 0.30 : 0, pitch = (size.x - n.slant * size.y) / (float(n.digits) + point), wide = max(size.y * 0.13, 2);
    float split = float(n.digits - n.decimals) * pitch, cover = 0;
    float4 lit = Theme.colours[n.lit];
    if (n.decimals > 0 && p.x > split) {
        if (p.x < split + point * pitch)
            return float4(lit.rgb, lit.a * ui.boxCoverage(p - float2(split + 0.35 * point * pitch, size.y - 0.5 * wide), float2(wide, wide), 0));
        p.x -= point * pitch;
    }
    uint at = uint(clamp(p.x / pitch, 0, float(n.digits - 1))), place = 1;
    for (uint k = at + 1; k < n.digits; k++) place *= 10;
    bool used = n.value >= place || at + n.decimals + 1 >= n.digits;
    uint shape = shapes[(n.value / place) % 10];
    float w = pitch * 0.80, h = size.y, e = 0.5 * wide;
    float2 q = float2(p.x - float(at) * pitch, p.y);
    float2 corner[6] = { float2(e, e), float2(w - e, e), float2(w - e, 0.5 * h), float2(w - e, h - e), float2(e, h - e), float2(e, 0.5 * h) };
    static const uint from[7] = { 0, 1, 2, 4, 5, 0, 5 }, to[7] = { 1, 2, 3, 3, 4, 5, 2 };
    for (uint k = 0; k < 7; k++) {
        float shade = used && (shape >> k & 1) != 0 ? 1 : n.unlit;
        cover = max(cover, shade * bar(q, corner[from[k]], corner[to[k]], wide));
    }
    return float4(lit.rgb, lit.a * cover);
}

// ── Gauges ──

/// A gauge in segments, filled up to `value`. Below `danger` it turns to the low colour, and a line under
/// that part shows where it is.
public component Gauge { float value; float danger; uint fill; uint low; float pitch = 6; float lean = 0; }
prefab GaugeBar : ui.Widget { ui.CustomDraw; Gauge; }
public Entity gauge(Entity parent, float value, float danger, float2 size, uint fill, uint low, float pitch = 6, float lean = 0)
{
    return cmd.SpawnChild(parent, GaugeBar, Gauge(value, danger, fill, low, pitch, lean), ui.Box(size));
}

colour GaugeLook(in Gauge g, in ui.Box b, GaugeBar, Pixel px)
{
    float2 size = b.rect.zw, p = px.local + 0.5 * size;
    p.x += (p.y - size.y) * g.lean;
    float at = floor(p.x / g.pitch), share = at * g.pitch / (size.x - g.lean * size.y);
    if (p.x < 0 || share >= 1) return float4(0, 0, 0, 0);
    if (p.y > size.y - 2) { float4 mark = Theme.colours[g.low]; mark.a *= share < g.danger ? 1 : 0; return mark; }
    size.y -= 4;
    float4 c = Theme.colours[g.value < g.danger ? g.low : g.fill];
    c.rgb = lerp(c.rgb, float3(1, 1, 1), 0.30 * saturate(1 - 2 * p.y / size.y));
    c.a *= (share < g.value ? 1 : 0.16) * ui.boxCoverage(float2(p.x - (at + 0.5) * g.pitch + 0.5, p.y - 0.5 * size.y), float2(g.pitch - 2, size.y), 0);
    return c;
}

// ── Slabs and gems ──

/// A slanted slab behind a row of widgets.
public component Slab { uint fill; float lean; float bar; uint barFill; }
prefab SlabRow : ui.Row { ui.CustomDraw; Slab; }
/// `bar` is the width of a second slab at its left end, in `barFill`.
public Entity slabRow(Entity parent, float2 size, float2 padding, float gap, uint fill, float lean, float bar = 0, uint barFill = ThemeAccent)
{
    return cmd.SpawnChild(parent, SlabRow, ui.Stack(ui.Horizontal, gap, 0.5), ui.Box(size, half2(padding)), Slab(fill, lean, bar, barFill));
}

colour SlabLook(in Slab s, in ui.Box b, SlabRow, Pixel px)
{
    float4 c = float4(0, 0, 0, 0);
    if (s.fill != ThemeNone) c = put(c, Theme.colours[s.fill], slab(px.local, b.rect.zw, s.lean));
    if (s.bar > 0) c = put(c, Theme.colours[s.barFill], slab(px.local + float2(0.5 * (b.rect.z - s.bar - abs(s.lean)), 0), float2(s.bar + abs(s.lean), b.rect.w), s.lean));
    return c;
}

/// A cut stone with a number in it. `tint` is 0xRRGGBB; a stone with nothing to say is dull.
public component Gem { float4 tint; float dull; }
prefab GemBox : ui.Widget { ui.CustomDraw; Gem; }
public Entity gem(Entity parent, uint tint, Characters words, float2 size, float textSize, bool dull = false)
{
    return cmd.SpawnChild(parent, GemBox, Gem(kit.hex(tint), dull ? 1 : 0), ui.Box(size), makeText(words, textSize, TextCentre, SansBold));
}

float hexagon(float2 p, float2 half_)
{
    p = abs(p);
    float cut = 0.5 * half_.y;
    return max(p.y - half_.y, (p.x - half_.x + p.y * cut / half_.y) * 0.894);
}

colour GemLook(in Gem g, in Text t, in ui.Box b, GemBox, Pixel px)
{
    float2 p = px.local, half_ = 0.5 * b.rect.zw;
    float d = hexagon(p, half_ - 1);
    float4 c = put(float4(0, 0, 0, 0), float4(0.09, 0.03, 0.06, 1), saturate(0.5 - d));
    c = put(c, float4(lerp(float3(0.95, 0.93, 0.96), float3(0.50, 0.46, 0.52), saturate(0.5 + p.y / b.rect.w)), 1), saturate(0.5 - d - 1.5) );
    float3 stone = lerp(g.tint.rgb, float3(0.26, 0.22, 0.26), g.dull * 0.72);
    float inside = d + 4, facet = p.y < 0 ? 1.12 : 0.80;
    if (inside > -5) facet += p.x + p.y < 0 ? 0.30 : -0.22;
    c = put(c, float4(saturate(stone * facet), 1), saturate(0.5 - inside));
    float ink = textCoverage(t, b.rect, b.rect.xy + half_ + p), under = textCoverage(t, b.rect, b.rect.xy + half_ + p - float2(0, 1));
    c = put(c, float4(0, 0, 0, 0.6), under);
    return put(c, float4(1, 1, 1, 1 - 0.45 * g.dull), ink);
}

// ── The controller ──

/// The seven keys, which are the controls of the recording: odd ones light, even ones dark and raised. `lit` is the one held down.
public component Keys { uint lit; uint glow; }
prefab KeyBed : ui.Widget { ui.CustomDraw; Keys; }
public const float2 KeyBedSize = float2(212, 92);

float2 keyMiddle(uint i) { return float2(28 + 26 * float(i), (i & 1) != 0 ? 24 : 66); }

public Entity keys(Entity parent, uint lit, uint glow)
{
    Entity bed = cmd.SpawnChild(parent, KeyBed, Keys(lit, glow), ui.Box(KeyBedSize));
    static const icons.Shape shapes[7] = {
        icons.Shape::Restart, icons.Shape::SkipBack, icons.Shape::StepBack, icons.Shape::Play, icons.Shape::StepForward, icons.Shape::Skip, icons.Shape::Record
    };
    for (uint i = 0; i < 7; i++) {
        Entity icon = icons.addIcon(bed, shapes[i], 16, (i & 1) != 0 ? ThemeTextBright : ThemeBackdrop, 1.75);
        float2 at = keyMiddle(i) - 8;
        kit.place(icon, at.x, at.y);
    }
    return bed;
}

colour KeyLook(in Keys k, in ui.Box b, KeyBed, Pixel px)
{
    float2 p = px.local + 0.5 * b.rect.zw;
    float4 c = float4(0, 0, 0, 0);
    for (uint i = 0; i < 7; i++) {
        bool dark = (i & 1) != 0;
        float2 q = p - keyMiddle(i), size = float2(40, 40);
        if (i == k.lit) c = put(c, Theme.colours[k.glow], 0.55 * pow(saturate(1 - max(length(max(abs(q) - 18, float2(0, 0))), 0) / 9), 2));
        c = put(c, float4(0.05, 0.05, 0.07, 1), ui.boxCoverage(q, size, 4));
        float3 face = dark ? lerp(float3(0.27, 0.28, 0.33), float3(0.12, 0.12, 0.16), saturate(0.5 + q.y / 36)) : lerp(float3(1, 1, 1), float3(0.80, 0.82, 0.87), saturate(0.5 + q.y / 36));
        if (i == k.lit) face = lerp(face, Theme.colours[k.glow].rgb, 0.75);
        c = put(c, float4(face, 1), ui.boxCoverage(q, size - 3, 3));
        c = put(c, float4(1, 1, 1, dark ? 0.25 : 0.9), ui.boxCoverage(q + float2(0, 17), float2(33, 1), 0));
    }
    return c;
}

/// The turntable: how far into the recording it is, as the arc round it. Drag it to move through time.
public component Turntable { float at; uint dark; float reach; }
prefab TurntableBox : ui.Widget { ui.CustomDraw; Turntable; }
/// `reach` is the radius of the disc; the widget may be larger, and faint rings fill it when it is not `dark`.
public Entity turntable(Entity parent, float at, bool dark, float2 size, float reach)
{
    return cmd.SpawnChild(parent, TurntableBox, Turntable(at, dark ? 1 : 0, reach), ui.Box(size));
}

float ring(float r, float at, float wide) { return saturate(0.5 + 0.5 * wide - abs(r - at)); }

colour TurntableLook(in Turntable t, in ui.Box b, TurntableBox, Pixel px)
{
    float2 p = px.local;
    float r = length(p), R = t.reach, turn = frac(atan2(p.x, -p.y) / 6.2831853 + 1);
    float4 c = float4(0, 0, 0, 0);
    float3 ink = float3(0.09, 0.10, 0.12);
    if (t.dark != 0) {
        c = put(c, float4(0.04, 0.02, 0.04, 1), saturate(R + 0.5 - r));
        float shine = 0.5 + 0.5 * cos((turn - 0.12) * 12.566);
        c = put(c, float4(lerp(float3(0.34, 0.30, 0.35), float3(0.95, 0.93, 0.97), shine), 1), ring(r, R - 3, 3));
        c = put(c, float4(lerp(float3(0.12, 0.08, 0.12), float3(0.26, 0.20, 0.26), pow(shine, 3)), 1), saturate(R - 14 - r));
        c = put(c, float4(0, 0, 0, 0.35), frac(r / 4) < 0.35 && r < R - 14 && r > 0.45 * R ? 1 : 0);
        c = put(c, Theme.colours[ThemeAccent], ring(r, R - 9, 5) * (turn < t.at ? 1 : 0.18));
        c = put(c, float4(0.93, 0.91, 0.95, 1), saturate(0.42 * R - r));
        c = put(c, Theme.colours[ThemeAccent], saturate(0.42 * R - 3 - r));
        float2 q = float2(sin(t.at * 6.2831853), -cos(t.at * 6.2831853));
        c = put(c, float4(1, 1, 1, 1), saturate(4.5 - length(p - q * (R - 9))));
        return c;
    }
    // Faint rings, beyond the disc and off the page.
    float fade = saturate(1 - (r - R) / (0.5 * b.rect.z - R));
    float cell = 26, row = round(p.y / (cell * 0.866)), shift = fmod(abs(row), 2) * 0.5;
    float2 h = abs(float2(p.x - (round(p.x / cell - shift) + shift) * cell, p.y - row * cell * 0.866));
    float comb = max(h.x, h.x * 0.5 + h.y * 0.866);
    c = put(c, float4(ink, 0.07 * fade), saturate(comb - 0.5 * cell + 1.2));
    c = put(c, float4(ink, 0.10 * fade), ring(r, R + 34, 13) * (turn > 0.08 && turn < 0.86 ? 1 : 0));
    c = put(c, float4(ink, 0.35 * fade), ring(r, R + 56, 7) * (frac(turn * 180) < 0.35 ? 1 : 0));
    c = put(c, float4(ink, 0.16 * fade), ring(r, R + 92, 1.5) + ring(r, R + 97, 1.5));
    c = put(c, float4(0.0, 0.70, 0.80, 0.55 * fade), ring(r, R + 74, 4) * (hash(floor(turn * 90)) > 0.55 ? 1 : 0));
    // The disc: the time gone in red, over a dial with a line for each beat.
    c = put(c, float4(1, 1, 1, 1), saturate(R + 10.5 - r));
    c = put(c, float4(ink, 1), ring(r, R - 4, 8) * (turn > t.at ? 0.12 : 0));
    c = put(c, float4(0.89, 0.05, 0.13, 1), ring(r, R - 4, 8) * (turn <= t.at ? 1 : 0));
    c = put(c, float4(ink, 1), ring(r, R + 6, 3) * (turn > 0.30 && turn < 0.70 ? 1 : 0));
    c = put(c, float4(ink, 0.7), saturate(0.5 + 0.8 - abs(frac(turn * 15 + 0.5) - 0.5) / 15 * 6.2831853 * r) * (r > R - 20 && r < R - 12 ? 1 : 0));
    c = put(c, float4(ink, 0.22), ring(r, R - 24, 1));
    float2 q = float2(sin(t.at * 6.2831853), -cos(t.at * 6.2831853));
    float side = abs(dot(p, float2(-q.y, q.x))), along = dot(p, q);
    return put(c, float4(ink, 1), saturate(2 - side) * (along > R - 26 && along < R + 8 ? 1 : 0));
}

// ── Empress ──

/// A butterfly, wings half raised, `size` pixels across. Negative inside its wings, with the veins cut out.
public float butterfly(float2 p, float size)
{
    p /= 0.5 * size;
    float side = p.x < 0 ? 0.80 : 1.0;
    float2 q = float2(abs(p.x) / side, p.y);
    float2 u = q - float2(0.50, -0.34), l = q - float2(0.36, 0.34);
    u = float2(u.x * 0.80 - u.y * 0.60, u.x * 0.60 + u.y * 0.80);
    l = float2(l.x * 0.62 + l.y * 0.78, -l.x * 0.78 + l.y * 0.62);
    float upper = (length(u * float2(1, 1.75)) - 0.52) * 0.62, lower = (length(l * float2(1, 1.45)) - 0.36) * 0.70;
    float wings = min(upper, lower);
    float angle = atan2(q.y - 0.02, q.x), away = length(q - float2(0, 0.02));
    float vein = (0.028 - abs(frac(angle * 2.6 + 0.2) - 0.5) / 2.6 * away) ;
    if (away > 0.20) wings = max(wings, min(vein, wings + 0.09));
    float body = length(float2(p.x, max(abs(p.y - 0.06) - 0.26, 0))) - 0.045;
    float feeler = abs(length(q - float2(0.24, -0.34)) - 0.22);
    feeler = q.x < 0.24 && q.y < -0.30 ? feeler - 0.014 : 9;
    return min(min(wings, body), feeler) * 0.5 * size;
}

public component Flutter { uint colour; float turn; }
prefab ButterflyBox : ui.Widget { ui.CustomDraw; Flutter; }
public Entity addButterfly(Entity parent, float size, uint colour, float turn) { return cmd.SpawnChild(parent, ButterflyBox, Flutter(colour, turn), ui.Box(float2(size, size))); }
colour ButterflyLook(in Flutter f, in ui.Box b, ButterflyBox, Pixel px)
{
    float s = sin(f.turn), k = cos(f.turn);
    float2 p = float2(px.local.x * k + px.local.y * s, px.local.y * k - px.local.x * s);
    float d = butterfly(p, b.rect.z * 0.92);
    float4 c = Theme.colours[f.colour];
    return float4(c.rgb, c.a * saturate(0.5 - d));
}

/// Light from four-pointed sparks, one at most in each cell of a grid.
public float sparks(float2 p, float cell, float share)
{
    float light = 0;
    float2 at = floor(p / cell);
    if (hash2(at + 5) > share) return 0;
    float2 q = p - (at + 0.25 + 0.5 * float2(hash2(at), hash2(at + 11))) * cell;
    float reach = cell * (0.10 + 0.14 * hash2(at + 3));
    light = exp(-length(q) / (0.16 * reach)) + 0.7 * saturate(1 - abs(q.x) / reach) * exp(-abs(q.y) * 1.6) + 0.7 * saturate(1 - abs(q.y) / reach) * exp(-abs(q.x) * 1.6);
    return saturate(light);
}
