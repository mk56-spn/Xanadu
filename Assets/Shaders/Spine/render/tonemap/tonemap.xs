module render.tonemap.tonemap;
use render.tonemap.aces;
use render.tonemap.exponential;

// Slot: light (linear, unbounded) to what the frame shows (sRGB).

[Options("aces|exponential")] [Default(1)] uniform uint tonemapTechnique;
/// Stops brighter (+) or darker (-).
[Default(-1)] uniform float exposure;

float3 tonemapSrgb(float3 c)
{
    return select(c <= 0.0031308, c * 12.92, 1.055 * pow(max(c, 0.0), 1.0 / 2.4) - 0.055);
}

float3 tonemap(float3 light)
{
    float3 c = light * exp2(exposure);
    switch (tonemapTechnique) {
    case 1u: c = tonemapExponential(c); break;
    default: c = tonemapAces(c); break;
    }
    return tonemapSrgb(c);
}
