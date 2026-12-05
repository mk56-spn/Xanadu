// A full-screen pass over what is already drawn under the item: post-processing. `bright` reads
// the canvas so far (sampleScreen, a blurred mip) at half size and keeps what is past `threshold`;
// `grade` reads it again at full size with the canvas depth, adds the bloom, tints by depth, and
// rings a lens round the pointer-free centre. Reading the canvas so far makes both systems run
// mid-frame: the item's pass breaks for them, and the board says so. Stretch the item over the
// whole screen and it is a full-screen post pass.
import xanadu;

image float4 bloom scale 0.5;
image float4 shown;

/// How bright the canvas must be to bloom.
uniform float threshold = 0.55;
/// How strongly the bloom adds back.
uniform float strength = 1.2;
/// Tint by the canvas depth: nearer things (drawn later) warmer.
uniform float depthTint = 0.25;

system bright each pixel px in bloom
{
    float3 c = sampleScreen(px.screenUv, 3).rgb;
    px.value = float4(max(c - threshold, 0) / (1 - threshold), 1);
}

system grade each pixel px in shown reads bloom
{
    float3 c = sampleScreen(px.screenUv).rgb;
    float near = 1 - sampleDepth(px.screenUv);
    c = lerp(c, c * float3(1.1, 0.95, 0.8), saturate(near) * depthTint);
    c += bloom[px.at / 2].rgb * strength;
    // A lens in the middle: the canvas under it read through a bend, its rim lit.
    float r = length(px.centred) / (min(px.size.x, px.size.y) * 0.3);
    if (r < 1)
        c = sampleScreen(px.screenUv - px.centred / frame.screen * 0.25 * (1 - r * r)).rgb * 1.1;
    c += float3(0.6, 0.8, 1) * exp(-abs(r - 1) * 40) * 0.6;
    px.value = float4(c, 1);
}

present(shown);
