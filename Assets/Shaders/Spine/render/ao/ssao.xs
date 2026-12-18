module render.ao.ssao;
use engine.view;
use render.surfaces;

// Screen-space ambient occlusion as CryEngine 2 did it (Mittring 2007): from the z-pass's depth alone, 16 points in a
// sphere round each pixel's point, the set turned by a 4 x 4 tile of noise so neighbours ask different points; a point
// counts as hidden where the depth drawn there is nearer than the point, unless much nearer (something far in front
// is not what hides it). A sphere half sits inside a flat surface, so the share seen is doubled: flat ground is open.
// The noise is taken out with a 4 x 4 blur when the forward pass reads it (aoSsaoRead).

/// How far round a point occlusion is looked for (m), and how strongly it darkens.
[Default(0.6)] uniform float ssaoRadius;

/// What draws frameAo.
public tag AoPass;

system ao_ssao_start
    once
{
    list uint state[1];
    if (state[0] != 0u) return;
    let pass = spawn;
    add AoPass to pass;
    add Reads(frameGeom.claim()) to pass;
    add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to pass;
    add Target(frameAo.claim()) to pass;
    state[0] = 1u;
}

float ssaoNoise(uint2 pixel)
{
    static const float tile[16] = { 0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0 };
    return tile[(pixel.y & 3u) * 4u + (pixel.x & 3u)] / 16.0;
}

system ao_ssao_look
    each fragment px of entity e (in Reads r) with AoPass
{
    Entity geom = { r.target.id, 1u };
    float4 here = sampleSurface(geom, px.screenUv);
    uint view = view_find.found[0];
    float shown = 1.0;
    if (here.x > 0.0 && view != 0u) {
        View v = get<View>(view - 1u);
        // The point back from its depth: along the ray through the pixel, `here.x` ahead of the eye.
        float sx = length(v.row0.xyz), sy = length(v.row1.xyz);
        float2 ndc = float2(px.screenUv.x * 2.0 - 1.0, 1.0 - px.screenUv.y * 2.0);
        float3 ray = v.row3.xyz + v.row0.xyz / sx * (ndc.x / sx) + v.row1.xyz / sy * (ndc.y / sy);
        float3 at = v.eye.xyz + ray * here.x;
        float turn = ssaoNoise(uint2(px.screenUv * screenSize)) * 6.2831853;
        float c = cos(turn), s = sin(turn);
        float seen = 0.0;
        for (uint i = 0u; i < 16u; i++) {
            // A spiral through the sphere, near points first, turned by the noise about the view's axis.
            float k = (float(i) + 0.5) / 16.0;
            float a = float(i) * 2.3999632, z = 1.0 - 2.0 * frac(float(i) * 0.618034);
            float rr = sqrt(max(0.0, 1.0 - z * z));
            float3 d = float3(cos(a) * rr, sin(a) * rr, z) * (0.2 + 0.8 * k * k);
            d.xy = float2(d.x * c - d.y * s, d.x * s + d.y * c);
            float3 q = at + (v.row0.xyz / sx * d.x + v.row1.xyz / sy * d.y + v.row3.xyz * d.z) * ssaoRadius;
            float4 clip = viewClip(v, q);
            if (clip.w <= ViewNear) { seen += 1.0; continue; }
            float2 uv = float2(clip.x / clip.w * 0.5 + 0.5, 0.5 - clip.y / clip.w * 0.5);
            float drawn = sampleSurface(geom, uv).x;
            bool hidden = drawn > 0.0 && drawn < clip.w - 0.02 && clip.w - drawn < ssaoRadius * 2.0;
            seen += hidden ? 0.0 : 1.0;
        }
        shown = saturate(seen / 16.0 * 2.0);
    }
    merge float4(shown, shown, shown, 1.0) into e.target;
}

/// What frameAo holds at `screenUv`, the noise blurred out over the 4 x 4 tile.
float aoSsaoRead(float2 screenUv)
{
    float2 texel = 1.0 / max(screenSize, float2(1.0, 1.0));
    float sum = 0.0;
    for (int y = -2; y < 2; y++)
        for (int x = -2; x < 2; x++)
            sum += sampleSurface(frameAo.claim(), screenUv + (float2(x, y) + 0.5) * texel).r;
    return sum / 16.0;
}
