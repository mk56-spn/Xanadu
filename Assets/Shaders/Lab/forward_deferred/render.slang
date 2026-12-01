// Forward and deferred renderers in one graph, switched on the GPU by a compute shader.
//
// `choose` decides whether this frame renders Forward (0) or Deferred (1) and writes one
// device-generated command into `next`. `next.run(armForward, armDeferred)` executes only the
// chosen pass on the GPU; that pass arms its renderer's indirect draw counts and zeroes the
// other's, so the CPU never branches and the inactive path issues zero workgroups / instances.
//
//   Forward  : forwardBackdrop(frame) + forwardGeo(frame) shade all lights per fragment directly.
//   Deferred : deferredGeo(gAlbedo, gNormal, gWorld) fills the G-buffer; deferredLight(frame)
//              reads the G-buffer and shades all lights in one screen-space pass.
import xanadu;

static const uint EACH = 16;          // pages per 32 x 32 grid surface
static const uint OBJECTS = 7;        // 6 sculptures + 1 stage floor disc
static const uint PAGES = OBJECTS * EACH;
static const uint LIGHTS = 12;        // dynamic orbiting point lights

/// 0 = auto-switch on the GPU, 1 = force Forward, 2 = force Deferred.
[Default(0)] uniform int mode;
/// Seconds per renderer when mode is 0 (auto).
[Default(2.5)] uniform float period;
/// Camera orbit speed in turns a second.
[Default(0.08)] uniform float orbit;
/// Deferred G-buffer view: 0 = lit, 1 = albedo, 2 = normal, 3 = world, 4 = 2x2 split.
[Default(0)] uniform int gbuffer;
/// Show the active renderer badge in the top-left corner.
[Default(1)] uniform bool showBadge;

struct PointLight
{
    float3 position;
    float radius;
    float3 color;
    float intensity;
};

struct GBufferOut
{
    float4 albedo;    // rgb = base colour, a = shininess
    float4 normal;    // xyz = world normal, w = emissive
    float4 world;     // xyz = world position, w = 1 where geometry hit
};

[Cached] [Size(PAGES)] Meshes pool;
[Size(LIGHTS)] List<PointLight> lights;

// GPU-picked switcher commands and indirect draw counts written by armForward / armDeferred.
[Size(1)] Commands next;
Stored<uint> activeMode;
Stored<uint> forwardBgCopies;
Stored<uint> forwardGeoCopies;
Stored<uint> deferredGeoCopies;
Stored<uint> deferredLightCopies;

// Deferred G-buffer targets (box-sized, automatically cleared to 0 each frame).
Image<float4> gAlbedo;
Image<float4> gNormal;
[Precise] Image<float4> gWorld;

// ---- Shared scene: camera, geometry, materials, lights ----------------------------------

Camera eye(float2 size) => Camera(960).orbited(time * orbit * TAU, 0.28);

Bezier vaseProfile() => Bezier(float2(34, -84), float2(106, -34), float2(18, 36), float2(64, 84));

Placement3 placed(uint k, float scale)
{
    Placement3 p = Placement3();
    p.scale = scale;
    switch (k)
    {
        case 0:
            // Central torus
            p.offset = float3(0, -30, 0) * scale;
            p.angles = float3(0.75 + sin(time * 0.5) * 0.25, time * 0.45, 0.2);
            break;
        case 1:
            // Inner pearl sphere
            p.offset = float3(0, -30, 0) * scale;
            p.angles = float3(0.2, -time * 0.6, 0);
            break;
        case 2:
            // Left lumpy sculpture
            p.offset = float3(-260, 40, -110) * scale;
            p.angles = float3(0.2, time * 0.55, 0.15);
            break;
        case 3:
            // Right Klein bottle
            p.offset = float3(260, 30, -90) * scale;
            p.angles = float3(0.35, -time * 0.5, 0.2);
            break;
        case 4:
            // Back-left lathe vase
            p.offset = float3(-190, 95, 200) * scale;
            p.angles = float3(0, time * 0.35, 0);
            break;
        case 5:
            // Back-right pillar
            p.offset = float3(200, 95, 190) * scale;
            p.angles = float3(0, -time * 0.25, 0);
            break;
        default:
            // Stage floor disc
            p.offset = float3(0, 185, 0) * scale;
            p.angles = float3(0, 0, 0);
            break;
    }
    return p;
}

/// Shared surface material evaluation for object `k` at surface UV `uv` and world position `worldPos`.
void surfaceMaterial(uint k, float2 uv, float3 worldPos, out float3 albedo, out float shine, out float glow)
{
    glow = 0;
    if (k == 6)
    {
        // Radial + checker tiled stage floor
        float2 cell = floor(worldPos.xz / 65);
        float tile = fmod(abs(cell.x + cell.y), 2);
        float ring = smoothstep(0.92, 0.99, sin(length(worldPos.xz) * 0.06));
        albedo = lerp(float3(0.11, 0.12, 0.16), float3(0.19, 0.21, 0.27), tile);
        albedo = lerp(albedo, float3(0.32, 0.36, 0.45), ring * 0.35);
        shine = 56;
        return;
    }

    colour base = colours.oklch(0.72, 0.14, frac(float(k) * 0.165 + 0.04));
    if (k == 1)
        base = colours.oklch(0.88, 0.03, 0.65);

    float pattern = Checker(1.0 / 8).filled((uv - 0.5) * float2(2, 1), 0.015);
    base.paint(pattern * 0.22, colours.white);
    albedo = base.rgb;
    shine = k == 1 ? 110 : 64;
    glow = k == 0 ? 0.06 : 0;
}

/// Shared dark studio sky backdrop (used identically by Forward and Deferred).
float3 backdropColor(float2 uv)
{
    float3 top = float3(0.03, 0.04, 0.08);
    float3 bottom = float3(0.09, 0.08, 0.14);
    float3 sky = lerp(top, bottom, saturate(uv.y * 1.1));
    float vig = 1 - 0.45 * dot(uv - 0.5, uv - 0.5);
    return sky * vig;
}

/// Shared multi-light shading model executed identically by Forward (per fragment) and Deferred (from G-buffer).
float3 shadeSurface(float3 worldPos, float3 normal, float3 albedo, float shine, float glow, Camera cam, float scale)
{
    float3 n = normalize(normal);
    float3 v = normalize(cam.eye - worldPos);

    // Hemisphere ambient (y points down in Xanadu space, so -n.y is up)
    float up = saturate(-n.y * 0.5 + 0.5);
    float3 ambient = lerp(float3(0.03, 0.03, 0.06), float3(0.09, 0.11, 0.18), up) * albedo;

    // Soft key sun
    float3 sunDir = normalize(float3(-0.45, -0.78, -0.44));
    float sunDiff = max(dot(n, sunDir), 0);
    float3 sunHalf = normalize(sunDir + v);
    float sunSpec = pow(max(dot(n, sunHalf), 0), max(shine, 1)) * 0.22;
    float3 lit = ambient + (albedo * sunDiff * 0.25 + sunSpec) * float3(1.0, 0.95, 0.88);

    // Dynamic orbiting point lights (scaled with the scene so preview and fullscreen match)
    for (uint k = 0; k < LIGHTS; k++)
    {
        PointLight pl = lights[k];
        float3 toLight = pl.position * scale - worldPos;
        float distSq = dot(toLight, toLight);
        float dist = sqrt(max(distSq, 1));
        float3 l = toLight / dist;
        float r = max(pl.radius * scale, 1);
        float atten = pl.intensity / (1 + distSq / (r * r));
        float ndl = max(dot(n, l), 0);
        float3 h = normalize(l + v);
        float spec = pow(max(dot(n, h), 0), max(shine, 1)) * 0.55;
        lit += (albedo * ndl + spec) * pl.color * atten;
    }

    // Subtle Fresnel rim + emissive
    float rim = pow(1 - saturate(dot(n, v)), 3.5);
    lit += rim * float3(0.1, 0.14, 0.22) + albedo * glow;

    // ACES-like filmic curve
    lit = (lit * (2.51 * lit + 0.03)) / (lit * (2.43 * lit + 0.59) + 0.14);
    return saturate(lit);
}

// ---- Compute passes: mesh generation, light rig, GPU switcher ---------------------------

[Pass(128, over: PAGES * 128)]
void buildMeshes(uint i)
{
    MeshPage p = pool.page(i, EACH);
    uint2 cells = uint2(32);
    switch (p.object)
    {
        case 0: pool.grid(Torus(130, 38), p, cells); break;
        case 1: pool.grid(Sphere(64), p, cells); break;
        case 2: pool.grid(Sphere(74).lumpy(14, 52, 0), p, cells); break;
        case 3: pool.grid(Klein(62, 22), p, cells); break;
        case 4: pool.grid(vaseProfile().lathed(), p, cells); break;
        case 5: pool.grid(Cylinder(56, 170, 0, 1), p, cells); break;
        default: pool.grid(Disc(520), p, cells); break;
    }
}

[Pass(over: LIGHTS)]
void updateLights(uint i)
{
    float fi = float(i);
    float ring = i < 6 ? 1 : 0;
    float a = fi * TAU / float(LIGHTS) + time * (ring > 0.5 ? 0.55 : -0.4);
    float r = ring > 0.5 ? 290 : 410;
    float y = ring > 0.5 ? (-110 + sin(time * 1.4 + fi * 1.3) * 75) : (40 + cos(time * 1.1 + fi * 0.9) * 85);

    PointLight pl;
    pl.position = float3(cos(a) * r, y, sin(a) * r);
    pl.radius = 180;
    pl.color = colours.oklch(0.74, 0.24, frac(fi / float(LIGHTS) + time * 0.04)).rgb;
    pl.intensity = 0.55 + 0.15 * sin(time * 2.5 + fi);
    lights[i] = pl;
}

/// GPU switcher: decides Forward (0) vs Deferred (1) and writes one command into `next`.
[Pass(1, groups: 1)]
void choose(uint i)
{
    uint pickDeferred = mode == 0
        ? (uint(floor(time / max(period, 0.25))) & 1u)
        : (mode == 2 ? 1u : 0u);
    next.set(0, pickDeferred, uint3(1, 1, 1));
    next.use(1);
}

/// Picked by `next.run` on Forward frames: enables Forward draws, zeroes Deferred draws.
[Pass(1, groups: 1)]
void armForward(uint i)
{
    activeMode = 0;
    forwardBgCopies = 1;
    forwardGeoCopies = PAGES;
    deferredGeoCopies = 0;
    deferredLightCopies = 0;
}

/// Picked by `next.run` on Deferred frames: enables Deferred draws, zeroes Forward draws.
[Pass(1, groups: 1)]
void armDeferred(uint i)
{
    activeMode = 1;
    forwardBgCopies = 0;
    forwardGeoCopies = 0;
    deferredGeoCopies = PAGES;
    deferredLightCopies = 1;
}

// ---- Deferred renderer: G-buffer geometry pass + screen-space lighting pass -------------

[MeshDraw(shade: deferredGbuf, counts: pool, copies: deferredGeoCopies)]
MeshPart deferredGeo(MeshPart m)
{
    float scale = m.corner.rest.size.y / 810;
    uint k = pool.objectOf(copy);
    return pool.pulled(m, placed(k, scale), eye(m.corner.rest.size));
}

GBufferOut deferredGbuf(ItemInput i)
{
    uint k = pool.objectOf(copy);
    float3 albedo;
    float shine;
    float glow;
    surfaceMaterial(k, i.uv, i.world, albedo, shine, glow);

    GBufferOut g;
    g.albedo = float4(albedo, shine);
    g.normal = float4(normalize(i.normal), glow);
    g.world = float4(i.world, 1);
    return g;
}

[CoversBox]
[Draw(shade: deferredShade, copies: deferredLightCopies)]
ItemVertex deferredLight(ItemVertex v) => v;

float4 deferredShade(ItemInput i)
{
    float scale = i.rest.size.y / 810;
    float4 albedoSample = gAlbedo[group.pixel];
    float4 normalSample = gNormal[group.pixel];
    float4 worldSample = gWorld[group.pixel];

    if (gbuffer == 4)
    {
        // 2x2 live G-buffer split: top-left Lit, top-right Albedo, bottom-left Normal, bottom-right World
        uint2 halfSize = max(uint2(i.rest.size * 0.5), uint2(1));
        uint2 quad = uint2(i.uv.x >= 0.5 ? 1 : 0, i.uv.y >= 0.5 ? 1 : 0);
        uint2 src = (group.pixel - quad * halfSize) * 2;
        float4 a = gAlbedo[src];
        float4 n = gNormal[src];
        float4 w = gWorld[src];
        float2 subUv = frac(i.uv * 2);
        if (quad.x == 0 && quad.y == 0)
            return float4(w.w > 0.5 ? shadeSurface(w.xyz, n.xyz, a.rgb, a.a, n.w, eye(i.rest.size), scale) : backdropColor(subUv), 1);
        if (quad.x == 1 && quad.y == 0)
            return float4(w.w > 0.5 ? a.rgb : float3(0.03), 1);
        if (quad.x == 0 && quad.y == 1)
            return float4(w.w > 0.5 ? normalize(n.xyz) * 0.5 + 0.5 : float3(0.03), 1);
        return float4(w.w > 0.5 ? saturate(w.xyz / (450 * scale) + 0.5) : float3(0.03), 1);
    }

    if (worldSample.w < 0.5)
    {
        if (gbuffer > 0)
            return float4(0.03, 0.03, 0.05, 1);
        return float4(backdropColor(i.uv), 1);
    }

    if (gbuffer == 1)
        return float4(albedoSample.rgb, 1);
    if (gbuffer == 2)
        return float4(normalize(normalSample.xyz) * 0.5 + 0.5, 1);
    if (gbuffer == 3)
        return float4(saturate(worldSample.xyz / (450 * scale) + 0.5), 1);

    float3 lit = shadeSurface(worldSample.xyz, normalSample.xyz, albedoSample.rgb, albedoSample.a, normalSample.w, eye(i.rest.size), scale);
    return float4(lit, 1);
}

// ---- Forward renderer: backdrop + direct multi-light geometry pass ----------------------

[CoversBox]
[Draw(shade: forwardSky, blend: mix, copies: forwardBgCopies)]
ItemVertex forwardBackdrop(ItemVertex v) => v;

float4 forwardSky(ItemInput i) => float4(backdropColor(i.uv), 1);

[MeshDraw(shade: forwardShade, counts: pool, copies: forwardGeoCopies)]
MeshPart forwardGeo(MeshPart m)
{
    float scale = m.corner.rest.size.y / 810;
    uint k = pool.objectOf(copy);
    return pool.pulled(m, placed(k, scale), eye(m.corner.rest.size));
}

float4 forwardShade(ItemInput i)
{
    uint k = pool.objectOf(copy);
    float3 albedo;
    float shine;
    float glow;
    surfaceMaterial(k, i.uv, i.world, albedo, shine, glow);
    float scale = i.rest.size.y / 810;
    float3 lit = shadeSurface(i.world, i.normal, albedo, shine, glow, eye(i.rest.size), scale);
    return float4(lit, 1);
}

// ---- HUD badge reading activeMode straight from GPU memory ------------------------------

[CoversBox]
[Draw(shade: drawBadge, blend: mix)]
ItemVertex badge(ItemVertex v)
{
    v.depth = -2000;
    return v;
}

float4 drawBadge(ItemInput i)
{
    if (!showBadge)
        return float4(0);

    float s = clamp(i.rest.size.y / 810, 0.55, 1.15);
    float2 px = i.uv * i.rest.size;
    float2 origin = float2(24, 24) * s;
    float2 pillSize = float2(248, 44) * s;
    float2 p = (px - origin - pillSize * 0.5) / s;
    if (abs(p.x) > 150 || abs(p.y) > 36)
        return float4(0);

    bool isDeferred = activeMode != 0;
    colour accent = isDeferred ? colours.gold : colours.cyan;

    colour c = colours.transparent;
    let pill = Box(float2(248, 44), 12).measured(p);
    c.paint(pill.filled(1.2), colour(0.05, 0.06, 0.1, 0.82));
    c.paint(pill.stroked(1.5, 1.2), colour(accent.rgb, 0.7));

    // Status dot
    c.paint(Circle(6).moved(float2(-102, 0)).filled(p, 1.2), accent);

    // Label text
    Text name = isDeferred ? text("GPU: DEFERRED") : text("GPU: FORWARD");
    c.paint(Label(name, 20).moved(float2(12, 0)).filled(p), colours.white);

    return c;
}

// ---- Graph schedule: zero CPU branching -------------------------------------------------

void graph()
{
    buildMeshes();
    updateLights();
    choose();
    next.run(armForward, armDeferred);
    deferredGeo(gAlbedo, gNormal, gWorld);
    deferredLight(frame);
    forwardBackdrop(frame);
    forwardGeo(frame);
    badge(frame);
}
