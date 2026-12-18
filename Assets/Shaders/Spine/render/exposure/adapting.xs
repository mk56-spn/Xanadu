module render.exposure.adapting;
use render.surfaces;

// The eye adapting, as CryEngine 2's HDR did: each frame the scene is boiled down to a small picture of its
// brightness (frameBright, log2 of luminance), kept to the next frame; there the average is taken and the exposure
// moves towards the one that puts that average at the key, a little each frame.

/// Where the average brightness should land, and how fast the eye follows (per second).
[Default(0.7)] uniform float adaptKey;
[Default(1.5)] uniform float adaptRate;

/// What draws frameBright.
public tag BrightPass;

system exposure_start
    once
{
    list uint state[1];
    if (state[0] != 0u) return;
    let pass = spawn;
    add BrightPass to pass;
    add Reads(frameScene.claim()) to pass;
    add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to pass;
    add Target(frameBright.claim()) to pass;
    state[0] = 1u;
}

system exposure_bright_look
    each fragment px of entity e (in Reads r) with BrightPass
{
    Entity scene = { r.target.id, 1u };
    float sum = 0.0;
    for (uint i = 0u; i < 4u; i++) {
        float2 o = (float2(float(i & 1u), float(i >> 1u)) - 0.5) / float2(128.0, 72.0);
        float3 c = sampleSurface(scene, px.screenUv + o).rgb;
        sum += log2(max(dot(c, float3(0.2126, 0.7152, 0.0722)), 1e-4));
    }
    merge float4(sum / 4.0, 0.0, 0.0, 1.0) into e.target;
}

/// One thread a frame: the exposure the eye has come to (adapted[0], a scale on the light).
system exposure_adapt
    once
{
    list float adapted[1];
    float sum = 0.0;
    for (uint y = 0u; y < 9u; y++)
        for (uint x = 0u; x < 16u; x++)
            sum += sampleSurface(frameBright.claim(), (float2(x, y) + 0.5) / float2(16.0, 9.0)).r;
    float target = clamp(adaptKey / exp2(sum / 144.0), 0.05, 20.0);
    float was = adapted[0];
    adapted[0] = was <= 0.0 ? target : exp2(lerp(log2(was), log2(target), 1.0 - exp(-dt * adaptRate)));
}
