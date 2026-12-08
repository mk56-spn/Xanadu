module game.dash_stop.frag;
use game.dash_stop;
import xanadu.art;

system dash_stop_look
    each fragment px of entity e (in DashStop s, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float2 size = s.half * 2 * unit;
    let block = Box(size).measured();
    let bars = Line(float2(-size.x * 0.28, 0), float2(size.x * 0.28, 0)).or(Line(float2(0, -size.y * 0.28), float2(0, size.y * 0.28)));

    colour c = colours.transparent;
    c.paint(Radial(size * 0.5 + s.lines.z * unit), s.tint.withAlpha(0.18));
    c.paintNeon(block, s.tint, 0.14, i.pixels(5, 2), 0.35, i.pixels(2, 1));
    c.paint(bars.stroked(i.pixels(5, 2)), s.tint.withAlpha(0.35));
    c.paint(bars.stroked(i.pixels(2, 1)), s.tint.washed(0.85).withAlpha(0.85));

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
