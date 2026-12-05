// Library tour: more 3D from xanadu.surfaces, built into the mesh pool: tubes along a spline and a
// helix, superquadrics from cube to star, a Bézier patch, two morphs, and a 2D spline on a
// flat sheet. Shapes that only turn are built once ([Cached]); the morphs change shape every
// frame, so they are rebuilt each frame into plain pages.
import xanadu;

const uint EACH = 16;                     // pages a 32 x 32 grid takes (mesh.pagesFor)
const uint KEPT = 10;
const uint LIVE = 2;
const uint KEPT_SHAPES[KEPT] = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 11 };
const uint LIVE_SHAPES[LIVE] = { 9, 10 };

[Cached] block Meshes pool[KEPT * EACH];

block Meshes livePool[LIVE * EACH];

// Laid out for a quad 810 px tall; `scale` fits it to the real one.
Camera camera(float scale) { return Camera(1400 * scale).orbited(0, 0.3); }
float3 slot(uint k) => inGrid(k, uint2(4, 3), float2(330, 270));

Spline3 path()
{
    Spline3 p = {};
    p.add(float3(-120, 40, 0)); p.add(float3(-60, -60, 60)); p.add(float3(0, 50, -40));
    p.add(float3(60, -50, 40)); p.add(float3(120, 30, 0));
    return p;
}

/// Shape k's turn and place, set by the draw every frame.
Placement3 placed(uint k, float scale)
{
    float3 sway = float3(0.2, sin(time * 0.5) * 0.4, 0);
    Placement3 p;
    p.offset = slot(k) * scale;
    p.angles = k == 0 || k == 2 ? sway
             : k == 8 ? float3(0.5, sin(time * 0.5) * 0.6, 0)
             : k == 9 ? float3(0.2, time * 0.3, 0)
             : k == 11 ? float3(0)
             : float3(0.3, time * 0.5, 0);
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
        case 0: pool.grid(path().tube(16, 0.4), p, cells); break;
        case 1: pool.grid(Helix(60, 200, 3).tube(12), p, cells); break;
        case 2: pool.grid(path().ribbon(40, 1.5), p, cells); break;
        case 3: pool.grid(Helix(70, 160, 1.5).ribbon(30, 3), p, cells); break;
        case 4: pool.grid(Superquadric(100, 0.15, 0.15), p, cells); break;
        case 5: pool.grid(Superquadric(100, 1, 0.3), p, cells); break;
        case 6: pool.grid(Superquadric(100, 2, 2), p, cells); break;
        case 7: pool.grid(Superquadric(95, 3, 3), p, cells); break;
        case 8: pool.grid(Patch(float2(240, 200)).raised(1, 1, float3(0, 0, -150)).raised(2, 2, float3(0, 0, 120)).raised(3, 0, float3(0, 0, -80)),
                    p, cells); break;
        default: pool.grid(Sheet(float2(260, 200)), p, cells); break;
    }
}

/// Built every frame: a sheet folding into a ball, a cylinder into a ring.
system remake each i < LIVE * EACH * 128 in groups of 128 writes livePool
{
    MeshPage p = livePool.page(i, EACH);
    uint k = LIVE_SHAPES[p.object];
    p.object = k;
    uint2 cells = uint2(32);
    if (k == 9)
        livePool.grid(Sheet(float2(260, 200)).morphed(Sphere(100), sin01(time * 1.5)), p, cells);
    else
        livePool.grid(Cylinder(70, 180).morphed(Torus(80, 30).turned(float3(PI / 2, 0, 0)), sin01(time)), p, cells);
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
    // The flat sheet stays 2D: a spline drawn through five points, with its points.
    if (k == 11)
    {
        float2 p = (i.uv - 0.5) * float2(260, 200);
        colour c = colours.midnightBlue.withAlpha(0.9);
        let s = Spline(4).added(float2(-110, 60)).added(float2(-50, -70)).added(float2(10, 40)).added(float2(60, -60)).added(float2(110, 20));
        c.paint(s.filled(p), colours.gold);
        for (int n = 0; n < 5; n++)
            c.paint(Circle(6).moved(s.points[n]).stroked(p, 2), colours.white);
        return c;
    }

    float scale = i.rest.size.y / 810;
    colour base = colours.oklch(0.72, 0.13, float(k) / 12);
    base.paint(Checker(1.0 / 8).filled((i.uv - 0.5) * float2(2, 1), 0.01) * 0.3, colours.white);
    return mesh.lit(i, camera(scale), base);
}
