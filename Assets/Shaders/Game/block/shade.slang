// A block, in the rift's two tones: one grid cell of solid as a faint fill in
// its hue with a wide faint edge, and a near-white hairline round it. A soft
// glow sits just round it. Drawn on a quad a little bigger than the cell.
// Sizes are item units, made screen pixels with unit.
import xanadu;

// Half the cell's width and height (item units).
[Default(25, 25)] uniform float2 block_half;
// Its hue; the hairline is it washed towards white.
[Default(0.52, 0.6, 0.74, 1)] uniform colour block_hue;

colour washed(float k) { return colour(lerp(block_hue.rgb, float3(1), k)); }

float4 shade(ItemInput i)
{
    float2 size = block_half * 2 * unit;
    let cell = Box(size);

    colour c = colours.transparent;
    c.paint(Radial(size * 0.8), washed(0).withAlpha(0.12), washed(0).withAlpha(0));
    c.paint(cell.measured(), washed(0).withAlpha(0.28));
    c.paint(cell.stroked(i.pixels(5, 2)), washed(0).withAlpha(0.35));
    c.paint(cell.stroked(i.pixels(1.6, 1)), washed(0.85).withAlpha(0.85));

    // The item's colour carries its self modulate and fades.
    return c * i.colour;
}
