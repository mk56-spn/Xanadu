// A spike, in the rift's two tones: a triangle filling its grid cell (bottom
// corners on the cell's, point at the middle of its top) as a faint fill in its
// hue under a soft glow, traced by a near-white hairline. Drawn on a quad a
// little bigger than the cell. Sizes are item units, made screen pixels with
// unit.
import xanadu;

// Half the cell's width and height (item units).
[Default(25, 25)] uniform float2 spike_half;
// Its hue; the hairline is it washed towards white.
[Default(0.85, 0.38, 0.34, 1)] uniform colour spike_hue;

colour washed(float k) { return colour(lerp(spike_hue.rgb, float3(1), k)); }

float4 shade(ItemInput i)
{
    float2 size = spike_half * 2 * unit;
    let tri = Spike(size.x, size.y);

    colour c = colours.transparent;
    c.paint(Radial(size * 0.75), washed(0).withAlpha(0.15), washed(0).withAlpha(0));
    c.paint(tri.measured(), washed(0).withAlpha(0.3));
    c.paint(tri.stroked(i.pixels(5, 2)), washed(0).withAlpha(0.3));
    c.paint(tri.stroked(i.pixels(1.6, 1)), washed(0.85).withAlpha(0.85));

    // The item's colour carries its self modulate and fades.
    return c * i.colour;
}
