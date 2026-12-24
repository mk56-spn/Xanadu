module render.lights;
using engine.mesh as mesh;
using engine.view as view;
using engine.place as place;
using render.shapes;
using render.shading;
using render.shadows;

// Point lights, clustered: the view is cut into 16 x 9 screen tiles and 24 depth slices (spaced by ratio between
// ClusterNear and ClusterFar); every frame each cluster lists the lights whose reach touches its box, and a pixel
// lights itself by the list of the cluster it falls in.

/// A point light: its colour times its strength, how far it reaches, and the radius of its bulb (how soft its shadows are).
public component PointLight { float3 colour = float3(10, 10, 10); float reach = 10; float size = 0.2; }
/// A point light and where it is.
public prefab Lamp { PointLight; place.Position; }

const uint TilesX = 16, TilesY = 9, Slices = 24;
const uint Clusters = TilesX * TilesY * Slices;
const uint ClusterMostLights = 32;
const float ClusterNear = 0.5, ClusterFar = 400;

/// A light in world terms: where and how far it reaches (at.w), its colour and its bulb's radius (colour.w).
public struct LightRow {
    float4 at;
    float4 colour;
};

[Scratch] public singleton LightList {
    FrameSlice<LightRow> rows;
    uint count;
    uint inCluster[Clusters];
    uint indices[Clusters * ClusterMostLights];
}

/// After this, LightList holds the point lights and which of them reach each cluster of the view.
public void BinLights()
{
    AllocLightList();
    GatherLights();
    BinClusters();
}

void AllocLightList()
{
    LightList.rows = frameArena.alloc<LightRow>(Count<PointLight>());
    LightList.count = 0;
}

void GatherLights(Entity e, place.Position, in PointLight light)
{
    place.Place t = place.shown(e.id);
    LightRow row;
    row.at = float4(t.position, light.reach);
    row.colour = float4(light.colour, light.size * t.scale);
    uint at = LightList.count++;
    LightList.rows[at] = row;
}

float sliceAhead(uint slice) { return ClusterNear * pow(ClusterFar / ClusterNear, float(slice) / Slices); }

/// A thread a cluster: its box in the eye's space (x right, y up, z ahead), and the lights whose sphere touches it.
[Threads(Clusters)]
void BinClusters(uint c)
{
    view.View v;
    uint n = 0;
    if (view.mainView(v)) {
        float sx = length(v.row0.xyz), sy = length(v.row1.xyz);
        float3 right = v.row0.xyz / sx, up = v.row1.xyz / sy, ahead = v.row3.xyz;
        uint x = c % TilesX, y = (c / TilesX) % TilesY, slice = c / (TilesX * TilesY);
        float2 low = float2(x, TilesY - 1 - y) / float2(TilesX, TilesY) * 2 - 1;
        float2 high = low + 2 / float2(TilesX, TilesY);
        float near = sliceAhead(slice), far = sliceAhead(slice + 1);
        float3 boxLow = float3(min(low.x * near / sx, low.x * far / sx), min(low.y * near / sy, low.y * far / sy), near);
        float3 boxHigh = float3(max(high.x * near / sx, high.x * far / sx), max(high.y * near / sy, high.y * far / sy), far);
        for (uint i = 0, total = LightList.count; i < total && n < ClusterMostLights; i++) {
            LightRow light = LightList.rows[i];
            float3 d = light.at.xyz - v.position;
            float3 p = float3(dot(d, right), dot(d, up), dot(d, ahead));
            float3 q = clamp(p, boxLow, boxHigh);
            if (dot(q - p, q - p) <= light.at.w * light.at.w)
                LightList.indices[c * ClusterMostLights + n++] = i;
        }
    }
    LightList.inCluster[c] = n;
}

/// The cluster a pixel at `screenUv`, `ahead` of the eye, falls in.
uint clusterAt(float2 screenUv, float ahead)
{
    uint2 tile = min(uint2(screenUv * float2(TilesX, TilesY)), uint2(TilesX - 1, TilesY - 1));
    float k = log(max(ahead, ClusterNear) / ClusterNear) / log(ClusterFar / ClusterNear);
    uint slice = min(uint(k * Slices), Slices - 1);
    return (slice * TilesY + tile.y) * TilesX + tile.x;
}

/// How much of a light reaches `distance` away: inverse square, fading to nothing at its reach.
public float lightFalloff(float distance, float reach)
{
    float k = distance / max(reach, 1e-4);
    float w = saturate(1 - k * k * k * k);
    return w * w / (distance * distance + 1);
}

/// What the point lights of the pixel's cluster send to the eye from `s`.
public float3 pointLightsOn(LitPoint s, float2 screenUv, float ahead)
{
    float3 sum = float3(0, 0, 0);
    uint c = clusterAt(screenUv, ahead);
    for (uint k = 0, n = LightList.inCluster[c]; k < n; k++) {
        LightRow light = LightList.rows[LightList.indices[c * ClusterMostLights + k]];
        float3 d = light.at.xyz - s.position;
        float far = length(d);
        if (far >= light.at.w) continue;
        float3 to = d / far;
        if (dot(s.normal, to) <= 0) continue;
        float seen = lightSeen(s.position, s.normal, to, far, atan(light.colour.w / far));
        sum += shadeLight(s, to, light.colour.rgb * lightFalloff(far, light.at.w)) * seen;
    }
    return sum;
}
