module game.sdf.frag;
use game.sdf;
import xanadu.art;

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
