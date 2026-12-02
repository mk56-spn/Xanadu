// xanadu.shape: 2D shapes as values. Make one, place it, then draw it:
//
//     Circle c = Circle(30);
//     c.rotate(time);                  // changes c
//     c.move(float2(40, 0));
//     let petals = Box(float2(28), 10).rotated(time).repeated(8, 160);   // copies, for chains
//     float a = petals.filled() + c.stroked(2);
//
// Names follow one rule across the library: a verb in the imperative (rotate,
// paint) changes the thing it's called on and returns nothing; its past
// participle (rotated, painted, filled) leaves it alone and returns the result.
//
// Everything that draws is centred, then placed: it starts on the quad's
// centre at the pixel being shaded (shading.canvas.centred), the caller moves
// it from there, and an explicit point is only an extra overload for what the
// library can't know (a warped position, a tile's local). New drawing code
// becomes an IShape, as Grid and Checker in xanadu.pattern did. Docs/shaders.md
// has the rule.
//
// Every shape carries its placement: rotate, move, scale and anchor change it
// in place; rotated, moved, scaled and anchored give a changed copy. All of
// them work round the shape's own centre, so their order doesn't matter.
// anchor(anchor.topLeft) and the like move it by a point of the quad (a
// corner, a side, or any fraction of its size). repeated, hollowed, or, and,
// minus and melted build new shapes from it; filled, stroked and haloed draw it,
// from the quad's centre unless given a point (the pixel being shaded, at
// canvas.centred). distance(position) is the signed distance (negative inside).
// measured() works a shape out once into a Measured; shapes and Measured are
// both IMeasurable, so drawing, painting and joins take either.
// Sizes are full widths and heights, in the units of the position (pixels by default),
// so Box(canvas.size) fills the quad. Round shapes take a radius. Most
// distances are Inigo Quilez's (iquilezles.org/articles/distfunctions2d).
module shape;
import xanadu.math;
import xanadu.stage;

/// A box's sides for outlined(), joined with |: side.top | side.left.
public namespace side
{
    public static const uint top = 1;
    public static const uint right = 2;
    public static const uint bottom = 4;
    public static const uint left = 8;
    public static const uint all = 15;
}

/// Points of the quad for anchor(): from the centre, as fractions of its size (y down).
public namespace anchor
{
    public static const float2 centre = float2(0.0, 0.0);
    public static const float2 top = float2(0.0, -0.5);
    public static const float2 bottom = float2(0.0, 0.5);
    public static const float2 left = float2(-0.5, 0.0);
    public static const float2 right = float2(0.5, 0.0);
    public static const float2 topLeft = float2(-0.5, -0.5);
    public static const float2 topRight = float2(0.5, -0.5);
    public static const float2 bottomLeft = float2(-0.5, 0.5);
    public static const float2 bottomRight = float2(0.5, 0.5);
}

/// Plain signed distances (negative inside), for when you build one yourself
/// (in a loop, from a formula) rather than from shapes: the same drawing and
/// joining the shapes have.
///
///     float d = 1e5;
///     for (int b = 0; b < 7; b++) d = sdf.melted(d, ball[b].distance(p), 40);
///     float a = sdf.filled(d) + sdf.haloed(d, 60, 2);
public namespace sdf
{
    /// 1 inside, 0 outside, the edge smoothed over `soft` units.
    public float filled(float d, float soft = 1.0) => 1.0 - smoothstep(-soft * 0.5, soft * 0.5, d);

    /// 1 on a line `width` wide along the edge, 0 elsewhere.
    public float stroked(float d, float width, float soft = 1.0)
    {
        return 1.0 - smoothstep(width * 0.5 - soft * 0.5, width * 0.5 + soft * 0.5, abs(d));
    }

    /// 1 at the edge fading to 0 `reach` units away on both sides, shaped by `falloff` (higher is tighter).
    public float haloed(float d, float reach, float falloff = 1.0) => pow(1.0 - saturate(abs(d) / reach), falloff);

    /// 1 inside, fading to 0 `width` units outside the edge: a soft edge that only grows outwards
    /// (filled fades across the edge instead, half in, half out). smoothstep(width, 0, d).
    public float feathered(float d, float width) => 1.0 - smoothstep(0.0, max(width, 1e-5), d);

    /// A shadow hugging the edge on both sides: 0 at the edge, rising to 1 away from it, 63% of
    /// the way there `reach` units out (1 - e^(-|d|/reach), the shape of fog falloff). Multiply a
    /// colour by it: c.brighten(sdf.shadowed(d, 80)).
    public float shadowed(float d, float reach) => 1.0 - exp(-abs(d) / max(reach, 1e-5));

    /// Contour lines, bands at equal distance from the edge `spacing` units apart, like a map's
    /// height lines: 1 on a line, 1 - `depth` halfway between. Multiply a colour by it:
    /// c.brighten(sdf.contoured(d, 20)).
    public float contoured(float d, float spacing, float depth = 0.4)
    {
        return 1.0 - depth * (0.5 - 0.5 * cos(TAU * d / max(spacing, 1e-5)));
    }

    /// The distance field drawn the way Inigo Quilez draws one: orange outside, blue inside, a
    /// shadow hugging the edge `reach` units deep, contour lines and a white edge, all scaled from
    /// `reach` (his numbers: contours reach × 0.25 apart, the edge line reach × 0.06). The default
    /// suits pixels; in his units (the shorter side 2 across) it is 1/6. For seeing any distance.
    public float4 shown(float d, float reach = 80.0)
    {
        float3 rgb = d > 0.0 ? float3(0.9, 0.6, 0.3) : float3(0.65, 0.85, 1.0);
        rgb *= shadowed(d, reach);
        rgb *= contoured(d, reach * 6.0 * TAU / 150.0);
        float edge = reach * 0.06;
        rgb = lerp(rgb, float3(1.0), stroked(d, edge, edge));
        return float4(rgb, 1.0);
    }

    /// filled with an edge exactly one screen pixel wide, whatever the units: for shapes drawn in
    /// uv, tiles or any space that isn't pixels (the soft width comes from how fast d changes).
    public float antialiased(float d) => filled(d, max(fwidth(d), 1e-6));

    /// A neon glow: `width` / |d|, so it is 1 `width` units from the edge, brighter nearer and
    /// falling slowly away; `falloff` above 1 tightens it. Not held to 1: meant for blend.add or
    /// brighten, where the blown-out middle is the look (shadertoy's 0.02 / abs(d)).
    public float glowed(float d, float width, float falloff = 1.0) => min(pow(width / max(abs(d), 1e-4), falloff), 1e3);

    /// Where only one of the two is (exclusive or).
    public float xor(float a, float b) => max(min(a, b), -max(a, b));

    /// Both together, joined with a 45° bevel `size` across instead of a round (a chamfered union).
    public float bevelled(float a, float b, float size) => min(min(a, b), (a - size + b) * 0.70710678);

    /// Both together, `steps` stair steps filling the join over `size` units (Mercury's hg_sdf opUnionStairs).
    public float stairs(float a, float b, float size, float steps)
    {
        float s = size / max(steps, 1.0);
        float u = b - size;
        return min(min(a, b), 0.5 * (u + a + abs(mod(u - a + s, 2.0 * s) - s)));
    }

    /// A groove `depth` deep and `width` wide cut along where `b`'s edge crosses `a`.
    public float grooved(float a, float b, float width, float depth) => max(a, min(a + depth, width - abs(b)));

    /// A distance cut into bands `width` units wide, 0 and 1 by turns: rings round any shape.
    public float banded(float d, float width) => step(0.5, frac(d / max(width, 1e-5)));

    /// Both together, melted over `blend` units: a smooth min (Quilez's polynomial smin).
    public float melted(float a, float b, float blend)
    {
        float h = saturate(0.5 + 0.5 * (b - a) / max(blend, 1e-5));
        return lerp(b, a, h) - blend * h * (1.0 - h);
    }

    /// Only where both are, the edge rounded over `blend` units: a smooth max.
    public float meltedAnd(float a, float b, float blend) => -melted(-a, -b, blend);

    /// `a` with `b` cut out, the cut rounded over `blend` units.
    public float meltedMinus(float a, float b, float blend) => -melted(-a, b, blend);
}

/// Where a shape sits: moved by offset, turned by angle (radians, clockwise, y
/// down) and sized by scale, each round its own centre.
public struct Placement
{
    public float2 offset = float2(0.0);
    public float angle = 0.0;
    public float scale = 1.0;

    /// A point in the shape's own space, before it was placed.
    public float2 toLocal(float2 position)
    {
        // Undoing the placement: back by the offset, back by the turn, back by the scale.
        return rotate(position - offset, -angle) / scale;
    }

    /// A point in the shape's own space, placed: scaled, turned, then moved (toLocal undone).
    public float2 fromLocal(float2 position) => rotate(position * scale, angle) + offset;
}

/// Anything centred, then placed: shapes, gradients, sprites. Each carries a
/// Placement, and rotate, move, scale and anchor (or their copies rotated,
/// moved, scaled and anchored) work on all of them alike.
public interface IPlaced
{
    /// Where it sits; rotate, move, scale and anchor change it.
    public property Placement placement { get; set; }
}

/// Anything with a signed distance: a shape (measured anywhere) or a Measured (fixed at its point).
/// Drawing (filled, stroked, …) and painting take either; joins between them give a Measured.
public interface IMeasurable
{
    /// Its distance at the pixel being shaded: a shape from the quad's centre, a Measured itself.
    public Measured measured();
    /// Its distance at `position`. A Measured has only its own point and gives itself back.
    public Measured measured(float2 position);
}

/// A shape: a signed distance, centred, then placed. Drawn with filled, stroked, outlined, haloed or c.paint.
/// @fits float
public interface IShape : IPlaced, IMeasurable
{
    /// Signed distance from p in the shape's own space, before its placement: negative inside.
    public float local(float2 p);
}

// ---- Changes: each wraps a shape and is a shape itself ----------------------

/// `count` copies round the centre, each `radius` out and facing outwards.
public struct Repeated<S : IShape> : IShape
{
    public Placement placement = Placement();
    public S shape;
    public float count;
    public float radius;

    public float local(float2 p)
    {
        float slice = TAU / count;
        float angle = mod(atan2(p.y, p.x), slice) - slice * 0.5;
        float2 q = float2(cos(angle), sin(angle)) * length(p);
        return shape.distance(q - float2(radius, 0.0));
    }
}

/// A shell `thickness` wide around the shape's edge.
public struct Hollow<S : IShape> : IShape
{
    public Placement placement = Placement();
    public S shape;
    public float thickness;

    public float local(float2 p) => abs(shape.distance(p)) - thickness;
}

public struct Union<A : IShape, B : IShape> : IShape
{
    public Placement placement = Placement();
    public A a;
    public B b;

    public float local(float2 p) => min(a.distance(p), b.distance(p));
}

public struct Intersection<A : IShape, B : IShape> : IShape
{
    public Placement placement = Placement();
    public A a;
    public B b;

    public float local(float2 p) => max(a.distance(p), b.distance(p));
}

public struct Difference<A : IShape, B : IShape> : IShape
{
    public Placement placement = Placement();
    public A a;
    public B b;

    public float local(float2 p) => max(a.distance(p), -b.distance(p));
}

/// Two shapes melted together over `blend` units.
public struct SmoothUnion<A : IShape, B : IShape> : IShape
{
    public Placement placement = Placement();
    public A a;
    public B b;
    public float blend;

    public float local(float2 p)
    {
        return sdf.melted(a.distance(p), b.distance(p), blend);
    }
}

/// Only where both shapes are, the edge rounded over `blend` units.
public struct SmoothIntersection<A : IShape, B : IShape> : IShape
{
    public Placement placement = Placement();
    public A a;
    public B b;
    public float blend;

    public float local(float2 p) => sdf.meltedAnd(a.distance(p), b.distance(p), blend);
}

/// `a` with `b` cut out of it, the cut rounded over `blend` units.
public struct SmoothDifference<A : IShape, B : IShape> : IShape
{
    public Placement placement = Placement();
    public A a;
    public B b;
    public float blend;

    public float local(float2 p) => sdf.meltedMinus(a.distance(p), b.distance(p), blend);
}

/// Where only one of the two shapes is, not both (exclusive or).
public struct Exclusive<A : IShape, B : IShape> : IShape
{
    public Placement placement = Placement();
    public A a;
    public B b;

    public float local(float2 p) => sdf.xor(a.distance(p), b.distance(p));
}

/// A shape with its edge moved `amount` out (in if negative): sharp corners grow round.
public struct Grown<S : IShape> : IShape
{
    public Placement placement = Placement();
    public S shape;
    public float amount;

    public float local(float2 p) => shape.distance(p) - amount;
}

/// A shape copied over a grid, a copy every `spacing`; `count` (when above 0) keeps that many
/// either side of the middle on each axis (Quilez's limited repetition), else forever.
public struct Tiled<S : IShape> : IShape
{
    public Placement placement = Placement();
    public S shape;
    public float2 spacing;
    public float2 count;

    public float local(float2 p)
    {
        float2 id = round(p / spacing);
        if (count.x > 0.0) id.x = clamp(id.x, -count.x, count.x);
        if (count.y > 0.0) id.y = clamp(id.y, -count.y, count.y);
        return shape.distance(p - spacing * id);
    }
}

/// A shape folded about its centre: the right half copied over the left (`x`), the bottom over the top (`y`).
public struct Mirrored<S : IShape> : IShape
{
    public Placement placement = Placement();
    public S shape;
    public bool x;
    public bool y;

    public float local(float2 p)
    {
        if (x) p.x = abs(p.x);
        if (y) p.y = abs(p.y);
        return shape.distance(p);
    }
}

/// A shape pulled apart from its middle by `amount` on each axis, the gap filled straight
/// (Quilez's elongation): a circle stretched into a capsule, a cross into a longer cross.
public struct Elongated<S : IShape> : IShape
{
    public Placement placement = Placement();
    public S shape;
    public float2 amount;

    public float local(float2 p)
    {
        float2 half = amount * 0.5;
        float2 q = abs(p) - half;
        return shape.distance(sign(p) * max(q, 0.0)) + min(max(q.x, q.y), 0.0);
    }
}

/// A shape twisted round its centre, turning `turns` radians more for every unit out: a swirl.
/// Not an exact distance any more, so keep soft edges modest.
public struct Swirled<S : IShape> : IShape
{
    public Placement placement = Placement();
    public S shape;
    public float turns;

    public float local(float2 p) => shape.distance(rotate(p, -length(p) * turns));
}

// ---- What everything placed can do -------------------------------------------

public extension<P : IPlaced> P
{
    /// Turns it by `angle` radians round its centre, clockwise (y down).
    [mutating] public void rotate(float angle) => placement.angle += angle;

    /// Moves it by `offset`.
    [mutating] public void move(float2 offset) => placement.offset += offset;

    /// Makes it `factor` times bigger round its centre.
    [mutating] public void scale(float factor) => placement.scale *= factor;

    /// Moves it by a point of the quad: anchor.topLeft, anchor.right, … or any fraction of its size from the centre.
    [mutating] public void anchor(float2 place) => placement.offset += place * shading.canvas.size;

    /// A copy turned by `angle` radians round its centre, clockwise (y down).
    /// @handle angle turn
    public P rotated(float angle) { P r = this; r.rotate(angle); return r; }

    /// A copy moved by `offset`.
    /// @handle offset move
    public P moved(float2 offset) { P r = this; r.move(offset); return r; }

    /// A copy `factor` times bigger round its centre.
    /// @handle factor scale
    public P scaled(float factor) { P r = this; r.scale(factor); return r; }

    /// A copy moved by a point of the quad: anchor.topLeft, anchor.right, … or any fraction of its size from the centre.
    public P anchored(float2 place) { P r = this; r.anchor(place); return r; }
}

// The shape probe's side (Slang/ShapeSites.cs). The IDE's compile marks the end of each shape's first run of
// placement steps with `.xanaduShapeSite(n)`; a generated pass turns `probingShapes` on, runs the shade at a grid of
// pixels, and copies what each saw out: two float4 a shape drawn, (site, angle, scale, its distance from the pixel)
// and (offset, where the pixel is on the canvas it was drawn on), which tells a panel (xanadu.steps) from the whole.

/// Whether a shape probe is running the stack's shade now.
/// @hidden
public static bool probingShapes = false;

/// Shapes a probe's pixel has room for, each instance counted.
/// @hidden
public static const uint PROBED_SHAPES = 16;

/// @hidden
public static float4 probedShapes[PROBED_SHAPES * 2];
/// @hidden
public static uint probedShapeCount = 0;

/// Records shape number `site`, placed `at`, `edge` from the probed pixel, when a probe is running.
/// @hidden
public void probeShape(uint site, Placement at, float edge)
{
    if (!probingShapes || probedShapeCount >= PROBED_SHAPES)
        return;
    probedShapes[probedShapeCount * 2] = float4(float(site), at.angle, at.scale, edge);
    probedShapes[probedShapeCount * 2 + 1] = float4(at.offset, shading.canvas.centred);
    probedShapeCount++;
}

// ---- What every shape can do ------------------------------------------------

public extension<S : IShape> S
{
    /// Itself, as shape number `site` of the code placed it: it reports its placement, and its distance from the probed
    /// pixel, to a shape probe here (Slang/ShapeSites.cs), so the shader IDE's handles sit where the GPU put it and a
    /// press picks what was drawn under it.
    /// @hidden
    public S xanaduShapeSite(uint site)
    {
        probeShape(site, placement, distance(shading.canvas.centred));
        return this;
    }

    /// The signed distance from p to its edge, placed: negative inside, positive outside.
    public float distance(float2 position)
    {
        Placement at = placement;
        return local(at.toLocal(position)) * at.scale;
    }

    /// Worked out once at `position`: a Measured that filled, and, paint and the rest reuse.
    public Measured measured(float2 position) => Measured(distance(position), position);

    /// The way out of the shape at `position`: a unit direction across its edge, away from the
    /// inside (the distance's slope, from four reads round the point). What light or a lens bends by.
    /// @cost 4
    public float2 outward(float2 position)
    {
        const float e = 0.5;
        float2 slope = float2(distance(position + float2(e, 0.0)) - distance(position - float2(e, 0.0)),
            distance(position + float2(0.0, e)) - distance(position - float2(0.0, e)));
        float size = length(slope);
        return size > 1e-6 ? slope / size : float2(0.0);
    }

    /// measured at the pixel being shaded, from the quad's centre.
    public Measured measured() => measured(shading.canvas.centred);

    /// `count` copies in a circle, each `radius` out from the centre.
    /// @cost 2
    /// @handle count count
    /// @handle radius ring
    public Repeated<S> repeated(float count, float radius) { Repeated<S> r; r.placement = Placement(); r.shape = this; r.count = count; r.radius = radius; return r; }

    /// Just a shell `thickness` wide round its edge.
    /// @handle thickness reach
    public Hollow<S> hollowed(float thickness) { Hollow<S> r; r.placement = Placement(); r.shape = this; r.thickness = thickness; return r; }

    /// This shape and `other` together.
    public Union<S, T> or<T : IShape>(T other) { Union<S, T> r; r.placement = Placement(); r.a = this; r.b = other; return r; }

    /// Only where this shape and `other` overlap.
    public Intersection<S, T> and<T : IShape>(T other) { Intersection<S, T> r; r.placement = Placement(); r.a = this; r.b = other; return r; }

    /// This shape with `other` cut out of it.
    public Difference<S, T> minus<T : IShape>(T other) { Difference<S, T> r; r.placement = Placement(); r.a = this; r.b = other; return r; }

    /// This shape and `other` melted together over `blend` units.
    /// @cost 1
    /// @handle blend blend
    public SmoothUnion<S, T> melted<T : IShape>(T other, float blend) { SmoothUnion<S, T> r; r.placement = Placement(); r.a = this; r.b = other; r.blend = blend; return r; }

    /// Only where this shape and `other` overlap, the edge rounded over `blend` units.
    /// @cost 1
    /// @handle blend blend
    public SmoothIntersection<S, T> meltedAnd<T : IShape>(T other, float blend) { SmoothIntersection<S, T> r; r.placement = Placement(); r.a = this; r.b = other; r.blend = blend; return r; }

    /// This shape with `other` cut out of it, the cut rounded over `blend` units.
    /// @cost 1
    /// @handle blend blend
    public SmoothDifference<S, T> meltedMinus<T : IShape>(T other, float blend) { SmoothDifference<S, T> r; r.placement = Placement(); r.a = this; r.b = other; r.blend = blend; return r; }

    /// Only where one of this shape and `other` is, not both (exclusive or).
    public Exclusive<S, T> xor<T : IShape>(T other) { Exclusive<S, T> r; r.placement = Placement(); r.a = this; r.b = other; return r; }

    /// Its edge moved `amount` units out (in if negative): sharp corners come out rounded.
    /// @handle amount reach
    public Grown<S> grown(float amount) { Grown<S> r; r.placement = Placement(); r.shape = this; r.amount = amount; return r; }

    /// Its edge moved `amount` units in: corners stay sharp, parts thinner than twice `amount` vanish.
    /// @handle amount reach in
    public Grown<S> shrunk(float amount) => grown(-amount);

    /// Copies over a grid, one every `spacing`, forever.
    /// @cost 1
    /// @handle spacing spacing
    public Tiled<S> tiled(float2 spacing) { Tiled<S> r; r.placement = Placement(); r.shape = this; r.spacing = spacing; r.count = float2(0.0); return r; }

    /// Copies over a grid, one every `spacing`, forever.
    public Tiled<S> tiled(float spacing) => tiled(float2(spacing));

    /// Copies over a grid, one every `spacing`, `count` of them either side of the middle on each axis.
    public Tiled<S> tiled(float2 spacing, float2 count) { Tiled<S> r = tiled(spacing); r.count = max(count, float2(1e-3)); return r; }

    /// Folded about its centre: the right half copied over the left (`x`), the bottom over the top (`y`).
    /// @handle x flag true MIRROR X
    /// @handle y flag false MIRROR Y
    public Mirrored<S> mirrored(bool x = true, bool y = false) { Mirrored<S> r; r.placement = Placement(); r.shape = this; r.x = x; r.y = y; return r; }

    /// Pulled apart from its middle by `amount` on each axis, the gap filled straight.
    /// @handle amount size
    public Elongated<S> elongated(float2 amount) { Elongated<S> r; r.placement = Placement(); r.shape = this; r.amount = amount; return r; }

    /// Twisted round its centre, `turns` radians more for every unit out.
    public Swirled<S> swirled(float turns) { Swirled<S> r; r.placement = Placement(); r.shape = this; r.turns = turns; return r; }

    /// This and a measured shape together, this measured at its point.
    public Measured or(Measured other) => measured(other.at).or(other);

    /// Only where this and a measured shape overlap, this measured at its point.
    public Measured and(Measured other) => measured(other.at).and(other);

    /// This with a measured shape cut out of it, this measured at its point.
    public Measured minus(Measured other) => measured(other.at).minus(other);

    /// This and a measured shape melted together over `blend` units, this measured at its point.
    public Measured melted(Measured other, float blend) => measured(other.at).melted(other, blend);

    /// Only where this and a measured shape overlap, rounded over `blend` units, this measured at its point.
    public Measured meltedAnd(Measured other, float blend) => measured(other.at).meltedAnd(other, blend);

    /// This with a measured shape cut out, the cut rounded over `blend` units, this measured at its point.
    public Measured meltedMinus(Measured other, float blend) => measured(other.at).meltedMinus(other, blend);

    /// 1 inside, 0 outside, the edge smoothed over `soft` units.
    public float filled(float2 position, float soft = 1.0) => sdf.filled(distance(position), soft);

    /// 1 on a line `width` wide along the edge, 0 elsewhere.
    public float stroked(float2 position, float width, float soft = 1.0) => sdf.stroked(distance(position), width, soft);

    /// 1 inside, fading to 0 `width` units outside the edge (filled fades across it instead).
    public float feathered(float2 position, float width) => sdf.feathered(distance(position), width);

    /// 1 at the edge fading to 0 `reach` units away on both sides, shaped by `falloff` (higher is tighter).
    public float haloed(float2 position, float reach, float falloff = 1.0) => sdf.haloed(distance(position), reach, falloff);

    /// 1 on a line `width` wide just inside the edge, 0 elsewhere: the shape keeps its size
    /// (stroked is centred on the edge instead, half outside).
    public float outlined(float2 position, float width, float soft = 1.0) => sdf.stroked(distance(position) + width * 0.5, width, soft);
}

// ---- Measured: a shape worked out once ----------------------------------------

/// A shape already worked out at one point: its distance there, and the point. A shape is a
/// recipe that runs again for every filled, and or paint; measure it once you're done placing
/// it and everything after reuses the number. Copying one never works anything out again.
///
///     let ring = Circle(100).hollowed(10).measured();
///     let dot = Circle(30).moved(float2(100, 0)).measured();
///     c.paint(ring, colours.red);
///     c.paint(dot.and(ring), colours.green);       // a max, nothing measured again
///
/// It can't be moved or drawn somewhere else (a shadow, a trail): keep the shape for that.
public struct Measured : IMeasurable
{
    /// The signed distance at `at`: negative inside.
    public float d;
    /// The point it was measured at; a shape joined to it is measured there too.
    public float2 at;

    public __init(float d, float2 at) { this.d = d; this.at = at; }

    /// Itself: it was measured already.
    public Measured measured() => this;

    /// Itself: it only knows its own point, so `position` is not used. Keep the shape to measure elsewhere.
    public Measured measured(float2 position) => this;

    /// Just a shell round its edge, `thickness` out on each side (as a shape's hollowed).
    public Measured hollowed(float thickness) => Measured(abs(d) - thickness, at);

    /// The edge moved `amount` units out (d - amount): sharp corners come out rounded. One
    /// subtraction on the stored distance; the shape isn't worked out again.
    public Measured grown(float amount) => Measured(d - amount, at);

    /// The edge moved `amount` units in (d + amount): corners stay sharp, parts thinner than
    /// twice `amount` vanish. One addition on the stored distance.
    public Measured shrunk(float amount) => Measured(d + amount, at);

    /// This and `other` together; a shape is measured at the same point.
    public Measured or<T : IMeasurable>(T other) => Measured(min(d, other.measured(at).d), at);

    /// Only where this and `other` overlap; a shape is measured at the same point.
    public Measured and<T : IMeasurable>(T other) => Measured(max(d, other.measured(at).d), at);

    /// This with `other` cut out of it; a shape is measured at the same point.
    public Measured minus<T : IMeasurable>(T other) => Measured(max(d, -other.measured(at).d), at);

    /// This and `other` melted together over `blend` units; a shape is measured at the same point.
    public Measured melted<T : IMeasurable>(T other, float blend) => Measured(sdf.melted(d, other.measured(at).d, blend), at);

    /// Only where this and `other` overlap, the edge rounded over `blend` units; a shape is measured at the same point.
    public Measured meltedAnd<T : IMeasurable>(T other, float blend) => Measured(sdf.meltedAnd(d, other.measured(at).d, blend), at);

    /// This with `other` cut out of it, the cut rounded over `blend` units; a shape is measured at the same point.
    public Measured meltedMinus<T : IMeasurable>(T other, float blend) => Measured(sdf.meltedMinus(d, other.measured(at).d, blend), at);
}

// ---- What everything measurable can do ----------------------------------------

/// Drawing, once for shapes and Measured alike: a shape is measured at the pixel being shaded,
/// from the quad's centre (its overloads taking a position draw elsewhere); a Measured uses its number.
public extension<M : IMeasurable> M
{
    /// The signed distance: negative inside.
    public float distance() => measured().d;

    /// 1 inside, 0 outside, the edge smoothed over `soft` units.
    /// @handle soft soft
    public float filled(float soft = 1.0) => sdf.filled(measured().d, soft);

    /// 1 on a line `width` wide along the edge, 0 elsewhere.
    /// @handle width width
    /// @handle soft soft
    public float stroked(float width, float soft = 1.0) => sdf.stroked(measured().d, width, soft);

    /// 1 on a line `width` wide just inside the edge, 0 elsewhere: the shape keeps its size
    /// (stroked is centred on the edge instead, half outside).
    /// @handle width width
    /// @handle soft soft
    public float outlined(float width, float soft = 1.0) => sdf.stroked(measured().d + width * 0.5, width, soft);

    /// 1 inside, fading to 0 `width` units outside the edge (filled fades across it instead).
    /// @handle width reach
    public float feathered(float width) => sdf.feathered(measured().d, width);

    /// 1 at the edge fading to 0 `reach` units away on both sides, shaped by `falloff` (higher is tighter).
    /// @handle reach reach
    public float haloed(float reach, float falloff = 1.0) => sdf.haloed(measured().d, reach, falloff);

    /// A shadow hugging the edge on both sides, 63% back to 1 `reach` units out; multiply a colour by it.
    /// @handle reach reach
    public float shadowed(float reach) => sdf.shadowed(measured().d, reach);

    /// Contour lines `spacing` units apart: 1 on a line, 1 - `depth` between; multiply a colour by it.
    public float contoured(float spacing, float depth = 0.4) => sdf.contoured(measured().d, spacing, depth);

    /// filled with an edge exactly one screen pixel wide, whatever the units.
    public float antialiased() => sdf.antialiased(measured().d);

    /// A neon glow, 1 `width` units from the edge and brighter nearer; not held to 1 (for blend.add).
    /// @handle width reach
    public float glowed(float width, float falloff = 1.0) => sdf.glowed(measured().d, width, falloff);

    /// The field drawn the way Inigo Quilez draws one, scaled from `reach`: for seeing a distance.
    public float4 shown(float reach = 80.0) => sdf.shown(measured().d, reach);
}
