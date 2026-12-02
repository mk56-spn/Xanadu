// xanadu.vis: the world's entities drawn through one visibility buffer (Docs/gpu-ecs-plan.md §7.4).
// What an entity looks like is two tags: a geometry kind (how it is shaped) and a material (what
// it is made of). The two never meet in one pipeline: each geometry kind's mesh draw writes only
// how deep the nearest triangle is and whose it is (Visibility's depth and ids, light's), and each
// material is a pass over the pixels, rebuilding the triangle it shows from the same pure corners.
//
//     [Tag] struct Slab : IGeometry                  // a geometry kind: pure functions of the entity
//     {
//         static uint meshlets(Entity e) { return 1; }
//         static uint2 counts(Entity e, uint m) { return uint2(24, 12); }
//         static MeshVertex corner(Entity e, uint m, uint k) { … world.get<Spot>(e) … }
//         static uint3 triangle(Entity e, uint m, uint t) { … }
//         static bool covers(Entity e, uint m, float2 uv) { return true; }   // a cut-out says where it isn't
//         static bool shows(Entity e) { return true; }                       // false out of view: not listed
//     };
//     [Tag] struct Stone {};                         // a material: any tag
//     export struct Geometries : IGeometries = vis.Kinds<Slab, Leaf>;   // every kind this stack draws
//     export struct Materials : IMaterials = vis.Tags<Stone, Paint>;    // every material, in run order
//
//     [Size(4096)] Clusters clusters;                // the frame's clusters: (entity, meshlet)
//     [Size(4096)] Drawn<Slab> slabs;               // the ones a kind draws
//     [Size(32400)] TileLists tiles;                 // each material's 8 x 8 tiles
//     [Size(2)] Commands work;                       // a material pass a command
//
//     [System(Geometry)]
//     void listing() { clusters.cleared(); slabs.emptied(); slabs.listed(world, clusters); }
//
//     [MeshDraw(shade: slabSeen, counts: slabCounts, copies: slabs)]
//     MeshPart slabDrawn(MeshPart m) => slabs.drawn(m, clusters, eye(m.corner.rest.size));
//     uint2 slabCounts() => slabs.counts(clusters);
//     IdTexels slabSeen(ItemInput i) => slabs.seen(i, clusters);
//
//     [Pixels]
//     void classified(ItemInput i, Canvas canvas) { tiles.classify(seen(), clusters); }
//
//     [Pixels]
//     void stone(ItemInput i, Canvas canvas)         // a material: run over its tiles
//     {
//         TilePixel t = tiles.pixel<Stone>(canvas);
//         if (!t.inside) return;
//         Seen s = seen().at(t.pixel, camera, t.centred);
//         VisPoint p = s.on<Stone>(clusters);
//         if (!p.found) return;
//         shown[t.pixel] = …p.normal, p.uv, world.get<…>(p.entity)…;
//     }
//
//     void graph()
//     {
//         slabDrawn(depth, ids);
//         tiles.unclassified(); classified(); tiles.queued(work);
//         work.run(stone, paint);
//     }
//
// An entity takes its material through world.material<Stone>(e), which takes the others off: exactly one.
// An id is the cluster and its triangle (makers.cluster), so a material gets the entity, its
// meshlet and the triangle back, and asks the entity's kind for the triangle's corners again:
// nothing rides from the raster to the material but those numbers.
module vis;
import xanadu.math;
import xanadu.store;
import xanadu.stage;
import xanadu.world;
import xanadu.space;
import xanadu.bends;
import xanadu.mesh;
import xanadu.march;
import xanadu.light;

/// The most corners and triangles a meshlet has: a mesh workgroup's.
public static const uint MOST = 128;

/// A geometry kind: a [Tag] whose entities are drawn from pure functions of the entity (and the
/// world and time). The raster calls them to draw it; a material calls them again to rebuild the
/// triangle a pixel shows, so they must give the same answer both times.
public interface IGeometry : ITag
{
    /// How many meshlets e is drawn in.
    static uint meshlets(Entity e);

    /// Meshlet m's corners and triangles, at most MOST of each.
    static uint2 counts(Entity e, uint m);

    /// Corner k of meshlet m, in the world.
    static MeshVertex corner(Entity e, uint m, uint k);

    /// Triangle t of meshlet m: three of its corners.
    static uint3 triangle(Entity e, uint m, uint t);

    /// Whether the surface is there at uv: false cuts it out (a leaf card); true for a solid kind.
    static bool covers(Entity e, uint m, float2 uv);

    /// Whether e is drawn this frame at all: false when it is out of view (listing leaves it out).
    static bool shows(Entity e);
};

/// Every geometry kind a stack draws, told apart by number: what `Geometries` is.
public interface IGeometries
{
    /// e's kind: its place in the list, or NONE.
    static uint kindOf(Entity e);

    static MeshVertex corner(uint kind, Entity e, uint m, uint k);

    static uint3 triangle(uint kind, Entity e, uint m, uint t);
};

/// No kind.
public static const uint NONE = 0xFFFFFFFFu;

uint picked(uint kind, bool holds, uint i) => kind == NONE && holds ? i : kind;


/// The stack's kinds, as it exports them.
public extern struct Geometries : IGeometries;

/// The most materials a stack has: the passes one Commands run picks between.
public static const uint MATERIALS = 32;

/// Every material a stack has, told apart by number (its slot): what `Materials` is.
public interface IMaterials
{
    /// How many there are, at most MATERIALS.
    static uint count();

    /// e's material: the slot of the first it carries, or NONE.
    static uint slotOf(Entity e);

    /// Material M's slot, or NONE when it is not in the list.
    static uint slot<M : ITag>();

    /// Gives e material M and takes every other off: world.material<M>(e).
    static void only<M : ITag>(Entity e);
};

/// The stack's materials, as it exports them.
public extern struct Materials : IMaterials;

public extension World
{
    /// Gives e material M, taking off whichever of the stack's other materials it had: an entity shows exactly one.
    /// (world.tag<M> would add M beside them; a drawn entity with none shows nothing.)
    public void material<M : ITag>(Entity e) => Materials.only<M>(e);
}

/// One meshlet of one entity, drawn this frame: a mesh workgroup, and what an id names.
public struct Cluster
{
    public Entity entity;
    public uint meshlet;
    public uint kind;

    public __init(Entity entity, uint meshlet, uint kind) { this.entity = entity; this.meshlet = meshlet; this.kind = kind; }
};

/// The frame's clusters, every kind's: [Size(n)] Clusters clusters;. Cleared and listed again each frame.
[Block(n)]
public struct Clusters
{
    public uint n;
    [Copies] Gathered<Cluster>(n) list;

    /// Cluster c.
    public Cluster at(uint c) => list[c];

    /// Adds one; false when it is full.
    public bool add(Cluster c, out uint at) => list.add(c, at);
};

/// The frame's clusters one geometry kind draws, a mesh workgroup each: [Size(n)] Drawn<Slab> slabs;.
/// Its draw runs copies: slabs.
[Block(n)]
public struct Drawn<G : IGeometry>
{
    public uint n;
    [Copies] Gathered<uint>(n) clusters;

    /// The mesh draw's counts: this copy's meshlet's corners and triangles.
    public uint2 counts(Clusters all)
    {
        Cluster c = all.at(clusters[copy]);
        return G.counts(c.entity, c.meshlet);
    }

    /// The mesh draw: this copy's meshlet, its corner and triangle for this thread, seen through `camera`.
    public MeshPart drawn(MeshPart m, Clusters all, Camera camera)
    {
        Cluster c = all.at(clusters[copy]);
        uint2 n = G.counts(c.entity, c.meshlet);
        if (m.thread < n.x)
        {
            MeshVertex v = G.corner(c.entity, c.meshlet, m.thread);
            m.seen(v.position, v.normal, camera);
            m.corner.uv = v.uv;
        }

        if (m.thread < n.y)
            m.triangle = G.triangle(c.entity, c.meshlet, m.thread);
        return m;
    }

    /// The mesh draw, seen through first-person `eye`.
    public MeshPart drawn(MeshPart m, Clusters all, Eye eye)
    {
        Cluster c = all.at(clusters[copy]);
        uint2 n = G.counts(c.entity, c.meshlet);
        if (m.thread < n.x)
        {
            MeshVertex v = G.corner(c.entity, c.meshlet, m.thread);
            m.seen(v.position, v.normal, eye);
            m.corner.uv = v.uv;
        }

        if (m.thread < n.y)
            m.triangle = G.triangle(c.entity, c.meshlet, m.thread);
        return m;
    }

    /// The mesh draw's shade: depth and id for Visibility's two images, nothing where the kind cuts itself out.
    public IdTexels seen(ItemInput i, Clusters all)
    {
        uint at = clusters[copy];
        Cluster c = all.at(at);
        if (!G.covers(c.entity, c.meshlet, i.uv))
            discard;
        return Visibility.texels(i.depth, makers.cluster(at, drawnTriangle));
    }
};

/// Where a pixel met an entity: whether it did, which, its meshlet and triangle, and the point there with its normal
/// and uv blended from the triangle's corners.
public struct VisPoint
{
    public bool found;
    public Entity entity;
    public uint meshlet;
    public uint triangle;
    public float3 position;
    public float3 normal;
    /// The triangle's own normal, turned to face the ray: a faceted look.
    public float3 facet;
    public float2 uv;

    public __init(float3 position)
    {
        found = false;
        entity = Entity.none();
        meshlet = 0;
        triangle = 0;
        this.position = position;
        normal = float3(0.0);
        facet = float3(0.0);
        uv = float2(0.0);
    }
};

/// A pixel a material pass run over its tiles looks after (TileLists.pixel): where, from the box's middle too, and whether
/// it is on the box at all (an edge tile runs past it).
public struct TilePixel
{
    public uint2 pixel;
    public float2 centred;
    public bool inside;
};

/// The frame's 8 × 8 tiles each material shows in: [Size(n)] TileLists tiles;, n the most tiles a material can have (a box's
/// tiles: 32400 at 1920 × 1080). A [Pixels] pass classifies (`tiles.classify(seen(), clusters)`), `tiles.queued(work)`
/// writes a command a material, and `work.run(stone, paint, …)` runs each material over its own tiles, in Materials'
/// order.
[Block(n)]
public struct TileLists
{
    public uint n;
    [Size(32)] List<uint> counts;             // a material's tiles (may pass n; only n are kept)
    [Size(32 * n)] List<uint> list;           // material s's tiles from s × n, each x | y << 16

    /// Material s's tiles this frame.
    public uint count(uint s) => min(counts[s], n);

    /// In a [Pixels] pass over the box (8 × 8 tiles): this tile onto the list of every material a pixel in it shows.
    public void classify(Visibility v, Clusters all)
    {
        if (group.index == 0)
            shownHere = 0;
        GroupMemoryBarrierWithGroupSync();
        uint id = v.ids[group.pixel];
        if (v.depth[group.pixel] < Visibility.EMPTY * 0.5 && (id >> 30) == makers.CLUSTER)
        {
            uint slot = Materials.slotOf(all.at(makers.index(id) >> 7).entity);
            if (slot < MATERIALS)
                InterlockedOr(shownHere, 1u << slot);
        }
        GroupMemoryBarrierWithGroupSync();
        uint s = group.index;
        if (s < MATERIALS && (shownHere >> s & 1u) != 0)
        {
            uint at;
            InterlockedAdd(counts[s], 1, at);
            if (at < n)
                list[s * n + at] = group.place.x | group.place.y << 16;
        }
    }

    /// In a material M's pass, run by `work.run(…)` over its tiles: the pixel under this thread.
    public TilePixel pixel<M : ITag>(Canvas canvas)
    {
        uint packed = list[Materials.slot<M>() * n + group.place.x];
        TilePixel t;
        t.pixel = uint2(packed & 0xFFFFu, packed >> 16) * 8 + group.thread;
        t.centred = float2(t.pixel) + 0.5 - canvas.size * 0.5;
        t.inside = all(float2(t.pixel) < canvas.size);
        return t;
    }
};

/// One tile's materials, as its threads find them.
groupshared uint shownHere;

public extension Seen
{
    /// Where on an entity tagged M this pixel is, the triangle rebuilt from its kind's corners and met by the pixel's
    /// ray; not found when it shows nothing, or something else: `VisPoint p = s.on<Stone>(clusters); if (!p.found) return;`.
    public VisPoint on<M : ITag>(Clusters clusters)
    {
        VisPoint p = VisPoint(position);
        if (!found || maker != makers.CLUSTER)
            return p;
        uint packed = makers.index(id);
        Cluster c = clusters.at(packed >> 7);
        if (!WorldReach.get().tagged<M>(c.entity))
            return p;
        p.found = true;
        p.entity = c.entity;
        p.meshlet = c.meshlet;
        p.triangle = packed & (MOST - 1);
        uint3 t = Geometries.triangle(c.kind, c.entity, c.meshlet, p.triangle);
        MeshVertex a = Geometries.corner(c.kind, c.entity, c.meshlet, t.x);
        MeshVertex b = Geometries.corner(c.kind, c.entity, c.meshlet, t.y);
        MeshVertex d = Geometries.corner(c.kind, c.entity, c.meshlet, t.z);
        float2 w = crossing(ray, a.position, b.position, d.position);
        float u = max(1.0 - w.x - w.y, 0.0);
        p.position = a.position * u + b.position * w.x + d.position * w.y;
        p.normal = normalize(a.normal * u + b.normal * w.x + d.normal * w.y);
        p.uv = a.uv * u + b.uv * w.x + d.uv * w.y;
        p.facet = normalize(cross(b.position - a.position, d.position - a.position));
        if (dot(p.facet, ray.direction) > 0.0)
            p.facet = -p.facet;
        return p;
    }
}

public namespace vis
{
    /// The kinds a stack draws, in order: `export struct Geometries : IGeometries = vis.Kinds<Slab, Leaf>;`.
    public struct Kinds<each G : IGeometry> : IGeometries
    {
        public static uint kindOf(Entity e)
        {
            uint kind = NONE;
            uint i = 0;
            expand (kind = picked(kind, WorldReach.get().tagged<each G>(e), i++));
            return kind;
        }

        public static MeshVertex corner(uint kind, Entity e, uint m, uint k)
        {
            MeshVertex v = {};
            uint i = 0;
            expand (v = (i++ == kind) ? (each G).corner(e, m, k) : v);
            return v;
        }

        public static uint3 triangle(uint kind, Entity e, uint m, uint t)
        {
            uint3 tri = uint3(0);
            uint i = 0;
            expand (tri = (i++ == kind) ? (each G).triangle(e, m, t) : tri);
            return tri;
        }
    };

    /// The materials a stack has, in order: `export struct Materials : IMaterials = vis.Tags<Stone, Paint>;`.
    public struct Tags<each M : ITag> : IMaterials
    {
        public static uint count() { return countof(M); }

        public static uint slotOf(Entity e)
        {
            uint slot = NONE;
            uint i = 0;
            expand (slot = picked(slot, WorldReach.get().tagged<each M>(e), i++));
            return slot;
        }

        public static uint slot<T : ITag>()
        {
            uint slot = NONE;
            uint i = 0;
            expand (slot = picked(slot, T.id() == (each M).id(), i++));
            return slot;
        }

        static void dropOther<M : ITag, T : ITag>(World w, Entity e)
        {
            if (M.id() != T.id() && w.tagged<M>(e))
                w.untag<M>(e);
        }

        public static void only<T : ITag>(Entity e)
        {
            if (e.isNone)
                return;
            World w = WorldReach.get();
            if (w.alive(e))
                expand (dropOther<each M, T>(w, e));
            w.tag<T>(e);
        }
    };

    /// Each frame, before classifying: every material's tiles gone.
    [Pass(1, over: 1)]
    public void unclassified(uint i, TileLists t)
    {
        for (uint s = 0; s < MATERIALS; s++)
            t.counts[s] = 0;
    }

    /// After classifying: a command a material, its pass (its slot in `run`'s list) over its tiles.
    [Pass(1, over: 1)]
    public void queued(uint i, TileLists t, Commands work)
    {
        uint n = Materials.count();
        for (uint s = 0; s < n; s++)
            work.set(s, s, uint3(t.count(s), 1, 1));
        work.use(n);
    }

    /// Each frame, before listing: every cluster gone.
    [Pass(1, over: 1)]
    public void cleared(uint i, Clusters s) => s.list.clear();

    /// Each frame, before listing: a kind's clusters gone.
    [Pass(1, over: 1)]
    public void emptied<G : IGeometry>(uint i, Drawn<G> d) => d.clusters.clear();

    /// Each entity of kind G, its meshlets into the frame's clusters and onto the kind's list: a thread a
    /// row of the world, the rows of archetypes without G left at once.
    [Pass(over: w)]
    public void listed<G : IGeometry>(uint k, Drawn<G> d, World w, Clusters s)
    {
        uint2 row = w.row(k);
        if (!w.holds(row.y, G.id()))
            return;
        Entity e = w.at(row.x);
        if (!G.shows(e))
            return;
        uint kind = Geometries.kindOf(e);
        uint meshlets = G.meshlets(e);
        for (uint m = 0; m < meshlets; m++)
        {
            uint at;
            if (s.add(Cluster(e, m, kind), at))
                d.clusters.add(at);
        }
    }
}
