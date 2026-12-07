// xanadu.lines: shapes drawn from points a stack adds: an Outline of corners, a Polyline, an
// Arrow, and Digits for numbers. Each is an IShape (xanadu.shape has what they all can do).
module lines;
import xanadu.math;
import xanadu.stage;
import xanadu.store;
import xanadu.shape;
import xanadu.prims;

/// Any closed outline through up to 32 corners in order (either way round), straight between
/// them: Quilez's polygon. Add the corners, then draw it like any shape.
///
///     Outline house;
///     house.add(float2(-40, 40)); house.add(float2(40, 40)); house.add(float2(40, -10));
///     house.add(float2(0, -50)); house.add(float2(-40, -10));
///     c.paint(house, colours.white);
/// @cost 6
public struct Outline : IShape
{
    public Placement placement = Placement();
    public float2 corners[32];
    public int count = 0;

    public __init() => count = 0;

    /// Adds a corner after the last; past 32 they're dropped.
    /// @handle corner point
    [mutating] public void add(float2 corner)
    {
        if (count < 32)
        {
            corners[count] = corner;
            count++;
        }
    }

    /// A copy with a corner added after the last.
    /// @handle corner point
    public Outline added(float2 corner) { Outline r = this; r.add(corner); return r; }

    public float local(float2 p)
    {
        if (count < 1)
            return 1e10;
        float2 first = p - corners[0];
        float d = dot(first, first);
        float s = 1.0;
        for (int i = 0; i < count; i++)
        {
            int j = i == 0 ? count - 1 : i - 1;
            float2 e = corners[j] - corners[i];
            float2 w = p - corners[i];
            float2 b = w - e * clamp(dot(w, e) / max(dot(e, e), 1e-9), 0.0, 1.0);
            d = min(d, dot(b, b));
            bool3 c = bool3(p.y >= corners[i].y, p.y < corners[j].y, e.x * w.y > e.y * w.x);
            if (all(c) || !any(c))
                s = -s;
        }
        return s * sqrt(d);
    }
}

/// An open path through up to 32 points in order, `width` thick with round joins and ends; 0 for
/// a bare path to draw with stroked or haloed. Add the points as for an Outline.
/// @cost 5
public struct Polyline : IShape
{
    public Placement placement = Placement();
    public float2 points[32];
    public int count = 0;
    public float width = 0.0;
    /// How much of it is drawn, 0..1 of its length from its start: tracedTo animates it drawing itself on.
    public float until = 1.0;

    public __init(float width = 0.0) { count = 0; this.width = width; }

    /// A copy drawn only from its start to `progress` (0..1) of its length: a path drawing itself on.
    public Polyline tracedTo(float progress) { Polyline r = this; r.until = saturate(progress); return r; }

    /// Adds a point after the last; past 32 they're dropped.
    /// @handle point point
    [mutating] public void add(float2 point)
    {
        if (count < 32)
        {
            points[count] = point;
            count++;
        }
    }

    /// A copy with a point added after the last.
    /// @handle point point
    public Polyline added(float2 point) { Polyline r = this; r.add(point); return r; }

    public float local(float2 p)
    {
        if (count < 1)
            return 1e10;
        float2 first = p - points[0];
        float d = dot(first, first);
        // The length to draw: `until` of the whole.
        float total = 0.0;
        for (int i = 0; i + 1 < count; i++)
            total += length(points[i + 1] - points[i]);
        float left = until * total;
        for (int i = 0; i + 1 < count && left > 0.0; i++)
        {
            float2 ba = points[i + 1] - points[i];
            float segment = length(ba);
            // The last piece drawn stops part way along.
            float shown = min(left, segment) / max(segment, 1e-9);
            float2 pa = p - points[i];
            float h = clamp(dot(pa, ba) / max(dot(ba, ba), 1e-9), 0.0, shown);
            float2 off = pa - ba * h;
            d = min(d, dot(off, off));
            left -= segment;
        }
        return sqrt(d) - width * 0.5;
    }
}

/// An arrow pointing right, `span` from tail to tip: a shaft `width` thick and a head `head`
/// long and twice `width` + `head` across at its back. Rotate it to point elsewhere.
/// @cost 4
/// @handle span span right
/// @handle width span down
/// @handle head offset right
public struct Arrow : IShape
{
    public Placement placement = Placement();
    public float span;
    public float width;
    public float head;

    public __init(float span, float width, float head) { this.span = span; this.width = width; this.head = head; }

    public float local(float2 p)
    {
        float shaftLength = max(span - head, 0.0);
        // The shaft from the tail to the head's back; the head a triangle pointing right.
        float2 q = p - float2(-span * 0.5 + shaftLength * 0.5, 0.0);
        float2 b = abs(q) - float2(shaftLength * 0.5, width * 0.5);
        float shaft = length(max(b, 0.0)) + min(max(b.x, b.y), 0.0);
        float2 tip = float2(span * 0.5, 0.0);
        float2 h = float2(p.y, tip.x - p.x);            // the head's own space: tip up at (0, 0)
        float2 sz = float2(width + head, head);
        float2 hq = float2(sz.x * 0.5, sz.y);
        h.x = abs(h.x);
        float2 ha = h - hq * clamp(dot(h, hq) / dot(hq, hq), 0.0, 1.0);
        float2 hb = h - hq * float2(clamp(h.x / hq.x, 0.0, 1.0), 1.0);
        float s = -sign(hq.y);
        float2 hd = min(float2(dot(ha, ha), s * (h.x * hq.y - h.y * hq.x)), float2(dot(hb, hb), s * (h.y - hq.y)));
        float headDistance = -sqrt(hd.x) * sign(hd.y);
        return min(shaft, headDistance);
    }
}

/// A number in seven-segment digits, like a clock or a scoreboard: `value` (its whole part, as a
/// positive number) in digits `height` tall, strokes `thickness` thick. `places` above 0 always
/// shows that many digits, zeros in front; 0 shows as many as it needs (up to 8). Centred on the
/// whole number. A shape: combo counters, BPM, a countdown.
///
///     c.paint(Digits(combo, 40, 5), colours.white);
/// @cost 9
public struct Digits : IShape
{
    public Placement placement = Placement();
    public float value;
    public float height;
    public float thickness;
    public int places = 0;

    public __init(float value, float height, float thickness = 0.0, int places = 0)
    {
        this.value = value; this.height = height; this.thickness = thickness > 0.0 ? thickness : height * 0.12; this.places = places;
    }

    /// How many digits it draws.
    public property int count
    {
        get
        {
            if (places > 0)
                return min(places, 8);
            float v = floor(abs(value));
            int n = 1;
            for (int k = 1; k < 8; k++)
                if (v >= pow(10.0, float(k)))
                    n = k + 1;
            return n;
        }
    }

    /// The segments lit for digit `d` (bits a to g: top, top right, bottom right, bottom, bottom left, top left, middle).
    /// @hidden
    public uint segmentsOf(int d)
    {
        switch (d)
        {
            case 0: return 0x3Fu;
            case 1: return 0x06u;
            case 2: return 0x5Bu;
            case 3: return 0x4Fu;
            case 4: return 0x66u;
            case 5: return 0x6Du;
            case 6: return 0x7Du;
            case 7: return 0x07u;
            case 8: return 0x7Fu;
            default: return 0x6Fu;
        }
    }

    /// The distance to digit `d` drawn with its middle at the origin.
    /// @hidden
    public float digitDistance(float2 p, int d)
    {
        float w = height * 0.55, h = height;
        float hx = w * 0.5 - thickness * 0.5, hy = h * 0.5 - thickness * 0.5;
        float gap = thickness * 0.6;   // the segments stop short of the corners, as on a real display
        uint lit = segmentsOf(d);
        float best = 1e10;
        // a, d, g: across; b, c, e, f: up and down.
        float4 seg[7] = {
            float4(-hx + gap, -hy, hx - gap, -hy),   // a
            float4(hx, -hy + gap, hx, -gap),         // b
            float4(hx, gap, hx, hy - gap),           // c
            float4(-hx + gap, hy, hx - gap, hy),     // d
            float4(-hx, gap, -hx, hy - gap),         // e
            float4(-hx, -hy + gap, -hx, -gap),       // f
            float4(-hx + gap, 0.0, hx - gap, 0.0)    // g
        };
        for (int k = 0; k < 7; k++)
        {
            if ((lit & (1u << uint(k))) == 0u)
                continue;
            float2 a = seg[k].xy, b = seg[k].zw;
            float2 pa = p - a, ba = b - a;
            float t = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-9));
            best = min(best, length(pa - ba * t) - thickness * 0.5);
        }
        return best;
    }

    public float local(float2 p)
    {
        int n = count;
        float advance = height * 0.55 + thickness * 1.5;
        float total = advance * float(n);
        // Which slot the point is over, counted from the left, and its neighbours.
        float fromLeft = p.x + total * 0.5;
        int slot = clamp(int(floor(fromLeft / advance)), 0, n - 1);
        float v = floor(abs(value));
        float d = 1e10;
        for (int k = max(slot - 1, 0); k <= min(slot + 1, n - 1); k++)
        {
            int fromRight = n - 1 - k;
            int digit = int(mod(floor(v / pow(10.0, float(fromRight))), 10.0));
            float2 middle = float2(-total * 0.5 + advance * (float(k) + 0.5), 0.0);
            d = min(d, digitDistance(p - middle, digit));
        }
        return d;
    }
}

/// Slope-corrected anti-aliased coverage (0..1) of a 1D curve y(x) at vertical offset `deltaY` and local `slope` (dy/dx),
/// with half-stroke `halfWidth` pixels.
public float curveCoverage(float deltaY, float slope, float halfWidth)
{
    float dist = abs(deltaY) / sqrt(1.0 + slope * slope);
    return saturate(halfWidth + 0.5 - dist);
}

/// Signed distance to a closed polygon stored in `points[first .. first + count)` (negative inside, positive outside).
public float polygonDistance(List<float2> points, uint first, uint count, float2 p)
{
    if (count < 3)
        return 1e9;
    float bestSq = 1e20;
    float sign = 1.0;
    for (uint i = 0; i < count; i++)
    {
        float2 a = points[first + i];
        float2 b = points[first + (i + 1) % count];
        float2 e = b - a, w = p - a;
        float2 d = w - e * saturate(dot(w, e) / max(dot(e, e), 1e-9));
        bestSq = min(bestSq, dot(d, d));
        bool c1 = p.y >= a.y;
        bool c2 = p.y < b.y;
        bool c3 = e.x * w.y > e.y * w.x;
        if ((c1 && c2 && c3) || (!c1 && !c2 && !c3))
            sign = -sign;
    }
    return sign * sqrt(bestSq);
}

/// Transforms a local point `local` (x across, y along from midpoint) into world space along segment `from -> to`
/// with across-width `width` (positive along `to - from`, perpendicular right).
public float2 segmentGuide(float2 from, float2 to, float width, float2 local)
{
    float2 span = to - from;
    float len = max(length(span), 1e-4);
    float2 along = span / len;
    float2 perp = float2(-along.y, along.x);
    return (from + to) * 0.5 + perp * (local.x * width) + along * local.y;
}
