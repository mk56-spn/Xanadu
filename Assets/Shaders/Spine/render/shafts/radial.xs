module render.shafts.radial;
use engine.view;
use render.surfaces;
use render.sky.sky;

// Sun shafts as CryEngine 2 drew them: at a quarter of the screen, a radial blur towards the sun's place on screen of
// a mask of where the sky shows (nothing in the z-pass), so open sky bleeds light outwards past whatever stands in
// front of it; the composite adds it. Nothing when the sun is behind the eye.

/// How strong the shafts are, and how far along the way to the sun each pixel looks (share of that way).
[Default(0.4)] uniform float shaftsStrength;
[Default(0.7)] uniform float shaftsReach;

/// What draws frameShafts.
public tag ShaftsPass;

system shafts_start
    once
{
    list uint state[1];
    if (state[0] != 0u) return;
    let pass = spawn;
    add ShaftsPass to pass;
    add Reads(frameGeom.claim()) to pass;
    add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to pass;
    add Target(frameShafts.claim()) to pass;
    state[0] = 1u;
}

system shafts_look
    each fragment px of entity e (in Reads r) with ShaftsPass
{
    Entity geom = { r.target.id, 1u };
    uint view = view_find.found[0];
    float3 shafts = float3(0.0, 0.0, 0.0);
    if (view != 0u) {
        View v = get<View>(view - 1u);
        float3 toSun = skySunToward();
        float4 c = viewClip(v, v.eye.xyz + toSun * 1000.0);
        if (c.w > 0.0) {
            float2 sunUv = float2(c.x / c.w * 0.5 + 0.5, 0.5 - c.y / c.w * 0.5);
            float2 way = (sunUv - px.screenUv) * shaftsReach / 32.0;
            float sum = 0.0, weight = 1.0, total = 0.0;
            for (uint i = 0u; i < 32u; i++) {
                float2 uv = px.screenUv + way * float(i);
                bool open = all(uv >= 0.0) && all(uv <= 1.0) && sampleSurface(geom, uv).x <= 0.0;
                sum += open ? weight : 0.0;
                total += weight;
                weight *= 0.96;
            }
            float near = saturate(1.0 - length((sunUv - px.screenUv) * float2(16.0 / 9.0, 1.0)) * 0.8);
            shafts = skySun() * shaftsStrength * (sum / total) * near * near;
        }
    }
    merge float4(shafts, 1.0) into e.target;
}
