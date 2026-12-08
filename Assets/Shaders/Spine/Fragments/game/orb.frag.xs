module game.orb.frag;
use game.orb;
import xanadu.art;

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
