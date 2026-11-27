// Level of detail picked in the task stage. Sixteen objects in a ring are each built three times,
// as 32, 16 and 8 cell grids, every level its own pages in the pool. The draw's task stage weighs
// every page and launches it only when its level is the one its object's size on screen asks for
// (camera.across) and the camera sees it (pool.sees): near objects show their finest grid, far ones
// their coarsest, and nothing is chosen on the CPU or in a pass. `tint` colours each level apart.
import xanadu;

static const uint OBJECTS = 16;
static const uint LEVELS = 3;
static const uint MOST = 16;                         // pages the finest level takes (a 32 x 32 grid)
static const uint PAGES = OBJECTS * LEVELS * MOST;   // room enough if every level were the finest
static const float RADIUS = 80;                      // every object's reach round its middle
static const float2 VIEW = float2(960, 540);         // half the view the camera sees: the 1920 x 1080 stage

/// Turns a second round the ring.
[Default(0.1)] uniform float spin;
/// Pixels across an object must cover to show its finest level; half of it, its middle one.
[Default(260)] uniform float fine;
/// Colour each level apart: finest gold, middle teal, coarsest violet.
[Default(1)] uniform int tint;

[Cached] [Size(PAGES)] Meshes pool;

Camera camera() { return Camera(900).orbited(time * spin, 0.25); }

/// The cells across level l: 32, 16, 8.
uint cellsAt(uint l) { return 32u >> l; }

/// Object k round the ring.
Placement3 placed(uint k)
{
    float a = k * TAU / OBJECTS;
    Placement3 p;
    p.offset = float3(sin(a), 0, cos(a)) * 420;
    p.angles = float3(0.4, time * 0.6 + k, 0);
    p.scale = 1;
    return p;
}

/// The level object k shows at: by how many pixels across it covers.
uint levelOf(uint k)
{
    float pixels = camera().across(placed(k).offset, RADIUS);
    return pixels >= fine ? 0 : pixels >= 0.5 * fine ? 1 : 2;
}

[Pass(1, over: 1)]
void restart(uint i) { pool.clear(); }

/// Pool object o is object o / LEVELS at level o % LEVELS.
[Pass(64, over: OBJECTS * LEVELS)]
void claim(uint o) { pool.place(o, pool.take(mesh.pagesFor(uint2(cellsAt(o % LEVELS))))); }

[Pass(128, over: OBJECTS * LEVELS * MOST * 128)]
void make(uint i)
{
    MeshPage p = pool.taken(i, MOST);
    uint2 cells = uint2(cellsAt(p.object % LEVELS));
    if (p.thread >= mesh.pagesFor(cells) * mesh.PAGE)
        return;
    if (p.object / LEVELS % 2 == 0)
        pool.grid(Sphere(RADIUS), p, cells);
    else
        pool.grid(Torus(RADIUS - 26, 26), p, cells);
}

[Pass(64, over: PAGES)]
void bounds(uint i)
{
    if (i < pool.used)
        pool.bound(i);
}

/// Page `copy` drawn when its level is its object's and the camera sees it.
uint shows()
{
    if (copy >= pool.used)
        return 0;
    uint o = pool.objectOf(copy);
    return o % LEVELS == levelOf(o / LEVELS) && pool.sees(copy, placed(o / LEVELS), camera(), VIEW) ? 1 : 0;
}

uint2 parts() { return pool.counts(); }

[OneSided]
[MeshDraw(128, 128, shade: paint, counts: parts, task: shows, copies: PAGES)]
MeshPart shown(MeshPart m) { return pool.pulled(m, placed(pool.objectOf(copy) / LEVELS), camera()); }

float4 paint(ItemInput i)
{
    uint o = pool.objectOf(copy), k = o / LEVELS, l = o % LEVELS;
    colour base = tint != 0 ? (l == 0 ? colours.gold : l == 1 ? colours.teal : colours.violet) : colours.oklch(0.72, 0.12, float(k) / OBJECTS);
    return mesh.lit(i, camera(), base);
}

void graph()
{
    restart();
    claim();
    make();
    bounds();
    shown(frame);
}
