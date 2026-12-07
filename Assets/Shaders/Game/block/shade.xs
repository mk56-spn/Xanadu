// A block, in the rift's two tones: one grid cell of solid as a faint fill in
// its hue with a wide faint edge, and a near-white hairline round it. A soft
// glow sits just round it. Drawn on a quad a little bigger than the cell.
// Sizes are item units, made screen pixels with unit.
import xanadu;

// Half the cell's width and height (item units).
[Default(25, 25)] uniform float2 block_half;
// Its hue; the hairline is it washed towards white.
[Default(0.52, 0.6, 0.74, 1)] uniform colour block_hue;

float4 shade(ItemInput i)
{
    float2 size = block_half * 2 * unit;
    let cell = Box(size).measured();

    colour c = colours.transparent;
    c.paint(Radial(size * 0.8), block_hue.withAlpha(0.12), block_hue.withAlpha(0));
    c.paintNeon(cell, block_hue, 0.28, i.pixels(5, 2), 0.35, i.pixels(1.6, 1));

    // The item's colour carries its self modulate and fades.
    return c * i.colour;
}
