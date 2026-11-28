// xanadu.surfaces: 3D surfaces as values. A surface says where each uv (0..1 across and down) sits
// in its own space; it is placed like anything 3D (move, turn, scale) and a mesh generator builds it
// into a pool (pool.grid, xanadu.mesh). Lathes, extrusions, strokes and tubes take a curve
// (xanadu.curve); Relief raises a 2D shape; Lumpy, Waving, Twisted, Bent and Tapered reshape any surface.
module surfaces;
import xanadu.math;
import xanadu.stage;
import xanadu.colour;
import xanadu.curve;
import xanadu.noise;
import xanadu.shape;
import xanadu.space;

/// What the surfaces build with.
namespace surfaces
{
    /// x to the power e keeping its sign: a superquadric's bend.
    /// @hidden
    public float signedPower(float x, float e) { return sign(x) * pow(abs(x), e); }

    /// The four cubic Bernstein weights at t: how much each of a Bézier's points pulls.
    /// @hidden
    public float4 bernstein(float t)
    {
        float u = 1.0 - t;
        return float4(u * u * u, 3.0 * u * u * t, 3.0 * u * t * t, t * t * t);
    }

    /// Side and up directions (unit, square to it) for a curve heading along `tangent`, for
    /// building round or across it. Up leans towards the screen's up.
    /// @hidden
    public void frameAt(float3 tangent, out float3 side, out float3 up)
    {
        float3 along = normalize(tangent + float3(1e-6, 0.0, 0.0));
        float3 reference = abs(along.y) > 0.95 ? float3(0.0, 0.0, -1.0) : float3(0.0, -1.0, 0.0);
        side = normalize(cross(along, reference));
        up = cross(side, along);
    }
}

// ---- Surfaces ---------------------------------------------------------------------

/// A surface: where each uv (0..1 across the quad's grid) sits in its own space, then placed.
/// From outside, u should run left to right and v top to bottom, so its normal points out.
public interface ISurface : IPlaced3
{
    /// Where uv sits, in the surface's own space, before its placement.
    public float3 local(float2 uv);
}

/// A flat card `size` wide and high facing the camera: flip it, tilt it, wave it.
public struct Sheet : ISurface
{
    public Placement3 placement3 = Placement3();
    public float2 size;

    public __init(float2 size) { this.size = size; }

    public float3 local(float2 uv) { return float3((uv - 0.5) * size, 0.0); }
}

/// A flat round disc `radius` across, lying flat and facing up: u goes round it, v from its rim
/// (0) in to its middle (1), so a hole of `hole` (0..1 of the radius) makes a washer. A cap for
/// a cylinder, a record, a floor.
public struct Disc : ISurface
{
    public Placement3 placement3 = Placement3();
    public float radius;
    public float hole = 0.0;

    public __init(float radius, float hole = 0.0) { this.radius = radius; this.hole = hole; }

    public float3 local(float2 uv)
    {
        float a = (uv.x - 0.5) * TAU;
        float r = radius * lerp(1.0, hole, uv.y);
        return float3(sin(a) * r, 0.0, -cos(a) * r);
    }
}

/// A ball `radius` round: u goes round it (its seam at the back), v from the top pole to the bottom.
public struct Sphere : ISurface
{
    public Placement3 placement3 = Placement3();
    public float radius;

    public __init(float radius) { this.radius = radius; }

    public float3 local(float2 uv)
    {
        float a = (uv.x - 0.5) * TAU;
        float b = uv.y * PI;
        float ring = sin(b) * radius;
        return float3(sin(a) * ring, -cos(b) * radius, -cos(a) * ring);
    }
}

/// A ring doughnut lying flat: `radius` from its middle to the middle of the tube, the tube
/// `thickness` round. u goes round the ring, v round the tube from its top.
public struct Torus : ISurface
{
    public Placement3 placement3 = Placement3();
    public float radius;
    public float thickness;

    public __init(float radius, float thickness) { this.radius = radius; this.thickness = thickness; }

    public float3 local(float2 uv)
    {
        float a = (uv.x - 0.5) * TAU;
        float b = uv.y * TAU;
        float3 outward = float3(sin(a), 0.0, -cos(a));
        return outward * (radius + sin(b) * thickness) + float3(0.0, -cos(b) * thickness, 0.0);
    }
}

/// An open tube standing up, `radius` round and `height` tall; `top` and `bottom` scale its two
/// ends (a cone is top 0, a drum is both 1).
public struct Cylinder : ISurface
{
    public Placement3 placement3 = Placement3();
    public float radius;
    public float height;
    public float top = 1.0;
    public float bottom = 1.0;

    public __init(float radius, float height, float top = 1.0, float bottom = 1.0)
    {
        this.radius = radius; this.height = height; this.top = top; this.bottom = bottom;
    }

    public float3 local(float2 uv)
    {
        float a = (uv.x - 0.5) * TAU;
        float r = radius * lerp(top, bottom, uv.y);
        return float3(sin(a) * r, (uv.y - 0.5) * height, -cos(a) * r);
    }
}

/// A 2D curve spun round the upright axis, like wood on a lathe: the curve's x is the distance
/// out from the axis and its y the height (down), from its start (v = 0) to its end (v = 1).
/// Vases, bells, goblets, spinning tops. Made by profile.lathed().
public struct Lathe<C : ICurve2> : ISurface
{
    public Placement3 placement3 = Placement3();
    public C profile;

    public float3 local(float2 uv)
    {
        float a = (uv.x - 0.5) * TAU;
        float2 at = profile.at(uv.y);
        return float3(sin(a) * at.x, at.y, -cos(a) * at.x);
    }
}

/// A 2D curve stood up as a wall `depth` deep, running into the screen: a ribbon of a fence, a
/// track's barrier, a letter's side. u along the curve, v through the depth. Made by path.extruded(depth).
public struct Extrusion<C : ICurve2> : ISurface
{
    public Placement3 placement3 = Placement3();
    public C path;
    public float depth;

    public float3 local(float2 uv) { return float3(path.at(uv.x), (uv.y - 0.5) * depth); }
}

/// A 2D curve drawn as a flat strip `width` wide, lying in the plane (z = 0): a brush stroke,
/// a road, a vine. u along the curve, v across it; `taper` scales its width at the end (0 a
/// point). For mesh.flat, the 2D door. Made by path.stroked(width).
public struct Stroke<C : ICurve2> : ISurface
{
    public Placement3 placement3 = Placement3();
    public C path;
    public float width;
    public float taper = 1.0;

    public float3 local(float2 uv)
    {
        float2 along = normalize(path.tangent(uv.x) + float2(1e-6, 0.0));
        float2 side = float2(-along.y, along.x);
        return float3(path.at(uv.x) + side * (uv.y - 0.5) * width * lerp(1.0, taper, uv.x), 0.0);
    }
}

/// A flat sheet `size` wide and high with a 2D shape raised out of it `height` px towards the
/// camera, its sides sloping over `bevel` px: any library shape made solid, an embossed badge, a
/// logo, a button. Made by shape.relief(size, height, bevel). The grid's cells set how crisp
/// its edge is.
public struct Relief<S : IShape> : ISurface
{
    public Placement3 placement3 = Placement3();
    public S shape;
    public float2 size;
    public float height;
    public float bevel;

    public float3 local(float2 uv)
    {
        float2 p = (uv - 0.5) * size;
        float up = smoothstep(bevel * 0.5, -bevel * 0.5, shape.distance(p));
        return float3(p, -up * height);
    }
}

/// What every 2D curve gives in 3D.
public extension<C : ICurve2> C
{
    /// Spun round the upright axis: x out from it, y down it.
    public Lathe<C> lathed() { Lathe<C> l; l.placement3 = Placement3(); l.profile = this; return l; }

    /// Stood up as a wall `depth` deep into the screen.
    public Extrusion<C> extruded(float depth) { Extrusion<C> e; e.placement3 = Placement3(); e.path = this; e.depth = depth; return e; }

    /// Drawn as a flat strip `width` wide along it, `taper` times as wide at its end.
    public Stroke<C> stroked(float width, float taper = 1.0)
    {
        Stroke<C> s; s.placement3 = Placement3(); s.path = this; s.width = width; s.taper = taper; return s;
    }
}

/// What every 2D shape gives in 3D.
public extension<S : IShape> S
{
    /// Raised `height` px out of a sheet `size` wide and high, its sides sloping over `bevel` px.
    public Relief<S> relief(float2 size, float height, float bevel = 12.0)
    {
        Relief<S> r; r.placement3 = Placement3(); r.shape = this; r.size = size; r.height = height; r.bevel = bevel; return r;
    }
}

/// A flat strip `width` wide along a curve (a Bézier, a spline, a helix), `twist` turns of it
/// round the curve from start to end. u runs along the curve, v across it. Made by spine.ribbon(…).
public struct Ribbon<C : ICurve3> : ISurface
{
    public Placement3 placement3 = Placement3();
    public C spine;
    public float width;
    public float twist;

    public float3 local(float2 uv)
    {
        float3 side, up;
        surfaces.frameAt(spine.tangent(uv.x), side, up);
        float a = twist * TAU * uv.x;
        float3 across = side * cos(a) + up * sin(a);
        return spine.at(uv.x) + across * (uv.y - 0.5) * width;
    }
}

/// A round tube `radius` thick along a curve: a pipe, a worm, a cable, a spring. u runs along the
/// curve, v round the tube; `taper` scales the far end's radius. Made by spine.tube(…).
public struct Tube<C : ICurve3> : ISurface
{
    public Placement3 placement3 = Placement3();
    public C spine;
    public float radius;
    public float taper;

    public float3 local(float2 uv)
    {
        float3 side, up;
        surfaces.frameAt(spine.tangent(uv.x), side, up);
        float b = uv.y * TAU;
        float r = radius * lerp(1.0, taper, uv.x);
        return spine.at(uv.x) + (up * cos(b) + side * sin(b)) * r;
    }
}

/// What every curve gives: a tube or a ribbon along it.
public extension<C : ICurve3> C
{
    /// A round tube `radius` thick along it, the far end `taper` times as thick.
    public Tube<C> tube(float radius, float taper = 1.0)
    {
        Tube<C> t; t.placement3 = Placement3(); t.spine = this; t.radius = radius; t.taper = taper; return t;
    }

    /// A flat strip `width` wide along it, `twist` turns round it from start to end.
    public Ribbon<C> ribbon(float width, float twist = 0.0)
    {
        Ribbon<C> r; r.placement3 = Placement3(); r.spine = this; r.width = width; r.twist = twist; return r;
    }
}

/// A Möbius strip lying flat: a band `width` wide round a ring `radius` round that turns over
/// `turns` times on its way (0.5, the classic, has one side and one edge; 1.5 knots it further).
/// u goes round the ring, v across the band. One-sided: `lit` lights both sides, and depth
/// sorts where it passes behind itself.
public struct Mobius : ISurface
{
    public Placement3 placement3 = Placement3();
    public float radius;
    public float width;
    public float turns;

    public __init(float radius, float width, float turns = 0.5) { this.radius = radius; this.width = width; this.turns = turns; }

    public float3 local(float2 uv)
    {
        float a = (uv.x - 0.5) * TAU;
        float t = a * turns;
        float s = (uv.y - 0.5) * width;
        float3 outward = float3(sin(a), 0.0, -cos(a));
        return outward * (radius + s * cos(t)) + float3(0.0, -s * sin(t), 0.0);
    }
}

/// A Klein bottle in the figure-8 way (it passes through itself: a true one needs four
/// dimensions): a figure-8 tube `thickness` across, swept round a ring `radius` round and
/// half-turned on the way, so it meets itself inside out. u goes round the ring, v round the 8.
/// One-sided like the Möbius strip: light both sides and let depth sort it.
public struct Klein : ISurface
{
    public Placement3 placement3 = Placement3();
    public float radius;
    public float thickness;

    public __init(float radius, float thickness) { this.radius = radius; this.thickness = thickness; }

    public float3 local(float2 uv)
    {
        float a = (uv.x - 0.5) * TAU;
        float b = uv.y * TAU;
        float h = a * 0.5;
        float across = cos(h) * sin(b) - sin(h) * sin(2.0 * b);
        float up = sin(h) * sin(b) + cos(h) * sin(2.0 * b);
        float3 outward = float3(sin(a), 0.0, -cos(a));
        return outward * (radius + thickness * across) - float3(0.0, thickness * up, 0.0);
    }
}

/// A seashell: a tube coiling `turns` times down a cone `height` tall, swelling from nothing at
/// its tip to `radius` at its mouth, each whorl lying over the last (`overlap` 0 just touching,
/// 1 tucked well in). u runs from the tip to the mouth, v round the tube. Its whorls hide each
/// other, which depth sorts.
public struct Shell : ISurface
{
    public Placement3 placement3 = Placement3();
    public float radius;
    public float height;
    public float turns;
    public float overlap;

    public __init(float radius, float height, float turns = 4.0, float overlap = 0.4)
    {
        this.radius = radius; this.height = height; this.turns = turns; this.overlap = overlap;
    }

    public float3 local(float2 uv)
    {
        float a = uv.x * turns * TAU;
        // Grows the same share each turn, as a shell does (a logarithmic spiral).
        float grown = exp((uv.x - 1.0) * turns * 0.9);
        float tube = radius * grown * (0.55 + 0.25 * overlap);
        float out = radius * grown;
        float down = (grown - 0.5) * height;
        float b = uv.y * TAU;
        float3 outward = float3(sin(a), 0.0, -cos(a));
        return outward * (out + cos(b) * tube) + float3(0.0, down - sin(b) * tube, 0.0);
    }
}

/// A pill standing up: a cylinder `radius` round and `length` long between two half balls. u goes
/// round it, v from the top pole to the bottom, spaced evenly along its outline so the caps get
/// their share of the grid.
public struct Capsule : ISurface
{
    public Placement3 placement3 = Placement3();
    public float radius;
    public float length;

    public __init(float radius, float length) { this.radius = radius; this.length = length; }

    public float3 local(float2 uv)
    {
        float a = (uv.x - 0.5) * TAU;
        float cap = PI * 0.5 * radius;
        float s = uv.y * (2.0 * cap + length);
        float ring, y;
        if (s < cap)
        {
            float b = s / radius;
            ring = sin(b) * radius;
            y = -length * 0.5 - cos(b) * radius;
        }
        else if (s < cap + length)
        {
            ring = radius;
            y = s - cap - length * 0.5;
        }
        else
        {
            float b = (s - cap - length) / radius;
            ring = cos(b) * radius;
            y = length * 0.5 + sin(b) * radius;
        }
        return float3(sin(a) * ring, y, -cos(a) * ring);
    }
}

/// A ball squared off or pinched by two exponents (Barr's superquadric): `roundness` 1 is a
/// sphere, towards 0 a cube with rounded edges, 2 an octahedron, above 2 a star. `around` does
/// the same round the waist only (1 round, small square, 2 diamond).
public struct Superquadric : ISurface
{
    public Placement3 placement3 = Placement3();
    public float radius;
    public float roundness;
    public float around;

    public __init(float radius, float roundness = 0.3, float around = 0.3) { this.radius = radius; this.roundness = roundness; this.around = around; }

    public float3 local(float2 uv)
    {
        float a = (uv.x - 0.5) * TAU;
        float b = uv.y * PI;
        float ring = surfaces.signedPower(sin(b), roundness);
        return radius * float3(ring * surfaces.signedPower(sin(a), around), -surfaces.signedPower(cos(b), roundness), -ring * surfaces.signedPower(cos(a), around));
    }
}

/// A bicubic Bézier patch: a sheet `size` wide and high bent by a 4 × 4 grid of control points,
/// as car bodies and the Utah teapot are made. It starts flat; raise(column, row, offset) pulls
/// one control point (0..3 each, from the top left).
///
///     Patch hill = Patch(float2(300)).raised(1, 1, float3(0, 0, -120)).raised(2, 2, float3(0, 0, 80));
public struct Patch : ISurface
{
    public Placement3 placement3 = Placement3();
    public float3 points[16];

    public __init(float2 size)
    {
        for (int j = 0; j < 4; j++)
            for (int i = 0; i < 4; i++)
                points[j * 4 + i] = float3((float2(i, j) / 3.0 - 0.5) * size, 0.0);
    }

    /// Pulls control point (`column`, `row`) by `offset`.
    [mutating] public void raise(int column, int row, float3 offset) { points[clamp(row, 0, 3) * 4 + clamp(column, 0, 3)] += offset; }

    /// A copy with control point (`column`, `row`) pulled by `offset`.
    public Patch raised(int column, int row, float3 offset) { Patch r = this; r.raise(column, row, offset); return r; }

    public float3 local(float2 uv)
    {
        float4 bu = surfaces.bernstein(uv.x), bv = surfaces.bernstein(uv.y);
        float3 p = float3(0.0);
        for (int j = 0; j < 4; j++)
            for (int i = 0; i < 4; i++)
                p += points[j * 4 + i] * bu[i] * bv[j];
        return p;
    }
}

/// One surface turning into another: each uv slides from where `a` puts it to where `b` does by
/// `amount` (0 all `a`, 1 all `b`). A sheet folding into a ball on the beat. Made by a.morphed(b, t).
public struct Morph<A : ISurface, B : ISurface> : ISurface
{
    public Placement3 placement3 = Placement3();
    public A a;
    public B b;
    public float amount;

    public float3 local(float2 uv) { return lerp(a.at(uv), b.at(uv), amount); }
}

/// Rolling ground `size` wide and deep lying flat, hills up to `height` from fractal noise
/// `feature` px across; `travel` scrolls it towards the camera (pass time × a speed). v = 0 is
/// the far edge.
public struct Terrain : ISurface
{
    public Placement3 placement3 = Placement3();
    public float2 size;
    public float height;
    public float feature = 200.0;
    public float travel = 0.0;

    public __init(float2 size, float height, float feature = 200.0, float travel = 0.0)
    {
        this.size = size; this.height = height; this.feature = feature; this.travel = travel;
    }

    /// How high the ground is (0..1 of `height`) at a point on it.
    public float heightAt(float2 xz) { return noise.fbm(float2(xz.x, xz.y + travel) / max(feature, 1e-3), 4); }

    public float3 local(float2 uv)
    {
        float2 xz = float2((uv.x - 0.5) * size.x, (0.5 - uv.y) * size.y);
        return float3(xz.x, -heightAt(xz) * height, xz.y);
    }
}

/// Open water `size` wide and deep lying flat, made of six Gerstner waves (the trochoid waves
/// games use: points move in circles, so crests sharpen and troughs flatten). `height` is the
/// biggest wave's height, `wavelength` its length, `choppiness` 0..1 how sharp the crests get,
/// `wind` the direction in radians (0 rolling towards the camera). Moves with time.
public struct Ocean : ISurface
{
    public Placement3 placement3 = Placement3();
    public float2 size;
    public float height;
    public float wavelength = 260.0;
    public float choppiness = 0.6;
    public float wind = 0.0;

    public __init(float2 size, float height, float wavelength = 260.0, float choppiness = 0.6, float wind = 0.0)
    {
        this.size = size; this.height = height; this.wavelength = wavelength; this.choppiness = choppiness; this.wind = wind;
    }

    /// The water's surface point for a point `xz` on the still water, at `time`.
    public float3 displaced(float2 xz)
    {
        float3 p = float3(xz.x, 0.0, xz.y);
        for (int k = 0; k < 6; k++)
        {
            // Each wave a little shorter, lower and turned away from the wind.
            float scale = pow(0.62, float(k));
            float len = wavelength * scale;
            float amplitude = height * 0.5 * scale;
            float a = wind + (random(float2(k, 3.1)) - 0.5) * 1.6;
            float2 d = float2(sin(a), -cos(a));
            float kk = TAU / max(len, 1e-3);
            // Deep-water waves: speed grows with length (ω = √(g·k), g in pixels).
            float f = kk * dot(d, xz) - sqrt(2400.0 * kk) * time + random(float2(k, 9.7)) * TAU;
            float q = choppiness / max(kk * amplitude * 6.0, 1e-3);
            p.xz += q * amplitude * d * cos(f);
            p.y -= amplitude * sin(f);
        }
        return p;
    }

    public float3 local(float2 uv) { return displaced(float2((uv.x - 0.5) * size.x, (0.5 - uv.y) * size.y)); }

    /// How much of the surface at uv is crest (0..1): white water where the waves peak.
    public float crestAt(float2 uv) { return saturate(-local(uv).y / max(height, 1e-3) * 1.2 - 0.25); }
}

/// A surface pushed out along its normal by `amount` × a noise read at its uv: a lumpy rock, a
/// throbbing blob. `phase` makes the noise boil (pass time).
public struct Lumpy<S : ISurface> : ISurface
{
    public Placement3 placement3 = Placement3();
    public S surface;
    public float amount;
    public float feature;
    public float phase;

    public float3 local(float2 uv)
    {
        float3 p = surface.at(uv);
        float3 n = surface.normalAt(uv);
        // The noise read on the surface itself, so it has no seam where uv wraps.
        float k = noise.simplex(p / max(feature, 1e-3) + float3(0.0, 0.0, phase)) * 2.0 - 1.0;
        return p + n * k * amount;
    }
}

/// A surface rippling: pushed along its normal by a wave travelling across u.
public struct Waving<S : ISurface> : ISurface
{
    public Placement3 placement3 = Placement3();
    public S surface;
    public float amount;
    public float waves;
    public float phase;

    public float3 local(float2 uv)
    {
        return surface.at(uv) + surface.normalAt(uv) * sin((uv.x * waves - phase) * TAU) * amount;
    }
}

/// A surface wrung round its upright axis: turned by `angle` radians for every `span` px down
/// (Barr's twist). A twisted column, a wrung cloth, a drill bit from a box.
public struct Twisted<S : ISurface> : ISurface
{
    public Placement3 placement3 = Placement3();
    public S surface;
    public float angle;
    public float span;

    public float3 local(float2 uv)
    {
        float3 p = surface.at(uv);
        float a = p.y / max(span, 1e-3) * angle;
        return float3(p.x * cos(a) - p.z * sin(a), p.y, p.x * sin(a) + p.z * cos(a));
    }
}

/// A surface bent round an axis into the screen: its left-to-right line rolled onto an arc
/// that turns `angle` radians across `span` px (Barr's bend), curling up (positive) or down.
/// A plank into a hoop, a bar into a horseshoe.
public struct Bent<S : ISurface> : ISurface
{
    public Placement3 placement3 = Placement3();
    public S surface;
    public float angle;
    public float span;

    public float3 local(float2 uv)
    {
        float3 p = surface.at(uv);
        float k = angle / max(span, 1e-3);                  // radians per px along x
        if (abs(k) < 1e-6)
            return p;
        // The arc's centre sits r above (y up is negative), so positive bends lift the ends;
        // a point lower down (larger y) is further from it.
        float r = 1.0 / k;
        float a = p.x * k;
        float d = r + p.y;
        return float3(sin(a) * d, cos(a) * d - r, p.z);
    }
}

/// A surface thinned or swelled along its upright axis (Barr's taper): its width scaled from
/// `top` at y = -span/2 to `bottom` at y = span/2. A tower, a vase from a cylinder, a spike.
public struct Tapered<S : ISurface> : ISurface
{
    public Placement3 placement3 = Placement3();
    public S surface;
    public float top;
    public float bottom;
    public float span;

    public float3 local(float2 uv)
    {
        float3 p = surface.at(uv);
        float k = lerp(top, bottom, saturate(p.y / max(span, 1e-3) + 0.5));
        return float3(p.x * k, p.y, p.z * k);
    }
}

// ---- What every surface can do ---------------------------------------------------------

public extension<S : ISurface> S
{
    /// Where uv sits in the world, placed.
    public float3 at(float2 uv) { return placement3.toWorld(local(uv)); }

    /// Which way the surface faces at uv, in the world: out of its front (the side whose uv
    /// reads left to right, top to bottom). From two nearby points, so any surface has one.
    public float3 normalAt(float2 uv)
    {
        const float e = 1e-3;
        float3 du = at(uv + float2(e, 0.0)) - at(uv - float2(e, 0.0));
        float3 dv = at(uv + float2(0.0, e)) - at(uv - float2(0.0, e));
        float3 n = cross(dv, du);
        float l = length(n);
        return l > 1e-9 ? n / l : float3(0.0, 0.0, -1.0);
    }

    /// Where uv sits and which way it faces.
    public SurfacePoint pointAt(float2 uv)
    {
        SurfacePoint s;
        s.position = at(uv);
        s.normal = normalAt(uv);
        return s;
    }

    /// `base` lit at uv as a studio would: a key light from the upper left, a fill, a sheen and a
    /// rim, seen through `camera`. Two-sided: the back of a sheet is lit as its front.
    public colour lit(float2 uv, Camera camera, colour base, float shininess = 40.0)
    {
        return lights.studio(pointAt(uv), camera.eye, base, shininess);
    }

    /// Pushed out along its normal by up to `amount` px of noise `feature` px across, boiling with `phase`.
    public Lumpy<S> lumpy(float amount, float feature = 80.0, float phase = 0.0)
    {
        Lumpy<S> r; r.placement3 = Placement3(); r.surface = this; r.amount = amount; r.feature = feature; r.phase = phase; return r;
    }

    /// Turning into `other` by `amount` (0 this, 1 the other): each uv slides between the two.
    public Morph<S, T> morphed<T : ISurface>(T other, float amount)
    {
        Morph<S, T> r; r.placement3 = Placement3(); r.a = this; r.b = other; r.amount = amount; return r;
    }

    /// Wrung round its upright axis: turned `angle` radians for every `span` px down.
    public Twisted<S> twisted(float angle, float span = 100.0)
    {
        Twisted<S> r; r.placement3 = Placement3(); r.surface = this; r.angle = angle; r.span = span; return r;
    }

    /// Bent round an axis into the screen: its left-to-right line rolled onto an arc turning
    /// `angle` radians across `span` px (2π across its width rolls it into a hoop).
    public Bent<S> bent(float angle, float span)
    {
        Bent<S> r; r.placement3 = Placement3(); r.surface = this; r.angle = angle; r.span = span; return r;
    }

    /// Thinned or swelled from `top` (its width's scale at y = -span/2) to `bottom` (at span/2).
    public Tapered<S> tapered(float top, float bottom, float span)
    {
        Tapered<S> r; r.placement3 = Placement3(); r.surface = this; r.top = top; r.bottom = bottom; r.span = span; return r;
    }

    /// Rippling: `waves` waves across u, `amount` px high, moving with `phase` (pass time).
    public Waving<S> waving(float amount, float waves = 3.0, float phase = 0.0)
    {
        Waving<S> r; r.placement3 = Placement3(); r.surface = this; r.amount = amount; r.waves = waves; r.phase = phase; return r;
    }
}
