module learn.magi_draw;
using engine.text as text;
using ui.ui2d as ui;

// What the MAGI screen (learn/magi) is drawn with: plates, words fitted to a box, and the dial behind them. The
// dial's parts have a Plate, placed in its parent's space, so a group turns, moves and stretches everything in it. The panels
// are ui.ui2d widgets, laid out by their rows and columns; only their drawing is from here.

/// Where a part is in its parent's space: its centre, its size, its turn clockwise in degrees, how far its sides lean (x per
/// y), and how much it stretches what is in it.
public component Plate { float2 at; float2 size; float turn; float slant; float2 scale = float2(1, 1); }
/// A Plate or a widget on the target: its axes and centre in pixels, half its size in its own space, and how deep in the tree it is.
public component Placed { float2 across; float2 down; float2 centre; float2 half; float slant; uint depth; }

/// An outline `line` pixels wide, or a filled shape where it is 0. `back` is how much of what is behind it is covered.
public component Paint { float3 colour = float3(1, 0.42, 0.1); float line = 3; float corner; float back = 1; }
/// Words stretched to fill the part, capitals from its top to its bottom. `weight` thickens them.
public component Ink { float3 colour = float3(1, 0.45, 0.1); float weight = 1.6; }
/// Rings round the middle, `step` apart, broken where their labels stand.
public component Rings { float first; float step; uint count; }
/// Tracks that follow the dial, with rows of digits between them. The outer ones bend out to the sides, `channel` setting how
/// far from the middle; the inner ones stop at the plugs.
public component Tracks { float first; float step; float channel; }

public prefab Group { Plate; Placed; }
prefab Drawn : Group { DrawRect; DrawOrder; }
public prefab Shape : Drawn { Paint; }
public prefab Bar : Shape { Paint(colour: float3(1, 0.55, 0.05), line: 0, corner: 6); }
public prefab Rule : Shape { Paint(line: 0); }
public prefab Label : Drawn { Ink; text.Text(size: 64); }
public prefab RingDial : Drawn { Rings; }
public prefab TrackField : Drawn { Tracks; }

/// A panel is a bar, a frame and a bar in a row. The frame is a column of words and rules.
public prefab Panel : ui.Row { ui.Stack(ui.Horizontal, 22); ui.Box(float2(530, 154)); }
public prefab PanelBar : ui.Widget { Placed; Paint(colour: float3(1, 0.55, 0.05), line: 0, corner: 6); ui.CustomDraw; ui.Box(float2(24, 0)); }
public prefab Frame : ui.Column { Placed; Paint(corner: 10); ui.CustomDraw; ui.Grow(1); ui.Stack(ui.Vertical, 9); ui.Box(float2(0, 0), 11); }
public prefab PanelRule : ui.Widget { Placed; Paint(line: 0); ui.CustomDraw; ui.Box(float2(0, 3)); }
/// Words that fill their widget, so its size comes from its Box or Grow and not from the text.
public prefab Words : ui.Label { Placed; Ink; ui.CustomDraw; ui.ClipText; text.Text(size: 64); }

const float GlowReach = 16;

/// Places every part on the target. Call it before the frame is drawn, after the parts have moved.
public void PlaceParts()
{
    FindPlaces();
    CoverPlaces();
    ui.Layout();
    CoverWidgets();
}

float2 turned(float2 p, float degrees)
{
    float a = radians(degrees), s = sin(a), c = cos(a);
    return float2(c * p.x - s * p.y, s * p.x + c * p.y);
}

void FindPlaces(Entity e, in Plate p, ref Placed o)
{
    float2 across = float2(1, 0), down = float2(0, 1), centre = float2(0, 0);
    uint depth = 0;
    Entity at = e;
    for (; depth < 16 && has<Plate>(at); depth++) {
        Plate q = get<Plate>(at.id);
        across = turned(across * q.scale, q.turn);
        down = turned(down * q.scale, q.turn);
        centre = turned(centre * q.scale, q.turn) + q.at;
        at = parentOf(at);
    }
    o.across = across;
    o.down = down;
    o.centre = centre;
    o.half = p.size * 0.5;
    o.slant = p.slant;
    o.depth = depth;
}

void CoverPlaces(Entity e, Plate, in Placed o, ref DrawRect r, ref DrawOrder order)
{
    float2 reach = abs(o.across) * (o.half.x + abs(o.slant) * o.half.y) + abs(o.down) * o.half.y + GlowReach;
    r.rect = float4(o.centre - reach, reach * 2);
    order.order = 10 + o.depth * 2 + (has<Ink>(e) ? 1 : 0);
}

/// Gives the looks the place ui.Layout found for a widget, and its glow the room to show round it.
void CoverWidgets(in ui.Box b, ref Placed o, ref DrawRect r)
{
    if (b.order == 0) return;
    o.across = float2(1, 0);
    o.down = float2(0, 1);
    o.centre = b.rect.xy + b.rect.zw * 0.5;
    o.half = b.rect.zw * 0.5;
    r.rect = float4(b.rect.xy - GlowReach, b.rect.zw + 2 * GlowReach);
    r.cut = float4(b.clip.xy - GlowReach, b.clip.zw + GlowReach);
}

/// A point in the part's own space, and how fast each of its coordinates changes across the target.
struct Local { float2 at; float2 xSlope; float2 ySlope; };

Local localOf(Placed o, float2 p)
{
    float det = o.across.x * o.down.y - o.across.y * o.down.x;
    Local l;
    l.xSlope = float2(o.down.y, -o.down.x) / det;
    l.ySlope = float2(-o.across.y, o.across.x) / det;
    l.at = float2(dot(l.xSlope, p), dot(l.ySlope, p));
    return l;
}

float glow(float distance) { return 0.28 * exp(-max(distance, 0) * 0.28); }

[Blend(Premultiplied)] colour ShapeLook(in Paint paint, in Placed o, in DrawRect r, Pixel px)
{
    Local l = localOf(o, px.local);
    // The distance to the sides and to the top and bottom, in pixels, then the corner between them.
    float side = (abs(l.at.x - o.slant * l.at.y) - o.half.x) / length(l.xSlope - o.slant * l.ySlope);
    float end = (abs(l.at.y) - o.half.y) / length(l.ySlope);
    float2 a = float2(side, end) + paint.corner;
    float d = length(max(a, 0)) + min(max(a.x, a.y), 0) - paint.corner;
    float edge = paint.line > 0 ? abs(d) - paint.line * 0.5 : d;
    float ink = max(saturate(0.5 - edge), glow(edge));
    return float4(paint.colour * ink, max(saturate(0.5 - d) * paint.back, saturate(0.5 - edge)));
}

// engine.text's strip, in texels at TextEm: the room round a glyph's cell, the baseline and the height of a capital.
const float CellRoom = 16, Baseline = 41, Capital = 26.4, WidestGlyph = 44;

/// The distance from a point to the nearest edge of a line's words, in texels: positive is inside. x is in the line's
/// pixels, y in texels above the baseline.
float wordsDistance(text.Text* t, float x, float above)
{
    float s = t.size / text.TextEm, best = -CellRoom;
    // Past a glyph's cell the strip holds other glyphs.
    if (above > Baseline + CellRoom || above < Baseline - text.TextEm - CellRoom) return best;
    for (uint i = 0; i < min(t.count, text.MaxTextChars); i++) {
        float2 at = float2((x - text.textGapAt(t, i)) / s, Baseline - above) + CellRoom;
        if (at.x < 0 || at.x > WidestGlyph + 2 * CellRoom) continue;
        best = max(best, text.textDistance(text.charAt(t, i), 0, at));
    }
    return best;
}

[Blend(Premultiplied)] colour LabelLook(in text.Text t, in Ink ink, in Placed o, in DrawRect r, Pixel px)
{
    Local l = localOf(o, px.local);
    float2 q = l.at / o.half * 0.5 + 0.5;
    if (t.width <= 0) return float4(0, 0, 0, 0);
    float d = wordsDistance(t, q.x * t.width, (1 - q.y) * Capital) + ink.weight;
    // Texels a pixel covers, across and down: the words are squeezed, so the two differ.
    float acrossTexels = t.width * text.TextEm / t.size / (2 * o.half.x) * length(l.xSlope);
    float downTexels = Capital / (2 * o.half.y) * length(l.ySlope);
    float pixels = d / (0.5 * (acrossTexels + downTexels));
    float cover = saturate(pixels + 0.5);
    return float4(ink.colour * max(cover, glow(-pixels) * smoothstep(-CellRoom, -CellRoom * 0.5, d)), cover);
}

/// The dial's lines go from green at the top through olive to red at the bottom.
float3 dialColour(float down)
{
    float3 top = float3(0.27, 0.47, 0.30), middle = float3(0.50, 0.52, 0.27), bottom = float3(0.50, 0.13, 0.12);
    return down < 0.5 ? lerp(top, middle, saturate(down * 2)) : lerp(middle, bottom, saturate(down * 2 - 1));
}

float hashOf(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

/// The distance to a line from a to b.
float toLine(float2 p, float2 a, float2 b)
{
    float2 along = b - a;
    return length(p - a - along * saturate(dot(p - a, along) / dot(along, along)));
}

/// A seven-segment digit's distance, 1 high and 0.6 wide round its middle, y down.
float digitDistance(float2 p, uint digit)
{
    static const uint lit[10] = { 0x77, 0x24, 0x5D, 0x6D, 0x2E, 0x6B, 0x7B, 0x25, 0x7F, 0x6F };
    uint on = lit[digit % 10];
    float w = 0.3, h = 0.5, d = 9;
    if ((on & 1) != 0) d = min(d, toLine(p, float2(-w, -h), float2(w, -h)));
    if ((on & 2) != 0) d = min(d, toLine(p, float2(-w, -h), float2(-w, 0)));
    if ((on & 4) != 0) d = min(d, toLine(p, float2(w, -h), float2(w, 0)));
    if ((on & 8) != 0) d = min(d, toLine(p, float2(-w, 0), float2(w, 0)));
    if ((on & 16) != 0) d = min(d, toLine(p, float2(-w, 0), float2(-w, h)));
    if ((on & 32) != 0) d = min(d, toLine(p, float2(w, 0), float2(w, h)));
    if ((on & 64) != 0) d = min(d, toLine(p, float2(-w, h), float2(w, h)));
    return d;
}

[Blend(Premultiplied)] colour RingsLook(in Rings rings, in Placed o, in DrawRect r, Pixel px)
{
    float2 q = localOf(o, px.local).at;
    float away = length(q);
    float k = clamp(round((away - rings.first) / rings.step), 0, float(rings.count - 1));
    float off = away - rings.first - k * rings.step;
    // Degrees clockwise from the top. Each ring's label stands just right of it, a longer one on the wider rings.
    float turn = degrees(atan2(q.x, -q.y));
    float labelled = 38 - k;
    bool label = turn > 0 && turn < labelled;
    float along = turn * away * 0.01745;
    float scribble = off - 5 * sin(along * 0.55 + k * 2.1) * sin(along * 0.23 + k);
    float ring = label ? saturate(1.4 - abs(scribble)) * step(0.25, hashOf(float2(floor(along / 9), k))) * 0.8 : saturate(3.2 - abs(off));
    // The numbers down the left and the bottom stand in a break of their ring.
    bool left = q.x < 0 && abs(q.y) < 13, below = q.y > 0 && abs(q.x) < 11;
    if (left || below) {
        float2 cell = left ? float2(-off, q.y) : float2(q.x, off);
        ring = saturate(1.6 - digitDistance(cell / 14, 9 - uint(k)) * 14) * 0.8;
    }
    float3 c = dialColour(px.uv.y) * ring;
    return float4(c, ring);
}

[Blend(Premultiplied)] colour TracksLook(in Tracks tracks, in Placed o, in DrawRect r, Pixel px)
{
    float2 q = localOf(o, px.local).at;
    float away = length(q);
    // Two families of lines, round the dial and out along the channel, joined where they are as far in as each other.
    float round1 = away - tracks.first, out1 = (abs(q.y) + tracks.channel) * 1.45;
    float bend = max(26 - abs(round1 - out1), 0) / 26;
    float field = min(round1, out1) - bend * bend * 26 * 0.25;
    float line = 0;
    float k = round(field / tracks.step);
    if (k >= 0) line = saturate(3 - abs(field - k * tracks.step) / (round1 < out1 ? 1 : 1.45));
    // The inner tracks end where the plugs and lamps are.
    if (abs(q.y) < 40 && k < 4) line = 0;
    float3 c = dialColour(px.uv.y) * line;

    // The digits stand between two lines round the dial: upright down the sides, facing out at the top and bottom.
    float row = floor(round1 / tracks.step);
    if (row >= 0 && out1 > round1 + 14 && abs(q.y) > 46) {
        float middle = tracks.first + (row + 0.5) * tracks.step;
        float turn = atan2(q.x, -q.y), count = floor(6.2832 * middle / 27);
        float place = (turn / 6.2832 + 0.5) * count, cell = floor(place);
        float along = (place - cell - 0.5) * 27, across = away - middle;
        bool side = abs(q.x) > abs(q.y) * 0.75;
        float2 at = side ? float2(q.x > 0 ? across : -across, q.x > 0 ? along : -along) : float2(q.y < 0 ? along : -along, q.y < 0 ? -across : across);
        at.x += 0.22 * at.y;
        float seed = hashOf(float2(cell, row + 3));
        uint digit = uint(hashOf(float2(cell, row + floor(time * 0.7 + seed * 5))) * 4);
        float shown = step(0.1, hashOf(float2(floor(cell / 7), row)));
        float d = digitDistance(at / 19, digit == 0 ? 5 : digit == 1 ? 9 : 6) * 19 - 2.6;
        c += float3(0.30, 0.90, 0.52) * shown * max(saturate(0.5 - d), glow(d) * 0.7) * (0.75 + 0.25 * seed);
    }
    return float4(c, 1);
}
