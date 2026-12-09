// The general purpose shape: one shape picked from a list, filled, outlined,
// with a blurred copy underneath (a drop shadow, or a glow with no offset and a
// bright colour). Draw it on a quad with room for the outline and the shadow.
// Sizes are item units, made screen pixels with `unit`.
//
// shape picks the shape (by name in the editor); params mean different things per shape
// (unused ones are ignored). Width and height come from size.
//   0 circle      x: -
//   1 box         x: corner radius
//   2 ellipse     x: -
//   3 triangle    x: -
//   4 polygon     x: sides
//   5 star        x: points   y: sharpness (0..1)
//   6 rhombus     x: -
//   7 cross       x: arm thickness (0..1 of its span)   y: corner radius
//   8 heart       x: -
//   9 ring        x: thickness   y: gap (0..1, open at the bottom)
//  10 moon        x: bite (0..1)   y: bite offset (0..1)
//  11 squircle    x: power (2 = ellipse, higher = squarer)
//  12 egg         x: tip (0..1)
//  13 pie         x: opening (0..1 of a turn)
//  14 trapezoid   x: top width (0..1 of the bottom)
//  15 vesica      x: thinness (0..1)
import xanadu;

// Which shape: picked by name in the editor.
[Options("circle|box|ellipse|triangle|polygon|star|rhombus|cross|heart|ring|moon|squircle|egg|pie|trapezoid|vesica")]
[Default(1)] uniform float shape;
// Width and height (item units).
[Default(160, 110)] uniform float2 size;
// The shape's own numbers (see the list at the top).
[Default(24, 0.6, 0, 0)] uniform float4 params;
// Turned by this many degrees, clockwise.
[Default(0)] uniform float turn;
// Grows (above 0) or shrinks the shape by this much (item units); rounds sharp corners as it grows.
[Default(0)] uniform float grow;
// The fill's colour; alpha 0 for an outline only.
[Default(0.35, 0.6, 1, 1)] uniform colour fill;
[Default(1, 1, 1, 1)] uniform colour outline;
// The outline's width (item units, 0 for none) and where it sits: 0 inside the edge, 0.5 on it, 1 outside.
[Default(6, 0.5)] uniform float2 outlineWidth;
// The blurred copy's colour: dark for a shadow, bright for a glow.
[Default(0, 0, 0, 0.55)] uniform colour shadow;
// The blurred copy's offset (item units, y down).
[Default(10, 14)] uniform float2 shadowOffset;
// How far the blurred copy blurs (item units) and how much it grows first.
[Default(18, 0)] uniform float2 shadowBlur;

/// The picked shape, turned and grown, measured at `at` (pixels from the quad's middle).
float distanceAt(float2 at)
{
    float2 box = max(size * unit, float2(1e-3));
    float4 k = params;
    float half = min(box.x, box.y) * 0.5;
    float angle = radians(turn);
    float grown = grow * unit;
    switch (int(round(shape)))
    {
    case 1: return Box(box, clamp(k.x * unit, 0, half)).rotated(angle).grown(grown).distance(at);
    case 2: return Ellipse(box * 0.5).rotated(angle).grown(grown).distance(at);
    case 3: return Triangle(half).rotated(angle).grown(grown).distance(at);
    case 4: return Polygon(max(3, round(k.x)), half).rotated(angle).grown(grown).distance(at);
    case 5: return Star(max(3, round(k.x)), half, saturate(k.y)).rotated(angle).grown(grown).distance(at);
    case 6: return Rhombus(box).rotated(angle).grown(grown).distance(at);
    case 7: return Cross(float2(half * 2, half * 2 * max(saturate(k.x), 0.05)), max(k.y * unit, 0)).rotated(angle).grown(grown).distance(at);
    case 8: return Heart(min(box.x, box.y)).rotated(angle).grown(grown).distance(at);
    case 9: return Arc(half - max(k.x * unit, 0) * 0.5, max(k.x * unit, 0), saturate(k.y) * PI).rotated(angle).grown(grown).distance(at);
    case 10: return Moon(half, half * saturate(k.x), half * saturate(k.y) * 2).rotated(angle).grown(grown).distance(at);
    case 11: return Squircle(box, max(k.x, 2)).rotated(angle).grown(grown).distance(at);
    case 12: return Egg(half, saturate(k.x)).rotated(angle).grown(grown).distance(at);
    case 13: return Pie(half, saturate(k.x) * PI).rotated(angle).grown(grown).distance(at);
    case 14: return Trapezoid(box.x, box.x * saturate(k.x), box.y).rotated(angle).grown(grown).distance(at);
    case 15: return Vesica(half, half * saturate(k.x) * 0.95).rotated(angle).grown(grown).distance(at);
    default: return Circle(half).rotated(angle).grown(grown).distance(at);
    }
}

float4 shade(ItemInput i)
{
    float2 at = i.canvas.centred;
    colour c = colours.transparent;

    // Underneath: the shape again, moved, grown and blurred.
    float under = distanceAt(at - shadowOffset * unit) - shadowBlur.y * unit;
    c.paint(sdf.filled(under, max(shadowBlur.x * unit, 1) * 2), shadow);

    float d = distanceAt(at);
    c.paint(sdf.filled(d), fill);

    // The outline, slid from just inside the edge to just outside it.
    float width = outlineWidth.x * unit;
    if (width > 0)
        c.paint(sdf.stroked(d - (saturate(outlineWidth.y) - 0.5) * width, width), outline);

    // The item's colour carries its self modulate and fades.
    return c * i.colour;
}
