// The visibility buffer (xanadu.vis) on the GPU world: two geometry kinds by two materials, every
// pair on screen. A Slab is a box and a Leaf a card swaying in the wind, cut to a leaf's shape
// where it is drawn (its `covers`); Stone and Paint are the materials, any tag. The kinds' mesh
// draws write only depth and ids; each material is a pass over the tiles showing it, rebuilding
// the triangle there from the kind's own corners. Nothing rides from raster to material but the id.
import xanadu;

static const uint SLABS = 9;
static const uint LEAVES = 24;
static const uint MOST = 64;            // clusters a frame: one meshlet an entity here
static const float FLOOR = 140;         // the floor's top, y down

/// Where a thing stands and how big it is: its middle, its size, its turn about the up axis.
[Component]
struct Spot
{
    float3 at;
    float turn;
    float3 size;
    float pad;
};

/// How fast it turns, radians a second.
[Component]
struct Spin { float rate; };

/// The colour Paint shows it in.
[Component]
struct Hue { float4 rgba; };

[Tag] struct Stone {};
[Tag] struct Paint {};

/// A point of a thing's own space, in the world: turned, then moved.
float3 placed(Spot s, float3 own) => s.at + rotate3(own, float3(0, s.turn, 0));

/// A box: six faces of four corners each, so every face keeps its own normal.
[Tag]
struct Slab : IGeometry
{
    static uint meshlets(Entity e) { return 1; }
    static uint2 counts(Entity e, uint m) { return uint2(24, 12); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        Spot s = world.get<Spot>(e);
        uint face = k / 4, j = k % 4;
        float3 n = face == 0 ? float3(1, 0, 0) : face == 1 ? float3(-1, 0, 0) : face == 2 ? float3(0, 1, 0)
            : face == 3 ? float3(0, -1, 0) : face == 4 ? float3(0, 0, 1) : float3(0, 0, -1);
        float3 a = abs(n.y) > 0.5 ? float3(1, 0, 0) : float3(0, 1, 0);
        float3 b = cross(n, a);
        float2 uv = float2(j & 1, j >> 1);
        float3 own = (n + a * (uv.x * 2 - 1) + b * (uv.y * 2 - 1)) * s.size * 0.5;
        MeshVertex v;
        v.position = placed(s, own);
        v.normal = rotate3(n, float3(0, s.turn, 0));
        v.u = uv.x;
        v.v = uv.y;
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t)
    {
        uint q = (t / 2) * 4;
        return t % 2 == 0 ? uint3(q, q + 1, q + 3) : uint3(q, q + 3, q + 2);
    }

    static bool covers(Entity e, uint m, float2 uv) { return true; }
    static bool shows(Entity e) { return true; }
};

/// A leaf card: four corners swaying round its stem, the leaf cut out of it where it is drawn.
[Tag]
struct Leaf : IGeometry
{
    static uint meshlets(Entity e) { return 1; }
    static uint2 counts(Entity e, uint m) { return uint2(4, 2); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        Spot s = world.get<Spot>(e);
        float2 uv = float2(k & 1, k >> 1);
        float sway = sin(time * 1.7 + e.random(3) * TAU) * 0.35 * uv.y;
        float3 own = float3((uv.x - 0.5) * s.size.x, -uv.y * s.size.y, 0);
        own = rotate3(own, float3(sway, 0, sway * 0.5));
        MeshVertex v;
        v.position = placed(s, own);
        v.normal = rotate3(float3(0, 0, -1), float3(sway, s.turn, sway * 0.5));
        v.u = uv.x;
        v.v = uv.y;
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint t) { return t == 0 ? uint3(0, 1, 3) : uint3(0, 3, 2); }

    /// A leaf: two arcs meeting at the stem and the tip, a notch at the stem.
    static bool covers(Entity e, uint m, float2 uv)
    {
        float2 p = float2((uv.x - 0.5) * 2, uv.y);
        float width = sin(uv.y * PI) * 0.9;
        return abs(p.x) < width && !(uv.y < 0.12 && abs(p.x) < 0.08);
    }

    static bool shows(Entity e) { return true; }
};

export struct Geometries : IGeometries = vis.Kinds<Slab, Leaf>;
export struct Materials : IMaterials = vis.Tags<Stone, Paint>;

[Size(MOST)] Clusters clusters;
[Size(MOST)] Drawn<Slab> slabs;
[Size(MOST)] Drawn<Leaf> leaves;
[Size(32400)] TileLists tiles;            // 8 x 8 tiles of a 1920 x 1080 box, each material's
[Size(2)] Commands work;                   // a material pass a command, over its tiles

[Clear(1e30)] Image<float> depth;
Image<uint> ids;
Image<float4> shown;

Stored<uint> made;

Camera eye(float2 size) => Camera(1000, size.y * 0.9).orbited(time * 0.15, 0.32);

Visibility seen() => Visibility(depth, ids);

/// Once: a floor, a ring of boxes and a tree of leaves round them.
[System(Init, over: 1 + SLABS + LEAVES)]
void make(uint i)
{
    if (made != 0)
        return;
    Entity e = world.spawn();
    if (e.isNone)
        return;
    Spot s = {};
    if (i == 0)
    {
        s.at = float3(0, FLOOR + 10, 0);
        s.size = float3(900, 20, 900);
        world.set(e, s);
        world.tag<Slab>(e);
        world.material<Stone>(e);
        return;
    }

    if (i <= SLABS)
    {
        float a = float(i) * TAU / SLABS;
        float h = 60 + e.random(1) * 140;
        s.at = float3(cos(a) * 300, FLOOR - h * 0.5, sin(a) * 300);
        s.size = float3(70, h, 70);
        s.turn = a;
        world.set(e, s);
        world.set(e, Spin(0.3 + e.random(2)));
        world.set(e, Hue(float4(colours.oklch(0.7, 0.15, e.random(4)).rgb, 1)));
        world.tag<Slab>(e);
        if (i % 2 == 0) world.material<Stone>(e); else world.material<Paint>(e);
        return;
    }

    float a = e.random(5) * TAU, r = 40 + e.random(6) * 110;
    s.at = float3(cos(a) * r, FLOOR - 60 - e.random(7) * 220, sin(a) * r);
    s.size = float3(60, 110, 0);
    s.turn = a + PI * 0.5;
    world.set(e, s);
    world.set(e, Hue(float4(colours.oklch(0.62, 0.17, 0.36 + e.random(8) * 0.08).rgb, 1)));
    world.tag<Leaf>(e);
    if (i % 5 == 0) world.material<Stone>(e); else world.material<Paint>(e);
}

[System(Init, 1, over: 1)]
void done(uint i) => made = 1;

[System(Sim)]
void spin(Spin r, inout Spot s) { s.turn += r.rate * dt; }

[MeshDraw(shade: slabSeen, counts: slabCounts, copies: slabs)]
MeshPart slabDrawn(MeshPart m) => slabs.drawn(m, clusters, eye(m.corner.rest.size));
uint2 slabCounts() => slabs.counts(clusters);
IdTexels slabSeen(ItemInput i) => slabs.seen(i, clusters);

[MeshDraw(shade: leafSeen, counts: leafCounts, copies: leaves)]
MeshPart leafDrawn(MeshPart m) => leaves.drawn(m, clusters, eye(m.corner.rest.size));
uint2 leafCounts() => leaves.counts(clusters);
IdTexels leafSeen(ItemInput i) => leaves.seen(i, clusters);

/// Where nothing is: the sky.
[Pixels]
void sky(ItemInput i, Canvas canvas) { shown[group.pixel] = float4(lerp(float3(0.05, 0.07, 0.12), float3(0.16, 0.15, 0.2), i.uv.y), 1); }

/// Which tiles each material shows in.
[Pixels]
void classified(ItemInput i, Canvas canvas) { tiles.classify(seen(), clusters); }

/// Stone: grey, checkered by its uv, whichever kind it is on.
[Pixels]
void stone(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<Stone>(canvas);
    if (!t.inside)
        return;
    Camera camera = eye(canvas.size);
    Seen s = seen().at(t.pixel, camera, t.centred);
    VisPoint p = s.on<Stone>(clusters);
    if (!p.found)
        return;
    float check = Checker(0.25).filled(p.uv - 0.5, 0.01);
    colour c = colour(lerp(float3(0.42, 0.42, 0.45), float3(0.6, 0.59, 0.56), check), 1);
    shown[t.pixel] = Lighting().deferred(s, Surface(p.normal, c), camera, Unshadowed());
}

/// Paint: the entity's own Hue, glossy.
[Pixels]
void paint(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<Paint>(canvas);
    if (!t.inside)
        return;
    Camera camera = eye(canvas.size);
    Seen s = seen().at(t.pixel, camera, t.centred);
    VisPoint p = s.on<Paint>(clusters);
    if (!p.found)
        return;
    Hue h = world.get<Hue>(p.entity);
    shown[t.pixel] = Lighting().deferred(s, Surface(p.normal, Material(colour(h.rgba.rgb, 1), 60)), camera, Unshadowed());
}

/// Each frame, once the world has moved: every kind's entities into the frame's clusters.
[System(Geometry)]
void listing()
{
    clusters.cleared();
    slabs.emptied();
    leaves.emptied();
    slabs.listed(world, clusters);
    leaves.listed(world, clusters);
}

void graph()
{
    slabDrawn(depth, ids);
    leafDrawn(depth, ids);
    sky();
    tiles.unclassified();
    classified();
    tiles.queued(work);
    work.run(stone, paint);
    present(shown);
}
