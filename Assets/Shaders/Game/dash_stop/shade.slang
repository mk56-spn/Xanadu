// A dash ender, in the rift's two tones: a soft glow in its hue, the block as a
// faint fill with a wide faint edge, and a near-white hairline round it and
// across its middle each way (a stop sign for dashes: a dash ends on the
// centre, whichever way it came). Drawn on a quad a little bigger than the
// block so the glow has room. Sizes are item units, made screen pixels with
// unit.
import xanadu;

// The block's half width and half height (item units).
[Default(55, 55)] uniform float2 stop_half;
// The border's width, the bars' thickness, and how far the glow reaches past the block (item units).
[Default(3, 4, 30)] uniform float3 stop_lines;
// Its hue; the hairlines are it washed towards white.
[Default(0.85, 0.62, 0.42, 1)] uniform colour stop_tint;

colour washed(float k) { return colour(lerp(stop_tint.rgb, float3(1), k)); }

float4 shade(ItemInput i)
{
    float2 size = stop_half * 2 * unit;
    let block = Box(size);
    let bars = Line(float2(-size.x * 0.28, 0), float2(size.x * 0.28, 0)).or(Line(float2(0, -size.y * 0.28), float2(0, size.y * 0.28)));

    colour c = colours.transparent;
    c.paint(Radial(size * 0.5 + stop_lines.z * unit), washed(0).withAlpha(0.18), washed(0).withAlpha(0));
    c.paint(block.measured(), washed(0).withAlpha(0.14));
    c.paint(block.stroked(i.pixels(5, 2)), washed(0).withAlpha(0.35));
    c.paint(block.stroked(i.pixels(2, 1)), washed(0.85).withAlpha(0.85));
    c.paint(bars.stroked(i.pixels(5, 2)), washed(0).withAlpha(0.35));
    c.paint(bars.stroked(i.pixels(2, 1)), washed(0.85).withAlpha(0.85));

    // The item's colour carries its self modulate and fades.
    return c * i.colour;
}
