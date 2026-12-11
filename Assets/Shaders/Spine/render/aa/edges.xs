module render.aa.edges;

// Edge blur, CryEngine 2's anti-aliasing (it shipped without MSAA on its deferred passes): where the z-pass shows an
// edge round a pixel (depth jumps by more than a share of itself, or the normal turns), the pixel is blended with its
// four neighbours; elsewhere it is left sharp.

/// How much an edge pixel takes of its neighbours.
[Default(0.8)] uniform float aaStrength;

float3 aaEdges(Entity scene, Entity geom, float2 uv)
{
    float2 t = 1.0 / max(screenSize, float2(1.0, 1.0));
    static const float2 near[4] = { float2(1.0, 0.0), float2(-1.0, 0.0), float2(0.0, 1.0), float2(0.0, -1.0) };
    float4 g0 = sampleSurface(geom, uv);
    float3 c0 = sampleSurface(scene, uv).rgb, sum = c0;
    float edge = 0.0;
    for (uint i = 0u; i < 4u; i++) {
        float2 at = uv + near[i] * t;
        float4 g = sampleSurface(geom, at);
        bool jump = (g.x > 0.0) != (g0.x > 0.0) || abs(g.x - g0.x) > 0.04 * max(g0.x, g.x) || dot(g.yzw, g0.yzw) < 0.8;
        edge = max(edge, jump ? 1.0 : 0.0);
        sum += sampleSurface(scene, at).rgb;
    }
    return lerp(c0, sum / 5.0, edge * aaStrength);
}
