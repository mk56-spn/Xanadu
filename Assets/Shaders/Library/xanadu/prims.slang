// xanadu.prims: the plain 2D shapes, each an IShape (xanadu.shape has what they all can do):
// circles, boxes, lines, arcs, polygons, stars, hearts, eggs… Sizes are full widths and heights;
// round shapes take a radius. Most distances are Inigo Quilez's (iquilezles.org/articles/distfunctions2d).
module prims;
import xanadu.math;
import xanadu.stage;
import xanadu.shape;

/// @cost 1
/// @handle radius radius
public struct Circle : IShape
{
    public Placement placement = Placement();
    public float radius;

    public __init(float radius) => this.radius = radius;

    public float local(float2 p) => length(p) - radius;
}

/// A line from `a` to `b`, `width` thick with round ends (a capsule); 0 for a bare line to draw with stroked or haloed.
/// @cost 2
/// @handle a point
/// @handle b point
/// @handle width width a b
public struct Line : IShape
{
    public Placement placement = Placement();
    public float2 a;
    public float2 b;
    public float width;

    public __init(float2 a, float2 b, float width = 0.0) { this.a = a; this.b = b; this.width = width; }

    public float local(float2 p)
    {
        float2 pa = p - a, ba = b - a;
        float h = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-9));
        return length(pa - ba * h) - width * 0.5;
    }
}

/// A box `size` wide and high, its corners rounded by `radius`.
/// @cost 2
/// @handle size size
/// @handle radius corner
public struct Box : IShape
{
    public Placement placement = Placement();
    public float2 size;
    public float radius;

    public __init(float2 size, float radius = 0.0) { this.size = size; this.radius = radius; }

    public float local(float2 p)
    {
        float2 q = abs(p) - size * 0.5 + radius;
        return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
    }
}

public extension Box
{
    /// outlined (a line `width` wide just inside the edge), but only along the chosen `sides`
    /// (side.top | side.left, …). Where a chosen side meets one that isn't, the line ends at the
    /// corner's diagonal (half a rounded corner).
    public float outlined(float2 position, uint sides, float width, float soft = 1.0)
    {
        Placement at = placement;
        float2 p = at.toLocal(position);
        // How far past the straight part of each side the point is: the corner's diagonal is where they're equal.
        float2 past = abs(p) - (size * 0.5 - radius);
        float upright = (sides & (p.x < 0.0 ? side.left : side.right)) != 0 ? 1.0 : 0.0;
        float level = (sides & (p.y < 0.0 ? side.top : side.bottom)) != 0 ? 1.0 : 0.0;
        float edge = soft * 0.5 / at.scale;
        float shown = lerp(level, upright, smoothstep(-edge, edge, past.x - past.y));
        return sdf.stroked(distance(position) + width * 0.5, width, soft) * shown;
    }

    /// outlined at the pixel being shaded, from the quad's centre.
    public float outlined(uint sides, float width, float soft = 1.0) => outlined(shading.canvas.centred, sides, width, soft);
}

/// A box `size` wide and high with its own radius per corner: (bottom right, top right, bottom left, top left), y down.
/// @cost 3
/// @handle size size
/// @handle corners corner
public struct CornerBox : IShape
{
    public Placement placement = Placement();
    public float2 size;
    public float4 corners;

    public __init(float2 size, float4 corners) { this.size = size; this.corners = corners; }

    public float local(float2 p)
    {
        float4 r = corners;
        r.xy = (p.x > 0.0) ? r.xy : r.zw;
        r.x = (p.y > 0.0) ? r.x : r.y;
        float2 q = abs(p) - size * 0.5 + r.x;
        return min(max(q.x, q.y), 0.0) + length(max(q, 0.0)) - r.x;
    }
}

/// A box `size` wide and high with its corners cut off at 45° by `chamfer`.
/// @cost 3
/// @handle size size
/// @handle chamfer corner
public struct ChamferBox : IShape
{
    public Placement placement = Placement();
    public float2 size;
    public float chamfer;

    public __init(float2 size, float chamfer) { this.size = size; this.chamfer = chamfer; }

    public float local(float2 p)
    {
        p = abs(p) - size * 0.5;
        p = (p.y > p.x) ? p.yx : p.xy;
        p.y += chamfer;
        const float k = 1.0 - sqrt(2.0);
        if (p.y < 0.0 && p.y + p.x * k < 0.0)
            return p.x;
        if (p.x < p.y)
            return (p.x + p.y) * sqrt(0.5);
        return length(p);
    }
}

/// A plus sign `size.x` across (end to end) with arms `size.y` thick, `radius` rounding it.
/// @cost 3
/// @handle size size
/// @handle radius reach
public struct Cross : IShape
{
    public Placement placement = Placement();
    public float2 size;
    public float radius;

    public __init(float2 size, float radius = 0.0) { this.size = size; this.radius = radius; }

    public float local(float2 p)
    {
        float2 half = size * 0.5;
        p = abs(p);
        p = (p.y > p.x) ? p.yx : p.xy;
        float2 q = p - half;
        float k = max(q.y, q.x);
        float2 w = (k > 0.0) ? q : float2(half.y - p.x, -k);
        return sign(k) * length(max(w, 0.0)) + radius;
    }
}

/// A ring `thickness` wide with a gap: `gap` is the gap's half angle in radians (0 for a full ring), facing down.
/// @cost 4
/// @handle radius radius
/// @handle thickness width
/// @handle gap angle down
public struct Arc : IShape
{
    public Placement placement = Placement();
    public float radius;
    public float thickness;
    public float gap;

    public __init(float radius, float thickness, float gap = 0.0) { this.radius = radius; this.thickness = thickness; this.gap = gap; }

    public float local(float2 p)
    {
        // Quilez's ring shows an arc of half angle `shown` centred below; flipped
        // and opened to everything but the gap, the gap faces down.
        float shown = PI - gap;
        float2 n = float2(sin(shown), cos(shown));
        p.y = -p.y;
        p.x = abs(p.x);
        p = float2(n.y * p.x - n.x * p.y, n.x * p.x + n.y * p.y);
        return max(abs(length(p) - radius) - thickness * 0.5,
                   length(float2(p.x, max(0.0, abs(radius - p.y) - thickness * 0.5))) * sign(p.x));
    }
}

/// An equilateral triangle pointing up, `radius` from its centre to each side's middle × √3.
/// @cost 3
/// @handle radius radius
public struct Triangle : IShape
{
    public Placement placement = Placement();
    public float radius;

    public __init(float radius) => this.radius = radius;

    public float local(float2 p)
    {
        const float k = sqrt(3.0);
        float r = radius;
        p.y = -p.y;
        p.x = abs(p.x) - r;
        p.y = p.y + r / k;
        if (p.x + k * p.y > 0.0)
            p = float2(p.x - k * p.y, -k * p.x - p.y) / 2.0;
        p.x -= clamp(p.x, -2.0 * r, 0.0);
        return -length(p) * sign(p.y);
    }
}

/// A slanted box `width` wide and `height` high, its top shifted right by `skew`.
/// @cost 4
/// @handle width span right
/// @handle height span down
/// @handle skew offset right top
public struct Parallelogram : IShape
{
    public Placement placement = Placement();
    public float width;
    public float height;
    public float skew;

    public __init(float width, float height, float skew) { this.width = width; this.height = height; this.skew = skew; }

    public float local(float2 p)
    {
        float wi = width * 0.5, he = height * 0.5;
        float2 e = float2(skew, he);
        p.y = -p.y;
        p = (p.y < 0.0) ? -p : p;
        float2 w = p - e;
        w.x -= clamp(w.x, -wi, wi);
        float2 d = float2(dot(w, w), -w.y);
        float s = p.x * e.y - p.y * e.x;
        p = (s < 0.0) ? -p : p;
        float2 v = p - float2(wi, 0);
        v -= e * clamp(dot(v, e) / dot(e, e), -1.0, 1.0);
        d = min(d, float2(dot(v, v), wi * he - abs(s)));
        return sqrt(d.x) * sign(-d.y);
    }
}

/// A six-pointed star.
/// @cost 3
/// @handle radius radius
public struct Star6 : IShape
{
    public Placement placement = Placement();
    public float radius;

    public __init(float radius) => this.radius = radius;

    public float local(float2 p)
    {
        const float4 k = float4(-0.5, 0.8660254038, 0.5773502692, 1.7320508076);
        p = abs(p);
        p -= 2.0 * min(dot(k.xy, p), 0.0) * k.xy;
        p -= 2.0 * min(dot(k.yx, p), 0.0) * k.yx;
        p -= float2(clamp(p.x, radius * k.z, radius * k.w), radius);
        return length(p) * sign(p.y);
    }
}

/// A crescent: a circle of `radius` with a bite of radius `bite` taken from `offset` to its right.
/// @cost 4
/// @handle radius radius
/// @handle bite radius offset
/// @handle offset offset right
public struct Moon : IShape
{
    public Placement placement = Placement();
    public float radius;
    public float bite;
    public float offset;

    public __init(float radius, float bite, float offset) { this.radius = radius; this.bite = bite; this.offset = offset; }

    public float local(float2 p)
    {
        float d = offset, ra = radius, rb = bite;
        p.y = abs(p.y);
        float a = (ra * ra - rb * rb + d * d) / (2.0 * d);
        float b = sqrt(max(ra * ra - a * a, 0.0));
        if (d * (p.x * b - p.y * a) > d * d * max(b - p.y, 0.0))
            return length(p - float2(a, b));
        return max(length(p) - ra, -(length(p - float2(d, 0)) - rb));
    }
}

/// An ellipse `radius.x` across from its centre to the sides and `radius.y` to the top and bottom
/// (Quilez's exact distance, solving the quartic).
/// @cost 5
/// @handle radius half
public struct Ellipse : IShape
{
    public Placement placement = Placement();
    public float2 radius;

    public __init(float2 radius) => this.radius = radius;

    public float local(float2 p)
    {
        float2 ab = max(radius, float2(1e-4));
        if (abs(ab.x - ab.y) < 1e-3 * max(ab.x, ab.y))
            return length(p) - ab.x;
        p = abs(p);
        if (p.x > p.y) { p = p.yx; ab = ab.yx; }
        float l = ab.y * ab.y - ab.x * ab.x;
        float m = ab.x * p.x / l, m2 = m * m;
        float n = ab.y * p.y / l, n2 = n * n;
        float c = (m2 + n2 - 1.0) / 3.0, c3 = c * c * c;
        float q = c3 + m2 * n2 * 2.0;
        float d = c3 + m2 * n2;
        float g = m + m * n2;
        float co;
        if (d < 0.0)
        {
            float h = acos(clamp(q / c3, -1.0, 1.0)) / 3.0;
            float s = cos(h), t = sin(h) * sqrt(3.0);
            float rx = sqrt(max(-c * (s + t + 2.0) + m2, 0.0));
            float ry = sqrt(max(-c * (s - t + 2.0) + m2, 0.0));
            co = (ry + sign(l) * rx + abs(g) / max(rx * ry, 1e-9) - m) / 2.0;
        }
        else
        {
            float h = 2.0 * m * n * sqrt(d);
            float s = sign(q + h) * pow(abs(q + h), 1.0 / 3.0);
            float u = sign(q - h) * pow(abs(q - h), 1.0 / 3.0);
            float rx = -s - u - c * 4.0 + 2.0 * m2;
            float ry = (s - u) * sqrt(3.0);
            float rm = sqrt(rx * rx + ry * ry);
            co = (ry / sqrt(max(rm - rx, 1e-9)) + 2.0 * g / rm - m) / 2.0;
        }
        co = clamp(co, 0.0, 1.0);
        float2 r = ab * float2(co, sqrt(1.0 - co * co));
        return length(r - p) * sign(p.y - r.y);
    }
}

/// A regular polygon with `sides` equal sides (3 a triangle, 5 a pentagon, 6 a hexagon, …), its
/// corners `radius` from the centre. One corner points up when `sides` is odd; an even count sits
/// on a flat side.
/// @cost 3
/// @handle radius radius
/// @handle sides count 3
public struct Polygon : IShape
{
    public Placement placement = Placement();
    public float sides;
    public float radius;

    public __init(float sides, float radius) { this.sides = sides; this.radius = radius; }

    public float local(float2 p)
    {
        // Folded into half of one side's slice, measured to that side.
        float half = PI / max(sides, 2.0);
        float angle = mod(atan2(p.x, p.y), 2.0 * half) - half;
        p = length(p) * float2(cos(angle), abs(sin(angle)));
        p -= radius * float2(cos(half), sin(half));
        p.y += clamp(-p.y, 0.0, radius * sin(half));
        return length(p) * sign(p.x);
    }
}

/// A star with `points` tips `radius` from the centre, one pointing up when `points` is odd.
/// `sharpness` 0 is the plain polygon, 1 the thinnest spikes (Quilez's star).
/// @cost 3
/// @handle radius radius
/// @handle points count 3
/// @handle sharpness ratio up
public struct Star : IShape
{
    public Placement placement = Placement();
    public float points;
    public float radius;
    public float sharpness;

    public __init(float points, float radius, float sharpness = 0.6) { this.points = points; this.radius = radius; this.sharpness = sharpness; }

    public float local(float2 p)
    {
        float n = max(points, 2.0);
        float m = lerp(n, 2.0, saturate(sharpness));
        float an = PI / n, en = PI / m;
        float2 acs = float2(cos(an), sin(an)), ecs = float2(cos(en), sin(en));
        float angle = mod(atan2(p.x, p.y), 2.0 * an) - an;
        p = length(p) * float2(cos(angle), abs(sin(angle)));
        p -= radius * acs;
        p += ecs * clamp(-dot(p, ecs), 0.0, radius * acs.y / ecs.y);
        return length(p) * sign(p.x);
    }
}

/// A diamond `size` wide and high, its corners on the middles of that box's sides.
/// @cost 2
/// @handle size size
public struct Rhombus : IShape
{
    public Placement placement = Placement();
    public float2 size;

    public __init(float2 size) => this.size = size;

    public float local(float2 p)
    {
        float2 b = size * 0.5;
        p = abs(p);
        float2 e = b - 2.0 * p;
        float h = clamp((e.x * b.x - e.y * b.y) / dot(b, b), -1.0, 1.0);
        float d = length(p - 0.5 * b * float2(1.0 - h, 1.0 + h));
        return d * sign(p.x * b.y + p.y * b.x - b.x * b.y);
    }
}

/// A trapezoid `height` high, `bottom` wide along its bottom and `top` wide along its top.
/// @cost 3
/// @handle bottom span right bottom
/// @handle top span right top
/// @handle height span down
public struct Trapezoid : IShape
{
    public Placement placement = Placement();
    public float bottom;
    public float top;
    public float height;

    public __init(float bottom, float top, float height) { this.bottom = bottom; this.top = top; this.height = height; }

    public float local(float2 p)
    {
        float r1 = bottom * 0.5, r2 = top * 0.5, he = height * 0.5;
        p.y = -p.y;
        float2 k1 = float2(r2, he);
        float2 k2 = float2(r2 - r1, 2.0 * he);
        p.x = abs(p.x);
        float2 ca = float2(p.x - min(p.x, p.y < 0.0 ? r1 : r2), abs(p.y) - he);
        float2 cb = p - k1 + k2 * clamp(dot(k1 - p, k2) / dot(k2, k2), 0.0, 1.0);
        float s = (cb.x < 0.0 && ca.y < 0.0) ? -1.0 : 1.0;
        return s * sqrt(min(dot(ca, ca), dot(cb, cb)));
    }
}

/// A triangle `width` across its base and `height` from the base to its tip, pointing up.
/// @cost 3
/// @handle width span right
/// @handle height span down
public struct Spike : IShape
{
    public Placement placement = Placement();
    public float width;
    public float height;

    public __init(float width, float height) { this.width = width; this.height = height; }

    public float local(float2 p)
    {
        // Quilez's isosceles triangle: tip on the origin, base `height` below it.
        float2 q = float2(width * 0.5, height);
        p.y += height * 0.5;
        p.x = abs(p.x);
        float2 a = p - q * clamp(dot(p, q) / dot(q, q), 0.0, 1.0);
        float2 b = p - q * float2(clamp(p.x / q.x, 0.0, 1.0), 1.0);
        float s = -sign(q.y);
        float2 d = min(float2(dot(a, a), s * (p.x * q.y - p.y * q.x)), float2(dot(b, b), s * (p.y - q.y)));
        return -sqrt(d.x) * sign(d.y);
    }
}

/// A slice of a disc `radius` round, opening upwards `angle` radians either side of straight up
/// (PI is the whole disc).
/// @cost 3
/// @handle radius radius
/// @handle angle angle up
public struct Pie : IShape
{
    public Placement placement = Placement();
    public float radius;
    public float angle;

    public __init(float radius, float angle) { this.radius = radius; this.angle = angle; }

    public float local(float2 p)
    {
        float2 c = float2(sin(angle), cos(angle));
        p.y = -p.y;
        p.x = abs(p.x);
        float l = length(p) - radius;
        float m = length(p - c * clamp(dot(p, c), 0.0, radius));
        return max(l, m * sign(c.y * p.x - c.x * p.y));
    }
}

/// A heart about `size` across and high, point down (Quilez's exact heart).
/// @cost 3
/// @handle size span down
public struct Heart : IShape
{
    public Placement placement = Placement();
    public float size;

    public __init(float size) => this.size = size;

    public float local(float2 p)
    {
        // His heart runs from its point at 0 up to about 1.05: centred, y up, in units of size.
        float2 q = float2(abs(p.x), -p.y + 0.525 * size) / size;
        float d;
        if (q.y + q.x > 1.0)
            d = length(q - float2(0.25, 0.75)) - sqrt(2.0) / 4.0;
        else
        {
            float2 a = q - float2(0.0, 1.0);
            float2 b = q - 0.5 * max(q.x + q.y, 0.0);
            d = sqrt(min(dot(a, a), dot(b, b))) * sign(q.x - q.y);
        }
        return d * size;
    }
}

/// A pointed oval standing upright: where two circles of `radius`, their centres `offset` either
/// side of the middle, overlap (a vesica, an eye, a leaf). `offset` below `radius`.
/// @cost 2
/// @handle radius radius offset
/// @handle offset offset right
public struct Vesica : IShape
{
    public Placement placement = Placement();
    public float radius;
    public float offset;

    public __init(float radius, float offset) { this.radius = radius; this.offset = offset; }

    public float local(float2 p)
    {
        float r = radius, d = min(offset, radius * 0.999);
        p = abs(p);
        float b = sqrt(r * r - d * d);
        return ((p.y - b) * d > p.x * b) ? length(p - float2(0.0, b)) : length(p - float2(-d, 0.0)) - r;
    }
}

/// An X `size` wide and high, its arms `thickness` thick with round ends.
/// @cost 2
/// @handle size span right
/// @handle thickness width
public struct Saltire : IShape
{
    public Placement placement = Placement();
    public float size;
    public float thickness;

    public __init(float size, float thickness) { this.size = size; this.thickness = thickness; }

    public float local(float2 p)
    {
        p = abs(p);
        return length(p - min(p.x + p.y, size) * 0.5) - thickness * 0.5;
    }
}

/// A line from `a` to `b` that thickens or thins along the way: `widthA` wide at `a`, `widthB` at
/// `b`, round at both ends (Quilez's uneven capsule). A tadpole, a tapered stroke, a comet.
/// @cost 3
/// @handle a point
/// @handle b point
/// @handle widthA width a
/// @handle widthB width b
public struct TaperedLine : IShape
{
    public Placement placement = Placement();
    public float2 a;
    public float2 b;
    public float widthA;
    public float widthB;

    public __init(float2 a, float2 b, float widthA, float widthB) { this.a = a; this.b = b; this.widthA = widthA; this.widthB = widthB; }

    public float local(float2 p)
    {
        float2 along = b - a;
        float h = max(length(along), 1e-5);
        float2 up = along / h;
        // Into the line's frame: a at the origin, b straight along +y.
        p -= a;
        p = float2(abs(up.y * p.x - up.x * p.y), dot(p, up));
        float r1 = widthA * 0.5, r2 = widthB * 0.5;
        float s = clamp((r1 - r2) / h, -0.9999, 0.9999);
        float c = sqrt(1.0 - s * s);
        float k = dot(p, float2(-s, c));
        if (k < 0.0)
            return length(p) - r1;
        if (k > c * h)
            return length(p - float2(0.0, h)) - r2;
        return dot(p, float2(c, s)) - r1;
    }
}

/// A curve from `a` to `b` pulled towards `control` (a quadratic Bézier), `width` thick with
/// round ends; 0 for a bare curve to draw with stroked or haloed (Quilez's exact distance).
/// @cost 5
/// @handle a point
/// @handle control point
/// @handle b point
/// @handle width width a control b
public struct Arch : IShape
{
    public Placement placement = Placement();
    public float2 a;
    public float2 control;
    public float2 b;
    public float width;

    public __init(float2 a, float2 control, float2 b, float width = 0.0) { this.a = a; this.control = control; this.b = b; this.width = width; }

    public float local(float2 pos)
    {
        float2 A = a, B = control, C = b;
        // A straight one has no curve to solve: nudge its control off the line.
        float2 bend = A - 2.0 * B + C;
        if (dot(bend, bend) < 1e-6)
            B += float2(1e-3, -1e-3);
        float2 ea = B - A;
        float2 eb = A - 2.0 * B + C;
        float2 ec = ea * 2.0;
        float2 ed = A - pos;
        float kk = 1.0 / dot(eb, eb);
        float kx = kk * dot(ea, eb);
        float ky = kk * (2.0 * dot(ea, ea) + dot(ed, eb)) / 3.0;
        float kz = kk * dot(ed, ea);
        float pp = ky - kx * kx;
        float p3 = pp * pp * pp;
        float q = kx * (2.0 * kx * kx - 3.0 * ky) + kz;
        float h = q * q + 4.0 * p3;
        float res;
        if (h >= 0.0)
        {
            h = sqrt(h);
            float2 x = (float2(h, -h) - q) / 2.0;
            float2 uv = sign(x) * pow(abs(x), float2(1.0 / 3.0));
            float t = clamp(uv.x + uv.y - kx, 0.0, 1.0);
            float2 w = ed + (ec + eb * t) * t;
            res = dot(w, w);
        }
        else
        {
            float z = sqrt(-pp);
            float v = acos(clamp(q / (pp * z * 2.0), -1.0, 1.0)) / 3.0;
            float m = cos(v), n = sin(v) * 1.732050808;
            float3 t = clamp(float3(m + m, -n - m, n - m) * z - kx, 0.0, 1.0);
            float2 w1 = ed + (ec + eb * t.x) * t.x;
            float2 w2 = ed + (ec + eb * t.y) * t.y;
            res = min(dot(w1, w1), dot(w2, w2));
        }
        return sqrt(res) - width * 0.5;
    }
}

/// A squircle: between a box and an ellipse, `size` wide and high, `power` 2 an ellipse, 4 the
/// soft square of app icons, higher ever squarer. Its distance is close, not exact.
/// @cost 3
/// @handle size size
/// @handle power ratio up 1 12
public struct Squircle : IShape
{
    public Placement placement = Placement();
    public float2 size;
    public float power;

    public __init(float2 size, float power = 4.0) { this.size = size; this.power = power; }

    public float local(float2 p)
    {
        float2 half = max(size * 0.5, float2(1e-4));
        float2 q = abs(p) / half;
        float n = max(power, 1.0);
        float r = pow(pow(q.x, n) + pow(q.y, n), 1.0 / n);
        // The radial distance in units of the shape, scaled back by the shorter half: close enough near the edge.
        return (r - 1.0) * min(half.x, half.y);
    }
}

/// An egg standing upright: a round bottom `radius` across and a pointed top, `tip` rounding its
/// point (Quilez's egg). The bottom circle's middle is the shape's centre.
/// @cost 3
/// @handle radius radius
/// @handle tip corner
public struct Egg : IShape
{
    public Placement placement = Placement();
    public float radius;
    public float tip;

    public __init(float radius, float tip = 0.0) { this.radius = radius; this.tip = tip; }

    public float local(float2 p)
    {
        const float k = sqrt(3.0);
        p.y = -p.y;
        p.x = abs(p.x);
        float r = radius - tip;
        float d = p.y < 0.0 ? length(p) - r
                : k * (p.x + r) < p.y ? length(float2(p.x, p.y - k * r))
                : length(float2(p.x + r, p.y)) - 2.0 * r;
        return d - tip;
    }
}
