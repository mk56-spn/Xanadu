// A timeline on the GPU (Docs/render-graph.md "Timelines on the GPU"): every tool's timeline (the animator's, the level
// editor's, the shader tool's clips) hands its marks over as data, in time across and pixels down, and this stack
// places and draws them, one copy of a quad each; and answers what the pointer is on (pick.xs). Zooming or panning
// moves the axis and nothing else. UI/Systems/Timeline/TimelineStack.cs fills it.
import xanadu;

/// One thing drawn on a timeline: where it runs in time and down the panel, its colours and its kind.
struct Mark
{
    float4 place;   // from, to (ms, or pixels when PIXELS), top, bottom (pixels, the panel's space); a polygon's
                    // anchor across, unused, its anchor down, its corners
    float4 colour;
    float4 other;   // a band's colour where it runs backwards; a playhead's tab size in x; a bar's pixels added to
                    // its ends in x and y (in time); a gradient's colour at its bottom; a key's ring thickness in x and
                    // its shift across (pixels) in y
    uint4 look;     // kind, its curve's first sample in `curves` (a polygon's first corner in `points`), flags, width
                    // or radius, or an outline's thickness (float bits)
};

const uint LINE = 0, PLAYHEAD = 1, KEY_SQUARE = 2, KEY_DIAMOND = 3, KEY_CIRCLE = 4, BAND = 5, STEP_BAND = 6,
    BAR = 7, HAIRLINE = 8, GRADIENT = 9, POLYGON = 10;
/// A line held to the axis's ends rather than left off it; across in pixels, not time; only its edge, `width` thick.
const uint CLAMPED = 1, PIXELS = 2, OUTLINE = 4;
/// Only a bar's first, or last, `width` pixels: the grips at its ends.
const uint EDGE_START = 8, EDGE_END = 16;

/// Samples of a band's curve, its whole span evenly.
const uint SAMPLES = 49;
/// A band's room inside its row, its thinnest half, the narrowest span a shape reads in, and a step's tick.
const float ROW_PADDING = 4, HAIR_HALF = 0.75, MIN_SHAPE = 12, STEP_TICK = 2;

inbox Mark marks;
/// Each band's speed over its span at SAMPLES even steps, over its peak (1 the fastest): negative where it runs back.
inbox float curves;
/// Polygons' corners, from their anchor, in pixels.
inbox float2 points;

[Default(0)] uniform int markCount;
/// The panel: where its top left is, and its size, in the pixels the marks are in.
uniform float2 origin;
[Default(1, 1)] uniform float2 area;
/// Time across: the window's start and end (ms), and where it runs from and to (pixels).
[Default(0, 1000, 0, 1)] uniform float4 axis;

/// The pixel x of a time; off the axis's ends outside the window.
float xOf(float ms) { return axis.z + (ms - axis.x) / max(axis.y - axis.x, 1e-6) * (axis.w - axis.z); }

/// A mark's ends across: in pixels as given, or its times placed, with any pixels added on.
float2 across(Mark m)
{
    if ((m.look.z & PIXELS) != 0)
        return m.place.xy;
    float2 x = float2(xOf(m.place.x), xOf(m.place.y)) + m.other.xy;
    // A bar is never narrower than `other.z` pixels, widened about its middle, so a short one still shows.
    if (m.look.x == BAR && x.y - x.x < m.other.z)
        x = (x.x + x.y) * 0.5 + float2(-0.5, 0.5) * m.other.z;
    float w = widthOf(m);
    if ((m.look.z & EDGE_START) != 0)
        x.y = x.x + w;
    if ((m.look.z & EDGE_END) != 0)
        x.x = x.y - w;
    return x;
}

/// Whether a time is in the window, a little either side for times that round onto its ends.
bool shows(float ms) { return ms >= axis.x - 1 && ms <= axis.y + 1; }

/// A point in the marks' pixels, on the target.
float2 onTarget(ItemVertex v, float2 p) { return v.rest.corner + (p - origin) * v.rest.size / area; }

float widthOf(Mark m) { return asfloat(m.look.w); }

/// The rect (min x, y, max x, y) a mark covers, or an empty one when it shows nothing.
float4 extent(Mark m)
{
    uint kind = m.look.x;
    float w = widthOf(m), top = m.place.z, bottom = m.place.w;
    if (kind == LINE || kind == PLAYHEAD)
    {
        if (!shows(m.place.x))
            return float4(0, 0, 0, 0);
        float x = xOf(m.place.x);
        if ((m.look.z & CLAMPED) != 0 || kind == PLAYHEAD)
            x = clamp(x, axis.z, axis.w);
        float reach = kind == PLAYHEAD ? max(w, m.other.x) * 0.5 + 1 : w * 0.5 + 1;
        return float4(x - reach, top - (kind == PLAYHEAD ? 4 : 0), x + reach, bottom);
    }
    if (kind <= KEY_CIRCLE)
    {
        if (!shows(m.place.x))
            return float4(0, 0, 0, 0);
        float2 c = float2(xOf(m.place.x) + m.other.y, (top + bottom) * 0.5);
        float reach = w + max(m.other.x, 0) + 1;
        return float4(c - reach, c + reach);
    }
    if (kind == POLYGON)
    {
        float2 anchor = float2((m.look.z & PIXELS) != 0 ? m.place.x : xOf(m.place.x), m.place.z), lo = 1e9, hi = -1e9;
        for (uint k = 0; k < uint(m.place.w); k++)
        {
            lo = min(lo, points[m.look.y + k]);
            hi = max(hi, points[m.look.y + k]);
        }
        return float4(anchor + lo - 1, anchor + hi + 1);
    }
    if (kind == BAR || kind == GRADIENT)
    {
        float2 x = across(m);
        if ((m.look.z & PIXELS) == 0)
            x = float2(max(x.x, axis.z), min(x.y, axis.w));
        return x.y > x.x ? float4(x.x, top, x.y, bottom) : float4(0, 0, 0, 0);
    }
    float from = max(xOf(m.place.x), axis.z), to = min(xOf(m.place.y), axis.w);
    return to > from ? float4(from, top, to, bottom) : float4(0, 0, 0, 0);
}

/// How far inside a polygon a point is, in pixels (negative outside), its corners from `first` on.
float insidePolygon(float2 p, uint first, uint count)
{
    float d = 1e9;
    bool inside = false;
    for (uint k = 0, j = count - 1; k < count; j = k++)
    {
        float2 a = points[first + j], b = points[first + k], e = b - a, w = p - a;
        float2 q = w - e * saturate(dot(w, e) / max(dot(e, e), 1e-9));
        d = min(d, length(q));
        if ((a.y > p.y) != (b.y > p.y) && p.x < a.x + (p.y - a.y) / (b.y - a.y) * e.x)
            inside = !inside;
    }
    return inside ? d : -d;
}

/// Mark `n`'s quad, round what it covers; `local` is the pixel in the marks' space.
system marked each n < markCount reads marks, curves, points
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);
        float4 r = extent(marks[n]);
        float2 p = lerp(r.xy, r.zw, v.uv);
        v.position = onTarget(v, p);
        v.local = p;
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge markLook(f, marks[n]) into frame;
    }
}

/// How much of a pixel at `px` an upright bar from `a` to `b` across and `top` to `bottom` down covers.
float barCover(float2 px, float a, float b, float top, float bottom)
{
    float2 inside = min(float2(px.x - a, b - px.x), float2(px.y - top, bottom - px.y));
    return saturate(min(inside.x, inside.y) + 0.5);
}

/// A band's speed at a share of its span, between its samples.
float speedAt(uint first, float t)
{
    float at = saturate(t) * (SAMPLES - 1);
    uint s = min(uint(at), SAMPLES - 2);
    return lerp(curves[first + s], curves[first + s + 1], at - s);
}

float4 markLook(ItemInput i, Mark m)
{
    float2 px = i.local;
    uint kind = m.look.x;
    float w = widthOf(m), top = m.place.z, bottom = m.place.w, middle = (top + bottom) * 0.5;
    float cover = 0;
    float4 c = m.colour;
    if (kind == LINE || kind == PLAYHEAD)
    {
        float x = xOf(m.place.x);
        if ((m.look.z & CLAMPED) != 0 || kind == PLAYHEAD)
            x = clamp(x, axis.z, axis.w);
        cover = barCover(px, x - w * 0.5, x + w * 0.5, top, bottom);
        if (kind == PLAYHEAD && m.other.x > 0)
            cover = max(cover, barCover(px, x - m.other.x * 0.5, x + m.other.x * 0.5, top - 4, top - 4 + m.other.x));
    }
    else if (kind <= KEY_CIRCLE)
    {
        float2 d = abs(px - float2(xOf(m.place.x) + m.other.y, middle));
        float edge = kind == KEY_SQUARE ? max(d.x, d.y) : kind == KEY_DIAMOND ? (d.x + d.y) * 0.70710678 : length(d);
        float r = kind == KEY_DIAMOND ? w * 0.70710678 : w;
        cover = (m.look.z & OUTLINE) != 0 ? saturate(m.other.x * 0.5 + 0.5 - abs(r - edge)) : saturate(r - edge + 0.5);
    }
    else if (kind == BAR || kind == GRADIENT)
    {
        float2 x = across(m);
        cover = barCover(px, x.x, x.y, top, bottom);
        if ((m.look.z & OUTLINE) != 0)
            cover = min(cover, 1 - barCover(px, x.x + w, x.y - w, top + w, bottom - w));
        if (kind == GRADIENT)
            c = lerp(m.colour, m.other, saturate((px.y - top) / max(bottom - top, 1)));
    }
    else if (kind == POLYGON)
    {
        float2 anchor = float2((m.look.z & PIXELS) != 0 ? m.place.x : xOf(m.place.x), m.place.z);
        cover = saturate(insidePolygon(px - anchor, m.look.y, uint(m.place.w)) + 0.5);
    }
    else
    {
        float from = xOf(m.place.x), to = xOf(m.place.y), half = HAIR_HALF;
        if (kind == STEP_BAND && to - from >= MIN_SHAPE && px.x >= to - STEP_TICK)
            half = (bottom - top) * 0.5 - 1;
        else if (kind == BAND && to - from >= MIN_SHAPE)
        {
            float speed = speedAt(m.look.y, (px.x - from) / (to - from));
            half = max(HAIR_HALF, max((bottom - top) * 0.5 - ROW_PADDING, HAIR_HALF) * abs(speed));
            if (speed < 0)
                c = m.other;
        }
        cover = barCover(px, from, to, middle - half, middle + half);
    }
    return float4(c.rgb, c.a * cover);
}
