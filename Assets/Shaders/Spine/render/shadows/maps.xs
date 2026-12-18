module render.shadows.maps;
use engine.view;
use engine.mesh;
use render.lit;
use render.shapes;
use render.surfaces;
use render.sky.sky;
use render.shadows.rays;

// Cascaded shadow maps, as CryEngine 2 drew the sun's (parallel-split shadow maps): the eye's view cut into four
// slices by distance, each seen from the sun by a view of its own (a View whose Target is its sunShadow surface) that
// holds the slice's bounding sphere, moved only in whole texels so its edges don't crawl. Every lit shape is drawn into
// all four by shadow_cast_look (its depth from the sun); a pixel reads the nearest cascade that holds it, with a 12-tap
// Poisson filter (PCF). Only the sun: a lamp's shadow falls back to rays (CryEngine 2 drew cube maps for those).

public const uint ShadowCascades = 4u;
/// Where each cascade ends (m from the eye), and how deep the sun's views reach either way of a slice (m).
[Default(6, 16, 40, 100)] uniform float4 shadowSplits;
[Default(150)] uniform float shadowDeep;
/// The filter's radius in texels.
[Default(1.5)] uniform float shadowSoftness;

/// A view drawing a cascade of the sun's shadow.
public tag SunCascade;

system shadow_start
    once
{
    list uint state[1];
    if (state[0] != 0u) return;
    for (uint i = 0u; i < ShadowCascades; i++) {
        let cascade = spawn;
        add SunCascade to cascade;
        add View() to cascade;
        add Target(sunShadow.slot(i)) to cascade;
    }
    state[0] = 1u;
}

/// Each cascade round its slice of the eye's view, every frame.
system shadow_fit
    after view_find
    each entity e (inout View v, in Target t) with SunCascade
{
    uint eye = view_find.found[0];
    if (eye == 0u) return;
    View look = get<View>(eye - 1u);
    uint i = t.target.id - sunShadow.claim().id;
    float near = i == 0u ? ViewNear : shadowSplits[i - 1u], far = shadowSplits[i];
    float tanX = 1.0 / length(look.row0.xyz), tanY = 1.0 / length(look.row1.xyz);
    float3 middle = look.eye.xyz + look.row3.xyz * ((near + far) * 0.5);
    float reach = length(float3((far - near) * 0.5, far * tanX, far * tanY));
    float3 toSun = skySunToward();
    View sun = viewOrtho(middle, -toSun, reach, shadowDeep, 2048.0);
    // Snap the middle to whole texels across the sun's view.
    float texel = 2.0 * reach / 2048.0;
    float2 at = float2(dot(sun.row0.xyz, middle), dot(sun.row1.xyz, middle)) * reach;
    float2 snapped = floor(at / texel) * texel;
    float3 right = sun.row0.xyz * reach, up = sun.row1.xyz * reach;
    v = viewOrtho(middle + right * (snapped.x - at.x) + up * (snapped.y - at.y), -toSun, reach, shadowDeep, 2048.0);
}

/// Every lit shape's depth from the sun, into each cascade.
[Opaque]
system shadow_cast_look
    each fragment px of entity e (in Finish f, in Transform t) into sunShadow
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    float depth = view != 0u ? viewClip(get<View>(view - 1u), px.worldPos).z : 1.0;
    merge float4(depth, 0.0, 0.0, 1.0) into e.target;
}

/// The sun's light reaching `at` (normal `normal`) by the cascades (`views`: view_find.drawing), or by a ray where no
/// cascade holds it.
float shadowMaps(Shape* shapes, uint count, float4* patchPoints, float3 at, float3 normal, float3 toLight, float far,
    uint* views)
{
    if (far < ShapesFar) return shadowRays(shapes, count, patchPoints, at, normal, toLight, far);
    static const float2 taps[12] = {
        float2(-0.326, -0.406), float2(-0.840, -0.074), float2(-0.696, 0.457), float2(-0.203, 0.621),
        float2(0.962, -0.195), float2(0.473, -0.480), float2(0.519, 0.767), float2(0.185, -0.893),
        float2(0.507, 0.064), float2(0.896, 0.412), float2(-0.322, -0.933), float2(-0.792, -0.598)
    };
    for (uint i = 0u; i < ShadowCascades; i++) {
        Entity surface = sunShadow.slot(i);
        uint id = views[surface.id & 255u];
        if (id == 0u) continue;
        View v = get<View>(id - 1u);
        float texel = 2.0 / (length(v.row0.xyz) * 2048.0);
        float lean = 1.0 - saturate(dot(normal, toLight));
        float4 c = viewClip(v, at + normal * texel * (1.0 + 2.0 * lean));
        if (any(abs(c.xy) > 0.97) || c.z <= 0.0 || c.z >= 1.0) continue;
        float2 uv = float2(c.x * 0.5 + 0.5, 0.5 - c.y * 0.5);
        float bias = 0.0004 / shadowDeep * 150.0;
        float lit = 0.0;
        for (uint k = 0u; k < 12u; k++) {
            float drawn = sampleSurface(surface, uv + taps[k] * shadowSoftness / 2048.0).r;
            lit += drawn <= 0.0 || drawn >= c.z - bias ? 1.0 : 0.0;
        }
        return lit / 12.0;
    }
    return shadowRays(shapes, count, patchPoints, at, normal, toLight, far);
}
