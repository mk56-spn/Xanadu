module game.spike.frag;
use game.spike;
import xanadu.art;

system spike_look
    each fragment px of entity e (in SpikeCell s, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float2 size = s.half * 2 * unit;
    let tri = Spike(size.x, size.y).measured();

    colour c = colours.transparent;
    c.paint(Radial(size * 0.75), colour(s.hue).withAlpha(0.15));
    c.paintNeon(tri, s.hue, 0.3, i.pixels(5, 2), 0.3, i.pixels(1.6, 1));

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
