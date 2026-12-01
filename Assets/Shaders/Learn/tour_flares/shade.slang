// Interactive cinematic lens flare built from xanadu.flare.
// The light orbits smoothly across the frame (or drag lightOffset in the editor)
// while hexagonal iris ghosts and a chromatic caustic arc track through the
// optical axis and the flare breathes on the beat.
import xanadu;

[Default(1, 0.72, 0.38, 1)] uniform colour tint;
[Default(1.2)] uniform float intensity;
[Default(1)] uniform float anamorphicAmount;
[Default(1)] uniform float ghostsAmount;
[Default(0, 0)] uniform float2 lightOffset;

float4 shade(ItemInput i)
{
    float2 pos = i.canvas.centred;
    float2 origin = lightOffset + float2(cos(time * 0.5) * 240, sin(time * 0.35) * 120);

    float2 p = pos - origin;
    float pulse = 1 + 0.22 * beats.pulse();
    float strength = intensity * pulse;

    // 1. Accumulate linear HDR light energy from optical pieces.
    float3 light = float3(0);

    // Hot core + long-tailed atmospheric glow.
    float core = flare.core(p, 18 * pulse);
    float glow = flare.glow(p, 78, 1.65) * 0.55;
    light += flare.hotTint(core + glow, tint, 0.85) * (core * 2.2 + glow);

    // Wide anamorphic streak with subtle cool chromatic fringe.
    colour streakTint = tint.mixed(colours.skyBlue, 0.45);
    light += flare.anamorphic(p, 420 * pulse, 6, streakTint) * 0.85 * anamorphicAmount;

    // 6-blade camera aperture diffraction spikes + subtle living corona.
    float spikes = flare.starburst(p, 210 * pulse, 6, 10, time * 0.08);
    float corona = flare.corona(p, 165, 14, 0.35) * 0.25;
    light += colours.toLinear(tint.rgb) * (spikes * 0.9 + corona);

    // Chromatic halo ring around the source.
    light += flare.rainbowRing(p, 130, 14, 0.075) * 0.28;

    // Hexagonal iris ghosts + opposite-side lens caustic arc along the optical axis.
    light += flare.ghosts(pos, origin, 6, 3.17, 6) * 0.45 * ghostsAmount;
    light += flare.causticArc(pos, origin, 190, 22, 0.09) * 0.22 * ghostsAmount;

    // 2. Fade cleanly before the quad border and tonemap HDR energy to sRGB.
    float edge = flare.edgeFade(i.canvas, 0.08);
    colour flareCol = flare.toColour(light * strength, edge);

    // 3. Layer over a deep night backdrop with additive light.
    colour c = colour(0.02, 0.025, 0.04, 1);
    c.paint(flareCol.a, flareCol.withAlpha(1), blend.add);
    return c * i.colour;
}
