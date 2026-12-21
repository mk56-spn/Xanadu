module render.edges;
using render.tonemap as tonemap;

// Anti-aliasing by the edges: where the drawing shows an edge round a pixel (another entity, a jump in depth, or the
// surface turning), the pixel is blended with its four neighbours, after the tonemap so bright edges soften as well;
// elsewhere it is left sharp.

/// How much an edge pixel takes of its neighbours (0: no anti-aliasing).
[Default(0.8)] uniform float aaStrength;

/// A number for a surface's facing, far apart for faces that turn from each other: the lit scene keeps it in alpha.
public float facing(float3 n)
{
    return dot(n, float3(0.37, 0.61, 0.71));
}

/// The screen's colour at `uv`: `light` the lit scene (alpha: facing), `shapes` the drawing (x: entity, w: depth).
public float3 smoothed(Entity light, Entity shapes, float2 uv, float scale)
{
    static const float2 Beside[4] = { float2(1, 0), float2(-1, 0), float2(0, 1), float2(0, -1) };
    float2 texel = 1 / max(screenSize, float2(1, 1));
    float4 g0 = sampleSurface(shapes, uv);
    float4 c0 = sampleSurface(light, uv);
    float3 here = tonemap.tonemapped(c0.rgb * scale);
    bool edge = false;
    for (uint i = 0; i < 4; i++) {
        float2 at = uv + Beside[i] * texel;
        float4 g = sampleSurface(shapes, at);
        edge = edge || g.x != g0.x || abs(g.w - g0.w) > 0.04 * max(g.w, g0.w) || abs(sampleSurface(light, at).a - c0.a) > 0.2;
    }
    if (!edge || aaStrength <= 0) return here;
    float3 sum = here;
    for (uint i = 0; i < 4; i++)
        sum += tonemap.tonemapped(sampleSurface(light, uv + Beside[i] * texel).rgb * scale);
    return lerp(here, sum / 5, aaStrength);
}
