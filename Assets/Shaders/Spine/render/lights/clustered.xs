module render.lights.clustered;
use engine.view;
use engine.mesh;

// Point lights, clustered: forward+ without a depth prepass. The view is cut into 16 x 9 screen tiles and 24 depth
// slices (spaced by ratio between ClusterNear and ClusterFar); every frame each cluster lists the lights whose reach
// touches its box, and a pixel lights itself by the list of the cluster it falls in. A light is an entity: PointLight,
// a Transform (where), a Glow and a Radius (the bulb's size, for soft shadows).

public const uint LightsMost = 256u;
public const uint ClusterTilesX = 16u;
public const uint ClusterTilesY = 9u;
public const uint ClusterSlices = 24u;
public const uint Clusters = 3456u;            // 16 * 9 * 24
public const uint ClusterMostLights = 32u;
public const float ClusterNear = 0.5;
public const float ClusterFar = 400.0;

public tag PointLight;

/// A light's colour times its strength, and how far it reaches.
public component Glow {
    float3 colour;
    float reach;
}

/// A light in world terms: where and how far it reaches (at.w), its colour and its bulb's radius (colour.w).
public struct LightPoint {
    float4 at;
    float4 colour;
};

system lights_clear
    once
{
    list LightPoint lights[LightsMost];
    list uint count[1];
    count[0] = 0u;
}

system lights_gather
    after lights_clear
    each entity e (in Transform t, in Glow g, in Radius r) with PointLight
{
    uint at;
    InterlockedAdd(lights_clear.count[0], 1u, at);
    if (at >= LightsMost) return;
    LightPoint l;
    l.at = float4(t.offset, g.reach);
    l.colour = float4(g.colour, r.r * t.scale);
    lights_clear.lights[at] = l;
}

/// The slice a distance ahead of the eye falls in.
uint clusterSlice(float ahead)
{
    float k = log(max(ahead, ClusterNear) / ClusterNear) / log(ClusterFar / ClusterNear);
    return min(uint(k * float(ClusterSlices)), ClusterSlices - 1u);
}

float clusterSliceAhead(uint slice) { return ClusterNear * pow(ClusterFar / ClusterNear, float(slice) / float(ClusterSlices)); }

/// The cluster a pixel at `screenUv`, `ahead` of the eye, falls in.
uint clusterAt(float2 screenUv, float ahead)
{
    uint2 tile = min(uint2(screenUv * float2(ClusterTilesX, ClusterTilesY)), uint2(ClusterTilesX - 1u, ClusterTilesY - 1u));
    return (clusterSlice(ahead) * ClusterTilesY + tile.y) * ClusterTilesX + tile.x;
}

/// A thread a cluster: its box in the eye's space (x right, y up, z ahead), and the lights whose sphere touches it.
system lights_bin
    after lights_gather, view_find
    each c < Clusters
{
    list uint counts[Clusters];
    list uint indices[110592];   // Clusters * ClusterMostLights
    counts[c] = 0u;
    uint view = view_find.found[0];
    if (view == 0u) return;
    View v = get<View>(view - 1u);
    float sx = length(v.row0.xyz), sy = length(v.row1.xyz);
    float3 right = v.row0.xyz / sx, up = v.row1.xyz / sy, ahead = v.row3.xyz;

    uint x = c % ClusterTilesX, y = (c / ClusterTilesX) % ClusterTilesY, slice = c / (ClusterTilesX * ClusterTilesY);
    float2 lo = float2(x, ClusterTilesY - 1u - y) / float2(ClusterTilesX, ClusterTilesY) * 2.0 - 1.0;
    float2 hi = lo + 2.0 / float2(ClusterTilesX, ClusterTilesY);
    float near = clusterSliceAhead(slice), far = clusterSliceAhead(slice + 1u);
    float3 boxLo = float3(min(lo.x * near / sx, lo.x * far / sx), min(lo.y * near / sy, lo.y * far / sy), near);
    float3 boxHi = float3(max(hi.x * near / sx, hi.x * far / sx), max(hi.y * near / sy, hi.y * far / sy), far);

    uint n = 0u;
    for (uint i = 0u; i < min(lights_clear.count[0], LightsMost) && n < ClusterMostLights; i++) {
        LightPoint l = lights_clear.lights[i];
        float3 d = l.at.xyz - v.eye.xyz;
        float3 p = float3(dot(d, right), dot(d, up), dot(d, ahead));
        float3 q = clamp(p, boxLo, boxHi);
        if (dot(q - p, q - p) <= l.at.w * l.at.w)
            indices[c * ClusterMostLights + n++] = i;
    }
    counts[c] = n;
}

/// How much of a light reaches `distance` away: inverse square, windowed to nothing at its reach.
float lightFalloff(float distance, float reach)
{
    float k = distance / max(reach, 1e-4);
    float w = saturate(1.0 - k * k * k * k);
    return w * w / (distance * distance + 1.0);
}
