module game.sdf;
use engine.item;
import xanadu.art;

// The general purpose shape: one shape picked from a list, filled, outlined, with a blurred copy underneath (a drop
// shadow, or a glow with no offset and a bright colour). Draw it on a quad with room for the outline and the shadow.
// Sizes are item units, made screen pixels with `unit`.
//
// `shape` picks the shape (by name in the editor); `params` mean different things per shape (unused ones are
// ignored). Width and height come from `size`.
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
public component SdfShape {
    /// Which shape, by its number in the list above.
    float shape = 1;
    /// Width and height (item units).
    float2 size = float2(160, 110);
    /// The shape's own numbers (see the list at the top).
    float4 params = float4(24, 0.6, 0, 0);
    /// Turned by this many degrees, clockwise.
    float turn = 0;
    /// Grows (above 0) or shrinks the shape by this much (item units); rounds sharp corners as it grows.
    float grow = 0;
    /// The fill's colour; alpha 0 for an outline only.
    float4 fill = float4(0.35, 0.6, 1, 1);
    float4 outline = float4(1, 1, 1, 1);
    /// The outline's width (item units, 0 for none) and where it sits: 0 inside the edge, 0.5 on it, 1 outside.
    float2 outlineWidth = float2(6, 0.5);
    /// The blurred copy's colour: dark for a shadow, bright for a glow.
    float4 shadow = float4(0, 0, 0, 0.55);
    /// The blurred copy's offset (item units, y down).
    float2 shadowOffset = float2(10, 14);
    /// How far the blurred copy blurs (item units) and how much it grows first.
    float2 shadowBlur = float2(18, 0);
}

/// The picked shape, turned and grown, measured at `at` (pixels from the quad's middle).
float sdfShapeAt(SdfShape s, float2 at)
{
    float2 size = max(s.size * unit, float2(1e-3));
    float4 k = s.params;
    float half = min(size.x, size.y) * 0.5;
    float turn = radians(s.turn);
    float grow = s.grow * unit;
    switch (int(round(s.shape)))
    {
    case 1: return Box(size, clamp(k.x * unit, 0, half)).rotated(turn).grown(grow).distance(at);
    case 2: return Ellipse(size * 0.5).rotated(turn).grown(grow).distance(at);
    case 3: return Triangle(half).rotated(turn).grown(grow).distance(at);
    case 4: return Polygon(max(3, round(k.x)), half).rotated(turn).grown(grow).distance(at);
    case 5: return Star(max(3, round(k.x)), half, saturate(k.y)).rotated(turn).grown(grow).distance(at);
    case 6: return Rhombus(size).rotated(turn).grown(grow).distance(at);
    case 7: return Cross(float2(half * 2, half * 2 * max(saturate(k.x), 0.05)), max(k.y * unit, 0)).rotated(turn).grown(grow).distance(at);
    case 8: return Heart(min(size.x, size.y)).rotated(turn).grown(grow).distance(at);
    case 9: return Arc(half - max(k.x * unit, 0) * 0.5, max(k.x * unit, 0), saturate(k.y) * PI).rotated(turn).grown(grow).distance(at);
    case 10: return Moon(half, half * saturate(k.x), half * saturate(k.y) * 2).rotated(turn).grown(grow).distance(at);
    case 11: return Squircle(size, max(k.x, 2)).rotated(turn).grown(grow).distance(at);
    case 12: return Egg(half, saturate(k.x)).rotated(turn).grown(grow).distance(at);
    case 13: return Pie(half, saturate(k.x) * PI).rotated(turn).grown(grow).distance(at);
    case 14: return Trapezoid(size.x, size.x * saturate(k.x), size.y).rotated(turn).grown(grow).distance(at);
    case 15: return Vesica(half, half * saturate(k.x) * 0.95).rotated(turn).grown(grow).distance(at);
    default: return Circle(half).rotated(turn).grown(grow).distance(at);
    }
}

system sdf_look
    each fragment px of entity e (in SdfShape s, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float2 at = i.canvas.centred;
    colour c = colours.transparent;

    // Underneath: the shape again, moved, grown and blurred.
    float shadow = sdfShapeAt(s, at - s.shadowOffset * unit) - s.shadowBlur.y * unit;
    c.paint(sdf.filled(shadow, max(s.shadowBlur.x * unit, 1) * 2), s.shadow);

    float d = sdfShapeAt(s, at);
    c.paint(sdf.filled(d), s.fill);

    // The outline, slid from just inside the edge to just outside it.
    float width = s.outlineWidth.x * unit;
    if (width > 0)
        c.paint(sdf.stroked(d - (saturate(s.outlineWidth.y) - 0.5) * width, width), s.outline);

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
