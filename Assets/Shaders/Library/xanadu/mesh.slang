// xanadu.mesh: meshes in pools. A generator (a system calling pool.grid or pool.list) builds a surface
// (xanadu.surfaces) or a list of triangles into the pool, pages of triangles in buffers; one mesh
// draw pulls every page's corners and places them through a camera (pool.pulled, 3D) or flat on
// the item (pool.flat, 2D). "The pool" below has the whole of it. Space and the camera are
// xanadu.space's.
//
// Each corner carries its depth, so where a surface overlaps itself (a torus seen edge-on, a
// tight tube, hills in front of hills) the nearest part wins per pixel, and a closed
// surface's far side is hidden by its near side. A draw's shade gets the world point and
// normal (i.world, i.normal) to light by (mesh.lit).
//
// Shapes in shade still draw on the surface: i.uv is the surface's own, so
// Checker(0.08).filled(i.uv) is painted on the sphere.
module mesh;
import xanadu.math;
import xanadu.stage;
import xanadu.colour;
import xanadu.curve;
import xanadu.noise;
import xanadu.shape;
import xanadu.store;
import xanadu.space;
import xanadu.surfaces;
import xanadu.bends;

// ---- The pool: meshes built once, drawn by one draw ------------------------------------
//
// A stack keeps its meshes in a pool of pages (meshlets): each page holds up to mesh.PAGE
// corners and mesh.PAGE triangles of one object, its triangles three corner numbers inside the
// page. A generator is a system writing pages; on [Cached] pools it runs only when the
// material's values move, so a mesh is built once and every frame only draws it. One meshlet
// system shows every page, a page a workgroup: each corner placed once, the page's own counts:
//
//     const uint PAGES = 2 * 16;                         // two objects, a 32 x 32 grid each (mesh.pagesFor)
//     [Cached] block Meshes pool[PAGES];
//
//     system build each i < PAGES * 128 in groups of 128
//     {
//         MeshPage p = pool.page(i, 16);                 // which object, its thread, its first page
//         if (p.object == 0) pool.grid(Sphere(100), p, uint2(32));
//         else pool.grid(Torus(90, 30), p, uint2(32));
//     }
//
//     system shown launch grid(PAGES, 1) cell page each meshlet m (128 corners, 128 triangles) counts pool.counts()
//     {
//         m = pool.pulled(m, placed(pool.objectOf(copy)), camera());
//         raster m
//         each fragment ItemInput f { merge look(f) into frame; }
//     }
//
//     float4 look(ItemInput i) => colour(mesh.lit(i, camera(), colours.gold), 1);
//
// The same pool has two front doors: pool.pulled for 3D (a placement and a camera, lit from
// the world point and normal it hands the shade) and pool.flat for 2D (x and y in pixels on
// the item, z the layer, no camera, unlit). A mesh whose shape moves every frame (an ocean, a
// waving flag) is built into a pool without [Cached] instead and rebuilt each frame; one that only
// turns or moves stays cached and is placed by the draw.

/// One corner in the pool: where it sits in its object's own space, which way it faces, its uv.
public struct MeshVertex
{
    public float3 position;
    public float u;
    public float3 normal;
    public float v;

    /// Its uv on the surface it was built from.
    public property float2 uv => float2(u, v);
};

/// One page of the pool: whose it is, how many of its triangles and corners are used, and its bounds
/// in the object's own space (pool.bound works them out): a ball round its corners, and the cone its
/// triangles face within (axis, and cutoff 1 when they face every way).
public struct Meshlet
{
    public uint object;
    public uint triangles;
    public uint corners;
    public uint pad;
    public float3 centre;
    public float radius;
    public float3 axis;
    public float cutoff;
};

/// Any list of triangles, for pool.list: how many, and each corner of each.
public interface ITriangles
{
    /// How many triangles it has.
    public uint count();
    /// Corner k (0, 1 or 2) of triangle t.
    public MeshVertex corner(uint t, uint k);
};

/// Triangles as three corners each, one after another: [Host] or built lists of MeshVertex.
public struct CornerList : ITriangles
{
    public List<MeshVertex> corners;
    public uint triangles;

    public __init(List<MeshVertex> corners, uint triangles) { this.corners = corners; this.triangles = triangles; }
    public uint count() => triangles;
    public MeshVertex corner(uint t, uint k) => corners[t * 3 + k];
};

/// Triangles as three corner numbers each into a list of corners, as model files keep them.
public struct IndexedList : ITriangles
{
    public List<MeshVertex> vertices;
    public List<uint> indices;
    public uint triangles;

    public __init(List<MeshVertex> vertices, List<uint> indices, uint triangles)
    {
        this.vertices = vertices;
        this.indices = indices;
        this.triangles = triangles;
    }
    public uint count() => triangles;
    public MeshVertex corner(uint t, uint k) => vertices[indices[t * 3 + k]];
};

public extension ItemVertex
{
    /// Folded away: every corner of a triangle a page doesn't use lands on one point, so it
    /// draws nothing.
    [mutating] public void fold()
    {
        position = rest.position;
        depth = 0.0;
    }
}


public namespace mesh
{
    /// Whether the pixel's triangle faces the screen as it was built: false where a bend turned
    /// it over (a page curling, a card turning round), so its back can be painted apart.
    public bool facing()
    {
        return frontFacing;
    }

    /// The triangles' edges at `uv` on a grid `cells` across and down, `width` screen pixels wide:
    /// each cell's sides and the diagonal that splits it into two triangles. Paint it on to see
    /// the mesh a surface is made of (the generator's cells, mesh.grid).
    public float wireframe(float2 uv, float2 cells = float2(96.0, 54.0), float width = 1.0)
    {
        float2 g = uv * cells;
        float2 f = frac(g);
        float2 w = max(fwidth(g), float2(1e-5)) * width;
        float2 edge = min(f, 1.0 - f) / w;
        // The diagonal from a cell's top left to its bottom right, as the grid cuts its triangles.
        float diag = abs(f.x - f.y) / max(length(w) * 0.7071, 1e-5);
        float d = min(min(edge.x, edge.y), diag);
        return 1.0 - smoothstep(0.5, 1.0, d);
    }

    /// Corners and triangles a page holds; a draw of the pool uses `each meshlet (128 corners, 128 triangles)`, a page a workgroup.
    public static const uint PAGE = 128;
    /// Cells across and down a page of a grid holds (9 × 9 corners, 128 triangles).
    public static const uint PATCH = 8;

    /// How many pages a grid of `cells` across and down takes: a page every 8 × 8 cells.
    public uint pagesFor(uint2 cells)
    {
        uint2 n = (cells + PATCH - 1) / PATCH;
        return n.x * n.y;
    }

    /// Triangles a page of a triangle list holds: each its own three corners (pool.list).
    public static const uint LISTED = 42;

    /// How many pages a list of `triangles` takes.
    public uint pagesForTriangles(uint triangles) => (triangles + LISTED - 1) / LISTED;

    /// `base` lit at a pool draw's pixel as `lit` lights a surface (the studio's key, fill, sheen
    /// and rim), from the world point and normal its vertex stage handed on. Two-sided.
    public colour lit(ItemInput i, Camera camera, colour base, float shininess = 40.0)
    {
        SurfacePoint s;
        s.position = i.world;
        s.normal = normalize(i.normal);
        return lights.studio(s, camera.eye, base, shininess);
    }
}

/// Which object thread `i` of a pool's build works on, when each object takes `each` pages:
/// its thread within that object and its first page (Meshes.page).
public struct MeshPage
{
    public uint object;
    public uint thread;
    public uint first;
};

/// A stack's mesh pool, built into and drawn from: `block Meshes pool[n];` (n pages) (with [Cached] to
/// build it only when the values move). Its corners, triangles and pages are its own, and so is its
/// book: the pages taken so far (what counted draws draw), then each object's first page.
[Block(most)]
public struct Meshes
{
    public uint most;
    [Size(most * 128)] public List<MeshVertex> corners;
    [Size(most * 128)] public List<uint> triangles;
    [Size(most)] public List<Meshlet> pages;
    [Copies] [Size(1 + most)] public List<uint> book;

    // ---- pages taken as needed: objects of any size, packed one after another ----
    //
    //     pool.rebuild(claim, build);                                     // pages back, claim, build, bounds
    //     system claim each o < OBJECTS { pool.place(o, pool.take(mesh.pagesFor(cellsOf(o)))); }
    //     system build each i < OBJECTS * MOST * 128 in groups of 128 { MeshPage p = pool.taken(i, MOST); … }
    //     system shown each page < pool each meshlet m (128 corners, 128 triangles) counts pool.counts() { … }

    /// Gives every page back: run it alone in a pass before the claims (pool.restart() is that pass).
    public void clear() => book[0] = 0;

    /// The pages taken so far.
    public property uint used => min(book[0], most);

    /// Takes `count` pages one after another and returns the first; past the pool's end
    /// (most), nothing is built there.
    public uint take(uint count)
    {
        uint first;
        InterlockedAdd(book[0], count, first);
        return first;
    }

    /// Notes that `object`'s pages start at `first`, for the builders (firstOf).
    public void place(uint object, uint first) => book[1 + object] = first;

    /// Where `object`'s pages start, as place noted it.
    public uint firstOf(uint object) => book[1 + object];

    /// Thread `i` of a build where each object takes up to `each` pages, from the first it took.
    public MeshPage taken(uint i, uint each)
    {
        MeshPage p = page(i, each);
        p.first = firstOf(p.object);
        return p;
    }

    // ---- bounds and culling: draw only the pages a camera sees ----
    //
    // The draw's task stage weighs every page and launches the ones the camera sees:
    //
    //     (pool.rebuild ran pool.bounds after building)
    //     uint seen(Cell page) => pool.sees(page.index, placed(pool.objectOf(page.index)), camera(), VIEW) ? 1 : 0;
    //     system shown launch grid(PAGES, 1) cell page count seen(page) each meshlet m (128 corners, 128 triangles) counts pool.counts()
    //     {
    //         m = pool.pulled(m, placed(pool.objectOf(copy)), camera());
    //         raster m
    //         each fragment ItemInput f { merge lit(f) into frame; }
    //     }

    /// Works out page `n`'s bounds from its corners: a ball round them, and the cone its triangles
    /// face within. Run it a thread a page, after the pages are built (pool.bounds() is that pass).
    public void bound(uint n)
    {
        if (n >= most)
            return;
        Meshlet m = pages[n];
        uint base = n * mesh.PAGE;
        float3 low = float3(1e30), high = float3(-1e30);
        for (uint k = 0; k < m.corners; k++)
        {
            low = min(low, corners[base + k].position);
            high = max(high, corners[base + k].position);
        }
        float3 centre = (low + high) * 0.5;
        float radius = 0.0;
        float3 sum = float3(0.0);
        for (uint k = 0; k < m.corners; k++)
        {
            radius = max(radius, length(corners[base + k].position - centre));
            sum += corners[base + k].normal;
        }
        float3 axis = length(sum) > 1e-6 ? normalize(sum) : float3(0.0, 0.0, -1.0);
        float least = 1.0;
        for (uint k = 0; k < m.corners; k++)
            least = min(least, dot(axis, normalize(corners[base + k].normal + float3(1e-9))));
        m.centre = centre;
        m.radius = radius;
        m.axis = axis;
        // Facing within the cone's half angle: cut off by its sine; a cone of 90° or more faces every way.
        m.cutoff = least > 0.0 ? sqrt(1.0 - least * least) : 1.0;
        pages[n] = m;
    }

    /// Whether page `n`, its object placed by `placed`, shows through `camera` in a view `halfView`
    /// pixels each way from the centre: in front of the camera and on screen, and with `oneSided` its
    /// triangles not all facing away.
    public bool sees(uint n, Placement3 placed, Camera camera, float2 halfView, bool oneSided = false)
    {
        if (n >= used && used > 0 || n >= most)
            return false;
        Meshlet m = pages[n];
        if (m.triangles == 0)
            return false;
        float3 centre = placed.toWorld(m.centre);
        float radius = m.radius * placed.scale;
        float ahead = camera.depth(centre);
        if (ahead + radius <= 1.0)
            return false;
        float near = max(ahead - radius, 1.0);
        float2 at = camera.projected(centre);
        float reach = radius * camera.focal / near;
        if (any(abs(at) - reach > halfView))
            return false;
        if (oneSided && m.cutoff < 1.0)
        {
            float3 axis = rotate3(m.axis, placed.angles);
            float3 to = centre - camera.eye;
            if (dot(to, axis) >= m.cutoff * length(to) + radius)
                return false;
        }
        return true;
    }

    /// Thread `i` of a build where every object takes `each` pages, one after another from page 0.
    public MeshPage page(uint i, uint each)
    {
        MeshPage p;
        p.object = i / (each * mesh.PAGE);
        p.thread = i % (each * mesh.PAGE);
        p.first = p.object * each;
        return p;
    }

    /// The object drawn page `n` (a draw's `copy`) belongs to.
    public uint objectOf(uint n) => pages[n].object;

    /// Thread `t` of building triangle list `list` into the pages from `first` on, each marked
    /// `object`: run it over mesh.pagesForTriangles(n) × mesh.PAGE threads (t from 0). Each page holds
    /// mesh.LISTED triangles with their own corners, so any mesh goes in: a model's, a host's, one a
    /// pass worked out.
    public void list<L : ITriangles>(L list, uint t, uint first, uint object)
    {
        uint page = t / mesh.PAGE, k = t % mesh.PAGE;
        uint count = list.count();
        uint start = page * mesh.LISTED;
        if (start >= count || first + page >= most)
            return;
        uint here = min(count - start, mesh.LISTED);
        uint slot = (first + page) * mesh.PAGE + k;
        if (k < here * 3)
            corners[slot] = list.corner(start + k / 3, k % 3);
        if (k < here)
            triangles[slot] = (k * 3) | ((k * 3 + 1) << 8) | ((k * 3 + 2) << 16);
        if (k == 0)
        {
            Meshlet m = {};
            m.object = object;
            m.triangles = here;
            m.corners = here * 3;
            m.cutoff = 1.0;
            pages[first + page] = m;
        }
    }

    /// Builds surface `s` as a grid of `cells` for page p's object, at its pages.
    public void grid<S : ISurface>(S s, MeshPage p, uint2 cells) => grid(s, p.thread, cells, p.first, p.object);

    /// Thread `t` of building surface `s` as a grid of `cells`, into the pages from `first` on,
    /// each marked `object`: run it over mesh.pagesFor(cells) × mesh.PAGE threads (t from 0). Each
    /// page is 8 × 8 cells of the grid (fewer at its right and bottom edges), cut into triangles as
    /// the item's grid is, each corner placed with its normal and uv.
    public void grid<S : ISurface>(S s, uint t, uint2 cells, uint first, uint object)
    {
        uint page = t / mesh.PAGE, k = t % mesh.PAGE;
        uint2 count2 = (cells + mesh.PATCH - 1) / mesh.PATCH;
        if (page >= count2.x * count2.y)
            return;
        uint2 at = uint2(page % count2.x, page / count2.x) * mesh.PATCH;    // its first cell
        uint2 size = min(cells - at, uint2(mesh.PATCH));                     // its cells
        uint slot = (first + page) * mesh.PAGE + k;
        uint across = size.x + 1;
        uint2 corner = uint2(k % across, k / across);
        if (corner.y <= size.y)
        {
            float2 uv = float2(at + corner) / float2(cells);
            MeshVertex c;
            c.position = s.at(uv);
            c.normal = s.normalAt(uv);
            c.u = uv.x;
            c.v = uv.y;
            corners[slot] = c;
        }

        uint count = 2 * size.x * size.y;
        if (k < count)
        {
            uint cell = k / 2;
            uint a = (cell / size.x) * across + cell % size.x, b = a + 1, c = a + across, d = c + 1;
            // Split top left to bottom right, as the item's grid is.
            uint3 corners3 = (k & 1) == 0 ? uint3(a, b, d) : uint3(a, d, c);
            triangles[slot] = corners3.x | (corners3.y << 8) | (corners3.z << 16);
        }

        if (k == 0)
        {
            Meshlet m = {};
            m.object = object;
            m.triangles = count;
            m.corners = across * (size.y + 1);
            m.cutoff = 1.0;
            pages[first + page] = m;
        }
    }

    /// How many corners and triangles page `page` holds (the draw's `copy` when -1): a mesh draw's
    /// counts, `counts pool.counts()`.
    public uint2 counts(int page = -1)
    {
        uint n = page < 0 ? copy : uint(page);
        if (n >= most)
            return uint2(0);
        Meshlet m = pages[n];
        return uint2(m.corners, m.triangles);
    }

    /// Thread `m.thread` of a mesh draw of page `page` (or the draw's `copy` when -1): the page's corner of that number,
    /// as it was built, with the page's triangle of that number set on `m`.
    public MeshPart part(MeshPart m, out MeshVertex c, int page = -1)
    {
        uint n = page < 0 ? copy : uint(page);
        uint k = n * mesh.PAGE + min(m.thread, mesh.PAGE - 1);
        c = corners[k];
        uint packed = triangles[k];
        m.triangle = uint3(packed & 0xFFu, (packed >> 8) & 0xFFu, (packed >> 16) & 0xFFu);
        return m;
    }

    /// A 3D mesh draw of the pool, a workgroup a page: thread `m.thread`'s corner placed by `placed` and seen through
    /// `camera` (world point, normal and uv set for the shade), and its triangle. Each corner is placed once, whatever
    /// shares it. Page `page`, or the draw's `copy` when -1 (a culled draw passes seen[copy]).
    public MeshPart pulled(MeshPart m, Placement3 placed, Camera camera, int page = -1)
    {
        MeshVertex c;
        m = part(m, c, page);
        float3 p = placed.toWorld(c.position);
        m.corner.place(p, camera);
        m.corner.uv = c.uv;
        m.corner.world = p;
        m.corner.normal = rotate3(c.normal, placed.angles);
        return m;
    }

    /// A 2D mesh draw of the pool: the corner's x and y are pixels on the item from its middle, z its layer (nearer
    /// layers win, as depth does), turned by `angle` radians, scaled by `scale` and moved by `offset`. No camera and no
    /// light: shade colours it as any item.
    public MeshPart flat(MeshPart m, float2 offset, float angle, float scale, int page = -1)
    {
        MeshVertex c;
        m = part(m, c, page);
        float2 xy = rotate(c.position.xy * scale, angle) + offset;
        m.corner.position = m.corner.rest.position + xy;
        m.corner.depth = c.position.z;
        m.corner.uv = c.uv;
        m.corner.local = xy;
        m.corner.world = float3(xy, c.position.z);
        m.corner.normal = float3(0.0, 0.0, -1.0);
        return m;
    }
};

namespace mesh
{
    /// The pool's passes, called on it: pool.restart() gives every page back before the claims;
    /// pool.bounds() works out the bounds of every page taken, after they are built.
    [Pass(1, over: 1)]
    public void restart(uint i, Meshes pool) => pool.clear();

    [Pass(over: most)]
    public void bounds(uint i, Meshes pool)
    {
        if (i < pool.used)
            pool.bound(i);
    }

    /// The pool built again from nothing, with the stack's own passes: claim takes each object's
    /// pages (pool.take, pool.place), make builds them; then the bounds. pool.rebuild(claim, make).
    [Schedule]
    public void rebuild(Meshes pool, pass claim, pass make)
    {
        pool.restart();
        claim();
        make();
        pool.bounds();
    }
}

// ---- Shapes a mesh draw makes ---------------------------------------------------------------
//
// A meshlet system can size itself from a shape type: the shape knows how many corners and
// triangles it has, and m.shape / m.shaped gives each thread its own corner and triangle from
// it. They sit like the SDF shapes do, pixels from the box's middle, and move, turn and scale
// like them:
//
//     system star each meshlet m (mesh.Star<5>)
//     {
//         m.shape(mesh.Star<5>(80).rotated(time).coloured(colours.gold));
//         raster m
//         each fragment ItemInput f { merge look(f) into frame; }
//     }
//
// i.local is the corner in the shape's own space, so the shade can measure the matching SDF shape
// there (Star(5, 80, …).filled(i.local)) for a soft edge.

/// A shape of triangles: CORNERS corners and TRIANGLES triangles, each worked out on its own.
public interface IMeshShape : IPlaced
{
    /// Corner k in the shape's own space: pixels from its middle, before its placement.
    public float2 corner(uint k);
    /// Triangle k, as three of its corners.
    public uint3 triangle(uint k);
    /// The colour its corners carry.
    public property float4 tint { get; set; }
};

/// What every mesh shape gives.
public extension<S : IMeshShape> S
{
    /// A copy coloured c.
    public S coloured(float4 c) { S r = this; r.tint = c; return r; }
};

/// What a mesh draw's function does with a shape: this thread's corner and triangle of it.
public extension MeshPart
{
    /// The corner at world point `world`, facing `normal`, seen through first-person `eye`: the GPU divides by its
    /// distance, so it is cut at the near plane and its world point, normal and uv blend in perspective to the shade.
    [mutating] public void seen(float3 world, float3 normal, Eye eye)
    {
        float3 v = eye.viewed(world);
        corner.world = world;
        corner.normal = normal;
        corner.position = corner.rest.position + v.xy * eye.focal / max(v.z, 1.0);
        corner.depth = v.z;
        eyeSpace = float3(v.xy * eye.focal, v.z);
        perspective = true;
    }

    /// The corner at world point `world`, facing `normal`, seen in perspective through orbiting `camera`: as the Eye
    /// one, cut at the near plane, its depth the camera's screen depth (what Visibility and Seen measure).
    [mutating] public void seen(float3 world, float3 normal, Camera camera)
    {
        float3 v = camera.viewed(world);
        corner.world = world;
        corner.normal = normal;
        corner.position = corner.rest.position + v.xy * camera.focal / max(v.z, 1.0);
        corner.depth = camera.screenDepth(world);
        eyeSpace = float3(v.xy * camera.focal, v.z);
        perspective = true;
    }

    public MeshPart shaped<S : IMeshShape>(S s)
    {
        MeshPart m = this;
        float2 own = s.corner(m.thread);
        Placement p = s.placement;
        m.place(float2(0.5) + (p.offset + rotate(own * p.scale, p.angle)) / m.corner.rest.size);
        m.corner.local = own;
        m.corner.colour = s.tint;
        m.triangle = s.triangle(m.thread);
        return m;
    }

    /// Sets this thread's corner and triangle from `s`: the in-place form of `shaped`.
    [mutating] public void shape<S : IMeshShape>(S s)
    {
        this = shaped(s);
    }
};

/// One cell of a grid laid over the box, for a mesh draw with each: grid(across, down).
public struct Cell
{
    /// Which cell: 0 to across × down - 1, a row at a time.
    public uint index;
    /// Its column and row.
    public uint2 at;
    /// Its middle, in pixels from the box's middle (where shapes sit).
    public float2 middle;
    /// Its width and height in pixels.
    public float2 size;

    public __init(uint index, uint2 cells, float2 box)
    {
        this.index = index;
        at = uint2(index % cells.x, index / cells.x);
        size = box / float2(cells);
        middle = (float2(at) + 0.5) * size - 0.5 * box;
    }

    /// Its shorter side, in pixels: what fits in it whichever way round it is.
    public property float shorter => min(size.x, size.y);
};

namespace mesh
{
    /// A star of N points, `radius` to its tips and `inner` of that between them, the first tip up.
    public struct Star<let N : uint> : IMeshShape
    {
        public static const uint CORNERS = 2 * N + 1;
        public static const uint TRIANGLES = 2 * N;
        public Placement placement = Placement();
        public float4 tint = float4(1.0);
        public float radius;
        public float inner;

        public __init(float radius, float inner = 0.45) { this.radius = radius; this.inner = inner; }

        public float2 corner(uint k)
        {
            if (k == 0)
                return float2(0.0);
            float turn = float(k - 1) * PI / float(N) - PI / 2.0;
            return (k % 2 == 1 ? radius : radius * inner) * float2(cos(turn), sin(turn));
        }

        public uint3 triangle(uint k) => uint3(0, 1 + k, 1 + (k + 1) % (2 * N));
    };

    /// A regular polygon of N sides, `radius` to its corners, the first one up: a disc when N is large.
    public struct Polygon<let N : uint> : IMeshShape
    {
        public static const uint CORNERS = N + 1;
        public static const uint TRIANGLES = N;
        public Placement placement = Placement();
        public float4 tint = float4(1.0);
        public float radius;

        public __init(float radius) => this.radius = radius;

        public float2 corner(uint k)
        {
            float turn = float(k - 1) * TAU / float(N) - PI / 2.0;
            return k == 0 ? float2(0.0) : radius * float2(cos(turn), sin(turn));
        }

        public uint3 triangle(uint k) => uint3(0, 1 + k, 1 + (k + 1) % N);
    };

    /// A ring of N steps round, `radius` to its outer edge and `width` thick.
    public struct Ring<let N : uint> : IMeshShape
    {
        public static const uint CORNERS = 2 * N;
        public static const uint TRIANGLES = 2 * N;
        public Placement placement = Placement();
        public float4 tint = float4(1.0);
        public float radius;
        public float width;

        public __init(float radius, float width) { this.radius = radius; this.width = width; }

        public float2 corner(uint k)
        {
            float turn = float(k / 2) * TAU / float(N);
            return (k % 2 == 0 ? radius : radius - width) * float2(cos(turn), sin(turn));
        }

        /// Step j's outer and inner corners and the next step's make two triangles.
        public uint3 triangle(uint k)
        {
            uint j = k / 2, next = (j + 1) % N;
            return k % 2 == 0 ? uint3(2 * j, 2 * next, 2 * j + 1) : uint3(2 * j + 1, 2 * next, 2 * next + 1);
        }
    };

    /// A rectangle `size` wide and high round its middle.
    public struct Quad : IMeshShape
    {
        public static const uint CORNERS = 4;
        public static const uint TRIANGLES = 2;
        public Placement placement = Placement();
        public float4 tint = float4(1.0);
        public float2 size;

        public __init(float2 size) => this.size = size;

        public float2 corner(uint k) => (float2(float(k & 1), float(k >> 1)) - 0.5) * size;

        public uint3 triangle(uint k) => k == 0 ? uint3(0, 1, 2) : uint3(1, 3, 2);
    };
}
