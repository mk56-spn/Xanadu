// Library tour: every surface in xanadu.surfaces, built into the mesh pool (Docs/render-graph.md
// "The mesh pool"). Shapes that only turn are built once into [Cached] pages and turned live by the
// draw; the three whose shape moves (a waving sheet, travelling terrain, a lumpy ball) are
// rebuilt each frame into plain pages. Each draw is one counted draw, a page a copy.
import xanadu;

const uint EACH = 16;                     // pages a 32 x 32 grid takes (mesh.pagesFor)
const uint KEPT = 9;
const uint LIVE = 3;
const uint KEPT_SHAPES[KEPT] = { 0, 1, 2, 3, 5, 6, 7, 10, 11 };
const uint LIVE_SHAPES[LIVE] = { 4, 8, 9 };

[Cached] block Meshes pool[KEPT * EACH];

block Meshes livePool[LIVE * EACH];

// Laid out for a quad 810 px tall; `scale` fits it to the real one.
Camera camera(float scale) { return Camera(1400 * scale).orbited(0, 0.25); }

// Where shape k sits, in pixels on the screen at depth 0.
float3 slot(uint k) => inGrid(k, uint2(4, 3), float2(330, 270));

Bezier3 spine() { return Bezier3(float3(-110, 60, 0), float3(-60, -140, -80), float3(60, 140, 80), float3(110, -60, 0)); }
Bezier vase() { return Bezier(float2(40, -90), float2(130, -40), float2(10, 40), float2(70, 90)); }
Waving<Sheet> flag() { return Sheet(float2(240, 170)).waving(18, 1.5, time); }
Terrain land() { return Terrain(float2(280, 240), 70, 90, time * 60); }

/// Shape k's turn and place, set by the draw every frame: a cached shape still moves.
Placement3 placed(uint k, float scale)
{
    float3 spin = float3(0.25, time * 0.5, 0);
    float3 sway = float3(0.2, sin(time * 0.5) * 0.5, 0);
    Placement3 p;
    p.offset = (slot(k) + (k == 8 ? float3(0, 40, 0) : float3(0))) * scale;
    p.angles = k == 1 ? float3(1.1, time * 0.5, 0)
             : k == 4 ? float3(0.3, sin(time) * 0.6, 0)
             : k == 6 || k == 7 ? sway
             : k == 8 ? float3(0.45, 0, 0)
             : k == 11 ? float3(0.5, time * 0.7, time * 0.3)
             : spin;
    p.scale = scale;
    return p;
}

/// Built once: these only turn.
system make each i < KEPT * EACH * 128 in groups of 128 writes pool
{
    MeshPage p = pool.page(i, EACH);
    uint k = KEPT_SHAPES[p.object];
    p.object = k;
    uint2 cells = uint2(32);
    switch (k)
    {
        case 0: pool.grid(Sphere(100), p, cells); break;
        case 1: pool.grid(Torus(85, 30), p, cells); break;
        case 2: pool.grid(Cylinder(70, 170), p, cells); break;
        case 3: pool.grid(Cylinder(85, 170, 0, 1), p, cells); break;
        case 5: pool.grid(vase().lathed(), p, cells); break;
        case 6: pool.grid(spine().ribbon(50, 1), p, cells); break;
        case 7: pool.grid(spine().tube(22, 0.3), p, cells); break;
        case 10: pool.grid(Sphere(100), p, cells); break;
        default: pool.grid(Torus(80, 34), p, cells); break;
    }
}

/// Built every frame: their shape moves.
system remake each i < LIVE * EACH * 128 in groups of 128 writes livePool
{
    MeshPage p = livePool.page(i, EACH);
    uint k = LIVE_SHAPES[p.object];
    p.object = k;
    uint2 cells = uint2(32);
    switch (k)
    {
        case 4: livePool.grid(flag(), p, cells); break;
        case 8: livePool.grid(land(), p, cells); break;
        default: livePool.grid(Sphere(95).lumpy(16, 60, time * 0.5), p, cells); break;
    }
}

system shown launch grid(KEPT * EACH, 1) cell page each meshlet m (128 corners, 128 triangles) counts pool.counts() reads pool
{
    float scale = m.corner.rest.size.y / 810;
    m = pool.pulled(m, placed(pool.objectOf(copy), scale), camera(scale));
    raster m

    each fragment ItemInput f
    {
        merge kept(f) into frame;
    }
}

system moving launch grid(LIVE * EACH, 1) cell page each meshlet m (128 corners, 128 triangles) counts livePool.counts() reads livePool
{
    float scale = m.corner.rest.size.y / 810;
    m = livePool.pulled(m, placed(livePool.objectOf(copy), scale), camera(scale));
    raster m

    each fragment ItemInput f
    {
        merge live(f) into frame;
    }
}

float4 kept(ItemInput i) { return look(i, pool.objectOf(copy)); }
float4 live(ItemInput i) { return look(i, livePool.objectOf(copy)); }

float4 look(ItemInput i, uint k)
{
    float scale = i.rest.size.y / 810;
    colour base = colours.oklch(0.7, 0.13, float(k) / 12);
    // Something painted on in uv, so the shaping shows.
    base.paint(Checker(1.0 / 8).filled((i.uv - 0.5) * float2(2, 1), 0.01) * 0.35, colours.white);
    if (k == 8)
        base = colours.inferno(0.3 + 0.7 * saturate(-land().local(i.uv).y / 140 + 0.3));
    if (k != 10)
        return mesh.lit(i, camera(scale), base);

    // Cel shading: the light cut into three flat bands.
    float3 toEye = normalize(camera(scale).eye - i.world);
    float3 n = normalize(i.normal);
    n = dot(n, toEye) < 0 ? -n : n;
    float3 key = normalize(float3(-0.5, -0.8, -0.6));
    return colour(base.rgb * (0.3 + 0.7 * lights.toon(n, key, 3)) + lights.rim(n, toEye, 4) * 0.4, 1);
}
