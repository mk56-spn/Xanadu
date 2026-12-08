module game.saw.frag;
use game.saw;
import xanadu.art;

system saw_look
    each fragment px of entity e (in Saw s, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float r = s.radius * unit;
    float spin = time * 6;
    let teeth = Star(16, r, 0.5).rotated(spin);
    colour hue = s.hue;

    colour c = colours.transparent;
    c.paint(Radial(r * 1.35), hue.withAlpha(0.18));
    c.paint(teeth.measured(), hue.withAlpha(0.3));
    c.paint(teeth.stroked(i.pixels(2.4, 1)), hue.washed(0.85).withAlpha(0.85));
    c.paint(Circle(r * 0.55).stroked(i.pixels(2, 1)), hue.washed(0.85).withAlpha(0.7));
    c.paint(Circle(r * 0.14).scaled(2.51).measured(), hue.washed(0.85).withAlpha(0.85));

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
