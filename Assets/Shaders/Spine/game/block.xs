module game.block;
use engine.item;
import xanadu.art;

// A block, in the rift's two tones: one grid cell of solid as a faint fill in its hue with a wide faint edge, and a
// near-white hairline round it. A soft glow sits just round it. Drawn on a quad a little bigger than the cell. Sizes
// are item units, made screen pixels with unit.
public component Block {
    /// Half the cell's width and height (item units).
    float2 half = float2(25, 25);
    /// Its hue; the hairline is it washed towards white.
    float4 hue = float4(0.52, 0.6, 0.74, 1);
}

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
