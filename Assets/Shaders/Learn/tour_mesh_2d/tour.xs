// Library tour: 2D things made 3D (xanadu.mesh), built into the mesh pool: library shapes
// raised as reliefs, a spline spun into a goblet, a spline stood up as a wall. Shapes that
// only turn are built once ([Cached]); the turning star, the ticking digits and the swinging
// arrow change shape, so they are rebuilt each frame into plain pages.
import xanadu;

const uint2 CELLS = uint2(48, 32);
const uint EACH = 24;                     // pages a 48 x 32 grid takes (mesh.pagesFor)
const uint KEPT = 6;
const uint LIVE = 3;
const uint KEPT_SHAPES[KEPT] = { 1, 3, 4, 5, 6, 7 };
const uint LIVE_SHAPES[LIVE] = { 0, 2, 8 };

[Cached] block Meshes pool[KEPT * EACH];

block Meshes livePool[LIVE * EACH];

// Laid out for a quad 810 px tall; `scale` fits it to the real one.
Camera camera(float scale) { return Camera(1400 * scale).orbited(0, 0.35); }
float3 slot(uint k) => inGrid(k, uint2(3, 3), float2(420, 270));

Spline goblet()
{
    // x out from the axis, y down: rim, bowl, stem, foot.
    return Spline().added(float2(70, -100)).added(float2(60, -40)).added(float2(12, 10)).added(float2(10, 60)).added(float2(60, 100));
}

Spline wall() { return Spline().added(float2(-140, 30)).added(float2(-60, -40)).added(float2(20, 40)).added(float2(140, -20)); }

/// Shape k's turn and place, set by the draw every frame.
Placement3 placed(uint k, float scale)
{
    Placement3 p;
    p.offset = slot(k) * scale;
    p.angles = k == 3 ? float3(0.25, time * 0.5, 0)
             : k == 4 ? float3(0.6, time * 0.4, 0)
             : float3(0.6, sin(time * 0.6) * 0.5, 0);
    p.scale = scale;
    return p;
}

/// Built once: these only turn.
system make each i < KEPT * EACH * 128 in groups of 128 writes pool
{
    MeshPage p = pool.page(i, EACH);
    uint k = KEPT_SHAPES[p.object];
    p.object = k;
    float2 size = float2(300, 200);
    switch (k)
    {
        case 1: pool.grid(Heart(150).relief(size, 40, 30), p, CELLS); break;
        case 3: pool.grid(goblet().lathed(), p, CELLS); break;
        case 4: pool.grid(wall().extruded(120), p, CELLS); break;
        case 5: pool.grid(Truchet(60, 14).relief(size, 18, 8), p, CELLS); break;
        case 6: pool.grid(Circle(60).hollowed(14).or(Box(float2(20, 160), 8)).relief(size, 30, 12), p, CELLS); break;
        default: pool.grid(Hexagons(70, 8).relief(size, 20, 6), p, CELLS); break;
    }
}

/// Built every frame: their shapes move.
system remake each i < LIVE * EACH * 128 in groups of 128 writes livePool
{
    MeshPage p = livePool.page(i, EACH);
    uint k = LIVE_SHAPES[p.object];
    p.object = k;
    float2 size = float2(300, 200);
    switch (k)
    {
        case 0: livePool.grid(Star(5, 80, 0.5).rotated(time * 0.3).relief(size, 30, 16), p, CELLS); break;
        case 2: livePool.grid(Digits(floor(time) % 100, 110, 22, 2).relief(size, 25, 10), p, CELLS); break;
        default: livePool.grid(Arrow(220, 40, 70).rotated(sin(time) * 0.4).relief(size, 30, 14), p, CELLS); break;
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
    // Raised parts gold, the sheet underneath grey: the height above the sheet, in its own space.
    float raised = saturate(-placed(k, scale).toLocal(i.world).z / 12);
    colour base = k == 3 || k == 4 ? colours.oklch(0.7, 0.12, float(k) / 9) : colours.lightSlateGray.mixed(colours.gold, raised);
    return mesh.lit(i, camera(scale), base, 50);
}
