// A saw, in the rift's two tones: a soft glow in its hue, the toothed blade as
// a faint wide fill, and a near-white hairline tracing the teeth, a ring inside
// them and the hub. It spins on the game's clock. Drawn on a quad a little
// bigger than the teeth so the glow has room. Sizes are item units, made screen
// pixels with unit.
import xanadu;

// The teeth's outer radius (item units).
[Default(80)] uniform float saw_radius;
// Its hue; the hairlines are it washed towards white.
[Default(0.85, 0.38, 0.34, 1)] uniform colour saw_hue;

colour washed(float k) { return colour(lerp(saw_hue.rgb, float3(1), k)); }

float4 shade(ItemInput i)
{
    float r = saw_radius * unit;
    float spin = time * 6;
    let teeth = Star(16, r, 0.5).rotated(spin);

    colour c = colours.transparent;
    c.paint(Radial(r * 1.35), washed(0).withAlpha(0.18), washed(0).withAlpha(0));
    c.paint(teeth.measured(), washed(0).withAlpha(0.3));
    c.paint(teeth.stroked(i.pixels(2.4, 1)), washed(0.85).withAlpha(0.85));
    c.paint(Circle(r * 0.55).stroked(i.pixels(2, 1)), washed(0.85).withAlpha(0.7));
    c.paint(Circle(r * 0.14).scaled(2.51).measured(), washed(0.85).withAlpha(0.85));

    // The item's colour carries its self modulate and fades.
    return c * i.colour;
}
