module render.frame;
use engine.view;
use engine.mesh;
use render.lit;
use render.surfaces;
use render.sky.sky;
use render.tonemap.tonemap;
use render.fog.fog;
use render.aa.aa;
use render.shafts.shafts;
use render.exposure.exposure;
use render.exposure.adapting;

// The frame (render/surfaces.xs has its surfaces in order): the z-pass draws every lit shape's depth and normal into
// frameGeom; the scene draws its light (linear, unbounded) into frameLight; a rect fills the sky in behind it, through
// the fog slot, into frameScene; one rect the size of the stage shows that on FinalFrame through the AA slot, plus the
// shafts slot, scaled by the exposure slot and through the tonemap slot. A drawn thing aims at the light with
// `add Target(frameTarget()) to e;`; the z-pass draws it too, by its Finish.

/// What fills the sky in behind the light, and what shows the frame on the stage.
public tag FrameFill;
public tag FrameShow;

/// One thread, once: the two rects.
system frame_start
    once
{
    list uint state[1];
    if (state[0] != 0u) return;
    let fill = spawn;
    add FrameFill to fill;
    add Reads(frameLight.claim()) to fill;
    add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to fill;
    add Target(frameScene.claim()) to fill;
    let show = spawn;
    add FrameShow to show;
    add Reads(frameScene.claim()) to show;
    add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to show;
    add Target(FinalFrame) to show;
    state[0] = 1u;
}

/// The way the eye looks through screen point `uv` (0..1, y down).
float3 frameRay(View v, float2 uv)
{
    float sx = length(v.row0.xyz), sy = length(v.row1.xyz);
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
    return normalize(v.row3.xyz + v.row0.xyz / sx * (ndc.x / sx) + v.row1.xyz / sy * (ndc.y / sy));
}

system frame_fill_look
    each fragment px of entity e (in Reads r) with FrameFill
{
    Entity surface = { r.target.id, 1u };
    float4 light = sampleSurface(surface, px.screenUv);
    uint view = view_find.found[0];
    if (light.a <= 0.0) {
        light.rgb = float3(0.0, 0.0, 0.0);
        if (view != 0u) {
            View v = get<View>(view - 1u);
            float3 ray = frameRay(v, px.screenUv);
            light.rgb = fogged(sky(ray), v.eye.xyz, v.eye.xyz + ray * FogSkyReach);
        }
    }
    merge float4(light.rgb, 1.0) into e.target;
}

system frame_show
    each fragment px of entity e (in Reads r) with FrameShow
{
    float3 light = aaResolve(px.screenUv) + shaftsAt(px.screenUv);
    merge float4(tonemap(light * exposureScale(exposure_adapt.adapted)), 1.0) into e.target;
}

/// The z-pass: every shape with a Finish, its depth along the eye's view and its normal turned to the eye.
[Opaque]
system frame_geom_look
    each fragment px of entity e (in Finish f, in Transform t) into frameGeom
{
    MeshPoint p = meshPointAt(e.id, px);
    View v = get<View>(view_find.found[0] - 1u);
    float3 n = dot(p.normal, v.eye.xyz - p.at) < 0.0 ? -p.normal : p.normal;
    merge float4(max(dot(v.row3, float4(p.at, 1.0)), ViewNear), n) into e.target;
}
