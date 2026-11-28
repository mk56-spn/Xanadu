// A timeline on the GPU (Docs/render-graph.md "Timelines on the GPU"): every tool's timeline (the animator's, the level
// editor's, the shader tool's clips) hands its marks over as data, in time across and pixels down, and this stack
// places and draws them, one copy of a quad each; and answers what the pointer is on (pick.slang). Zooming or panning
// moves the axis and nothing else. UI/Systems/Timeline/TimelineStack.cs fills it.
import xanadu;

/// One thing drawn on a timeline: where it runs in time and down the panel, its colours and its kind.
struct Mark
{
    float4 place;   // from ms, to ms, top, bottom (pixels, the panel's space)
    float4 colour;
    float4 other;   // a band's colour where it runs backwards; a playhead's tab size in x
    uint4 look;     // kind, its curve's first sample in `curves`, flags, width or radius (float bits)
};

static const uint LINE = 0, PLAYHEAD = 1, KEY_SQUARE = 2, KEY_DIAMOND = 3, KEY_CIRCLE = 4, BAND = 5, STEP_BAND = 6,
    BAR = 7, HAIRLINE = 8;
/// A line held to the axis's ends rather than left off it.
static const uint CLAMPED = 1;

/// Samples of a band's curve, its whole span evenly.
static const uint SAMPLES = 49;
/// A band's room inside its row, its thinnest half, the narrowest span a shape reads in, and a step's tick.
static const float ROW_PADDING = 4, HAIR_HALF = 0.75, MIN_SHAPE = 12, STEP_TICK = 2;

[Host] List<Mark> marks;
/// Each band's speed over its span at SAMPLES even steps, over its peak (1 the fastest): negative where it runs back.
[Host] List<float> curves;

[Default(0)] uniform int markCount;
/// The panel: where its top left is, and its size, in the pixels the marks are in.
uniform float2 origin;
[Default(1, 1)] uniform float2 area;
/// Time across: the window's start and end (ms), and where it runs from and to (pixels).
[Default(0, 1000, 0, 1)] uniform float4 axis;

/// The pixel x of a time; off the axis's ends outside the window.
float xOf(float ms) { return axis.z + (ms - axis.x) / max(axis.y - axis.x, 1e-6) * (axis.w - axis.z); }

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
        float2 c = float2(xOf(m.place.x), (top + bottom) * 0.5);
        return float4(c - w - 1, c + w + 1);
    }
    float from = max(xOf(m.place.x), axis.z), to = min(xOf(m.place.y), axis.w);
    return to > from ? float4(from, top, to, bottom) : float4(0, 0, 0, 0);
}

/// Mark `copy`'s quad, round what it covers; `local` is the pixel in the marks' space.
[Draw(shade: markLook, copies: markCount)]
ItemVertex marked(ItemVertex v)
{
    float4 r = extent(marks[copy]);
    float2 p = lerp(r.xy, r.zw, v.uv);
    v.position = onTarget(v, p);
    v.local = p;
    return v;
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

float4 markLook(ItemInput i)
{
    Mark m = marks[copy];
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
        float2 d = abs(px - float2(xOf(m.place.x), middle));
        float edge = kind == KEY_SQUARE ? max(d.x, d.y) : kind == KEY_DIAMOND ? (d.x + d.y) * 0.70710678 : length(d);
        float r = kind == KEY_DIAMOND ? w * 0.70710678 : w;
        cover = saturate(r - edge + 0.5);
    }
    else if (kind == BAR)
    {
        cover = barCover(px, xOf(m.place.x), xOf(m.place.y), top, bottom);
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
