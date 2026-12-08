module game.block.frag;
use game.block;
import xanadu.art;

system block_look
    each fragment px of entity e (in Block b, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float2 size = b.half * 2 * unit;
    let cell = Box(size).measured();

    colour c = colours.transparent;
    c.paint(Radial(size * 0.8), b.hue.withAlpha(0.12));
    c.paintNeon(cell, b.hue, 0.28, i.pixels(5, 2), 0.35, i.pixels(1.6, 1));

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
