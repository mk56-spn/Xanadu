module render.shadows.rays;
use render.shapes;

// Shadows by rays: whether anything stands between a point and its light, asked of the shapes themselves. Exact to
// the pixel, hard-edged; no map, no bias beyond lifting the ray off its own surface.

float shadowRays(Shape* shapes, uint count, float4* patchPoints, float3 at, float3 normal, float3 toLight, float far)
{
    float3 o = at + normal * 0.002 * max(1.0, length(at) * 0.01);
    return shapesBlocked(shapes, count, patchPoints, o, toLight, far) ? 0.0 : 1.0;
}
