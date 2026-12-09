module game.orb;
use engine.item;
import xanadu.art;

// An orb: a bright core with a white centre in a soft glow, brighter while it is ridden, and while it waits for its
// head a ring closing onto it. The drawer sets `tint` (the orb's colour: grey once missed) and `state` from the orb
// each frame. Drawn on a quad with room for the glow and the ring. Sizes are item units, made screen pixels with `unit`.
public component Orb {
    /// The core's radius (item units).
    float radius = 22;
    float4 tint = float4(1, 0.82, 0.35, 1);
    /// How shown it is (0..1), lit while ridden (0 or 1), its approach (1 far, 0 at its head; below 0 none).
    float3 state = float3(1, 0, -1);
}

system orb_look
    each fragment px of entity e (in Orb o, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float radius = o.radius * unit;
    float shown = o.state.x;
    float lit = o.state.y;
    colour tint = o.tint;

    colour c = colours.transparent;
    c.paint(Radial(radius * 2.6), tint.withAlpha(lerp(0.3, 0.55, lit) * shown));
    c.paint(Circle(radius), tint.withAlpha(shown));
    c.paint(Circle(radius * 0.5), colours.white.withAlpha(lerp(0.6, 0.95, lit) * shown));

    // The ring closing onto it before its head, 3 pixels wide.
    c.paint(looks.approachRing(i.canvas.centred, o.state.z, radius * 1.2, radius * 3.0), tint.withAlpha(shown));

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
