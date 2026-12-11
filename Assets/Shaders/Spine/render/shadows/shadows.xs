module render.shadows.shadows;
use render.shapes;
use render.shadows.rays;
use render.shadows.soft;
use render.shadows.maps;

// Slot: how much of a light reaches a point (0 none .. 1 all).

[Options("rays|soft|maps")] [Default(2)] uniform uint shadowTechnique;

/// How much light from `toLight` (unit), as far as `far`, reaches `at` (normal `normal`). The light is a disc `spread`
/// radians across its radius as seen from `at`; a technique with hard edges may ignore it. The sun is the light at
/// ShapesFar. `views` is view_find.drawing for techniques that read a view's surface (maps), or null where the light
/// is asked off screen (a probe's or a reflection's hit), which takes rays.
float shadowSeen(Shape* shapes, uint count, float4* patchPoints, float3 at, float3 normal, float3 toLight, float far,
    float spread, uint* views)
{
    switch (shadowTechnique) {
    case 1u: return shadowSoft(shapes, count, patchPoints, at, normal, toLight, far, spread);
    case 2u:
        if (views == nullptr) return shadowRays(shapes, count, patchPoints, at, normal, toLight, far);
        return shadowMaps(shapes, count, patchPoints, at, normal, toLight, far, views);
    default: return shadowRays(shapes, count, patchPoints, at, normal, toLight, far);
    }
}
