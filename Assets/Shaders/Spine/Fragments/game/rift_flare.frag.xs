module game.rift_flare.frag;
use game.rift_flare;
import xanadu.art;

static const colour RiftBlue = colour(0.4, 0.65, 1);

system rift_flare_look
    each fragment px of entity e (in RiftFlare f, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float bright = saturate(f.bright);
    float2 size = i.canvas.size;

    colour c = colours.transparent;
    // The spread: strongest down the middle, gone at the sides.
    c.paint(Reflected(size.x), RiftBlue.withAlpha(0.5 * bright));
    // The core, as tall as the quad and then some, so its ends never show.
    c.paint(Box(float2(size.x / 6, size.y * 2)), colours.white.withAlpha(0.9 * bright));

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
