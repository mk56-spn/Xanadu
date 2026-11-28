// xanadu.scene: 3D scenes of solids, composed in code and marched fast. A graph's [Pass] records
// the scene once a frame into two buffers; a [Pixels] pass shoots it, a tile of pixels at a time.
//
//     Image<float4> shown;
//     Image<float> shownDepth;
//     static const uint PARTS = 512;
//     static const uint OBJECTS = 129;
//     [Size(PARTS)] List<scene.Part> parts;     // every solid, as data
//     [Size(OBJECTS)] List<scene.Object> objects; // 0 is the header, then one per object
//
//     [Pass(1, over: 1)]
//     void record(uint i)
//     {
//         Scene s = Scene(parts, PARTS, objects, OBJECTS);
//         s.add(Block(float3(2600, 1000, 2600)).inverted(), Material(colours.slateGray, 0));   // a room
//         s.add(Block(170, 14).turned(float3(0, beat, 0)).scaled(1 + 0.3 * beats.pulse()), colours.hotPink);
//         s.melt(Orb(55).moved(float3(0, -130, 0)), colours.gold, 40);    // melts into the box
//         s.cut(Orb(50).moved(float3(80, 0, -80)));                      // a bite out of both
//         s.finish();
//     }
//
//     [Pixels]
//     void look(ItemInput i, Canvas canvas)
//     {
//         float depth;
//         shown[group.pixel] = scene.shot(parts, objects, Camera(1100, 1000).orbited(time * 0.2, 0.3), canvas, Lighting(), depth);
//         shownDepth[group.pixel] = depth;
//     }
//
//     void graph() { record(); look(); present(shown, shownDepth); }
//
// add starts a new object; melt, cut and keep work on the object being built (melt: a smooth
// union whose materials blend; cut: carved out, softened by a blend; keep: only what is inside
// stays). Objects are a hard union, each with its own box, and that box is what makes it fast:
// each tile lists the objects it sees and those that can shadow it, each ray marches only
// those whose box it crosses, and shadows and occlusion work an object out fully only where
// its box is near enough to matter. A cut inside an object costs only that object.
//
// Solids are values, placed as mesh surfaces are (moved, turned, scaled), then shaped:
// rounded, shelled, inverted, mirrored, copied. Moves before a mirror or copies place the one
// solid inside them; moves after place the whole set. Space is xanadu.march's, in pixels: x
// right, y down (up is -y), z away from a camera with no orbit. Shooting a recorded scene
// (scene.shot, scene.shoot, scene.shadows) is xanadu.shooting's, in the same scene. namespace.
module scene;
import xanadu.stage;
import xanadu.math;
import xanadu.colour;
import xanadu.colours;
import xanadu.space;
import xanadu.march;
import xanadu.light;

// ---- Solids --------------------------------------------------------------------------

/// A solid, before it is recorded: its kind and size, where it is, and how it is shaped.
public struct Solid : IPlaced3
{
    /// Where it is: the whole set's place once a mirror or copies is on.
    public Placement3 placement3;
    /// Where the one solid sits inside its mirror or copies.
    public Placement3 inner;
    public uint kind;
    public float4 size;
    public uint flags;
    public float3 spacing;
    public float3 count;
    public float round;
    public float shell;

    public __init(uint kind, float4 size)
    {
        placement3 = Placement3();
        inner = Placement3();
        this.kind = kind;
        this.size = size;
        flags = 0;
        spacing = float3(0.0);
        count = float3(0.0);
        round = 0.0;
        shell = 0.0;
    }

    /// Grown by `by` all round, its edges rounding off.
    public Solid rounded(float by) { Solid s = this; s.round += by; return s; }

    /// Only a skin `thickness` thick round its surface: a hollow shell; cut it open to see in.
    public Solid shelled(float thickness) { Solid s = this; s.shell = thickness; s.flags |= scene.SHELLED; return s; }

    /// Inside out: solid everywhere but inside it. A room is a block inverted.
    public Solid inverted() { Solid s = this; s.flags ^= scene.INVERTED; return s; }

    /// Mirrored across the axes picked (1 mirrors, 0 doesn't): one moved off to a corner and
    /// mirrored in x and z is four corners.
    public Solid mirrored(float3 axes)
    {
        Solid s = domained();
        s.flags |= (axes.x > 0.5 ? scene.MIRROR_X : 0u) | (axes.y > 0.5 ? scene.MIRROR_Y : 0u) | (axes.z > 0.5 ? scene.MIRROR_Z : 0u);
        if ((s.flags & scene.COPIES) != 0)
            s.flags |= scene.MIRROR_FIRST;
        return s;
    }

    /// Copies every `spacing` along each axis, `count` more each way (0 for none on that axis):
    /// count 2 makes 5 in a row, centred.
    public Solid copied(float3 spacing, float3 count)
    {
        Solid s = domained();
        s.flags |= scene.COPIES;
        s.spacing = spacing;
        s.count = count;
        return s;
    }

    /// The same solid with its place moved inside its mirror or copies (the first time), so
    /// moves after place the whole set.
    Solid domained()
    {
        Solid s = this;
        if ((flags & (scene.COPIES | scene.MIRROR_X | scene.MIRROR_Y | scene.MIRROR_Z)) == 0)
        {
            s.inner = placement3;
            s.placement3 = Placement3();
        }
        return s;
    }
};

/// A box `size` across (x, y, z) with its edges rounded by `round`.
public Solid Block(float3 size, float round = 0.0) => Solid(scene.BLOCK, float4(size, round));
/// A cube `size` across.
public Solid Block(float size, float round = 0.0) => Solid(scene.BLOCK, float4(size, size, size, round));
/// A ball `radius` round.
public Solid Orb(float radius) => Solid(scene.ORB, float4(radius, 0.0, 0.0, 0.0));

/// A room to stand in (room.box): the inside of a block `size` big, its floor at y = 0 and the
/// rest above it (up is -y), walls, floor and ceiling one object. Add it first.
public Solid Room(float3 size) => Block(size).moved(float3(0.0, -size.y * 0.5, 0.0)).inverted();
/// Everything on one side of a flat plane through the origin: `normal` points out of it, up
/// (-y) by default, so it is a floor; move it down to where the floor is.
public Solid Plane(float3 normal = float3(0.0, -1.0, 0.0)) => Solid(scene.PLANE, float4(normalize(normal), 0.0));
/// A standing cylinder: `radius` round, `height` tall along y, centred.
public Solid Pillar(float radius, float height) => Solid(scene.PILLAR, float4(radius, height, 0.0, 0.0));
/// A capsule standing along y: `height` between the middles of its round ends, `radius` round.
public Solid Pill(float radius, float height) => Solid(scene.PILL, float4(radius, height, 0.0, 0.0));
/// A ring lying flat (round y): `radius` to the middle of its tube, `thickness` the tube's radius.
public Solid Hoop(float radius, float thickness) => Solid(scene.HOOP, float4(radius, thickness, 0.0, 0.0));
/// A cone standing on its base, tip up: `radius` across the base, `height` tall, centred.
public Solid Cone(float radius, float height) => Solid(scene.CONE, float4(radius, height, 0.0, 0.0));

// ---- Recording ---------------------------------------------------------------------------

/// The scene being recorded, in a [Pass], into the buffers it was given. add starts an
/// object, melt / cut / keep change it, finish closes the last one and writes the count.
public struct Scene
{
    List<scene.Part> parts;
    List<scene.Object> objects;
    uint partCount;
    uint objectCount;
    uint mostParts;
    uint mostObjects;
    scene.Object open;
    bool isOpen;

    /// Into `parts` and `objects`, which hold `mostParts` and `mostObjects` (their [Size]s; the last object is the header).
    public __init(List<scene.Part> parts, uint mostParts, List<scene.Object> objects, uint mostObjects)
    {
        this.parts = parts;
        this.objects = objects;
        this.mostParts = mostParts;
        this.mostObjects = mostObjects > 0 ? mostObjects - 1 : 0;
        partCount = 0;
        objectCount = 0;
        open = {};
        isOpen = false;
    }

    /// A new object: the solid, in `m`.
    [mutating]
    public void add(Solid solid, Material m)
    {
        close();
        if (objectCount >= mostObjects || partCount >= mostParts)
            return;
        Bounds box = scene.boundsOf(solid);
        open.low = box.low;
        open.high = box.high;
        open.first = partCount;
        open.count = 0;
        isOpen = true;
        put(solid, m, scene.ADD, 0.0);
    }

    [mutating] public void add(Solid solid, colour c) => add(solid, Material(c));

    /// The solid melted into the object being built over `blend` pixels; the materials blend too.
    [mutating]
    public void melt(Solid solid, Material m, float blend)
    {
        if (!isOpen)
        {
            add(solid, m);
            return;
        }
        Bounds box = scene.boundsOf(solid).grown(blend);
        open.low = min(open.low, box.low);
        open.high = max(open.high, box.high);
        put(solid, m, scene.MELT, blend);
    }

    [mutating] public void melt(Solid solid, colour c, float blend) => melt(solid, Material(c), blend);

    /// The solid carved out of the object being built; `blend` softens the cut's edge.
    [mutating] public void cut(Solid solid, float blend = 0.0) => if (isOpen) put(solid, Material(colours.black), scene.CUT, blend);

    /// Only what is inside the solid kept, of the object being built.
    [mutating] public void keep(Solid solid) => if (isOpen) put(solid, Material(colours.black), scene.KEEP, 0.0);

    /// Closes the last object and writes how many there are: call it last.
    [mutating]
    public void finish()
    {
        close();
        scene.Object header = {};
        header.first = objectCount;
        header.count = partCount;
        objects[0] = header;
    }

    [mutating]
    void put(Solid solid, Material m, uint op, float blend)
    {
        if (partCount >= mostParts)
            return;
        parts[partCount++] = scene.partOf(solid, m, op, blend);
        open.count++;
    }

    [mutating]
    void close()
    {
        if (!isOpen)
            return;
        objects[1 + objectCount++] = open;
        isOpen = false;
    }
};

public namespace scene
{
    /// Kinds of solid.
    public static const uint BLOCK = 0, ORB = 1, PLANE = 2, PILLAR = 3, PILL = 4, HOOP = 5, CONE = 6;
    /// What a part does to its object (flags bits 0..1).
    public static const uint ADD = 0, MELT = 1, CUT = 2, KEEP = 3;
    /// Its shaping, in the flags.
    public static const uint MIRROR_X = 4, MIRROR_Y = 8, MIRROR_Z = 16, INVERTED = 32, MIRROR_FIRST = 64, COPIES = 128, SHELLED = 256;
    /// Past this a box is everywhere (planes, inverted solids).
    public static const float ENDLESS = 1e19;
    /// Objects a tile lists; past that its pixels go through every object.
    public static const uint LISTED = 256;
    /// Objects one ray marches at once: the nearest-entering, gathered again past them (up to ROUNDS
    /// times). Small on purpose: its three arrays live in registers, and sixteen spilled them to
    /// memory, which cost more than the march (7.3 ms against 2.9 at 1600 x 900).
    public static const uint RAY = 4;
    /// How many times a ray gathers its next RAY objects.
    public static const uint ROUNDS = 12;
    /// Objects a shadow ray asks at once: one array, of ids, and no rounds.
    public static const uint SHADOW_RAY = 16;

    /// A solid as recorded: both places as world-to-local matrices, its shape and its material.
    public struct Part
    {
        public float4 outer0, outer1, outer2;
        public float4 inner0, inner1, inner2;
        public float4 size;
        public float4 spacing;          // xyz, w: round
        public float4 count;            // xyz, w: shell
        public float4 tint;
        public uint kind;
        public uint flags;
        public float shine;
        public float glow;
        public float blend;
        public float innerScale;
        public float outerScale;
        public float pad;
    };

    /// An object: its box and its parts (first, count). Object 0 is the header: first is how
    /// many objects follow it. Laid out as bvh.Node is, to build a tree over them one day.
    public struct Object
    {
        public float3 low;
        public uint first;
        public float3 high;
        public uint count;

        public property Bounds box => Bounds(low, high);
    };

    /// Where a march met the scene: whether, how far along, where, facing which way, which
    /// object, and the steps it took.
    public struct Shot
    {
        public bool found;
        public float t;
        public float3 position;
        public float3 normal;
        public uint object;
        public uint steps;
        /// Met where the ray leaves the room it started in, worked out rather than marched.
        public bool wall;
    };

    // ---- recording ------------------------------------------------------------------

    /// A placement's world-to-local as three rows (xyz, w the move).
    void rowsOf(Placement3 at, out float4 r0, out float4 r1, out float4 r2)
    {
        float3 c0 = unrotate3(float3(1.0, 0.0, 0.0), at.angles);
        float3 c1 = unrotate3(float3(0.0, 1.0, 0.0), at.angles);
        float3 c2 = unrotate3(float3(0.0, 0.0, 1.0), at.angles);
        float s = 1.0 / at.scale;
        r0 = float4(float3(c0.x, c1.x, c2.x) * s, 0.0);
        r1 = float4(float3(c0.y, c1.y, c2.y) * s, 0.0);
        r2 = float4(float3(c0.z, c1.z, c2.z) * s, 0.0);
        r0.w = -dot(r0.xyz, at.offset);
        r1.w = -dot(r1.xyz, at.offset);
        r2.w = -dot(r2.xyz, at.offset);
    }

    /// A solid as a part, in `m`, doing `op` to its object.
    public Part partOf(Solid solid, Material m, uint op, float blend)
    {
        Part p;
        rowsOf(solid.placement3, p.outer0, p.outer1, p.outer2);
        rowsOf(solid.inner, p.inner0, p.inner1, p.inner2);
        p.size = solid.size;
        p.spacing = float4(solid.spacing, solid.round);
        p.count = float4(solid.count, solid.shell);
        p.tint = m.base;
        p.kind = solid.kind;
        p.flags = solid.flags | op;
        p.shine = m.shine;
        p.glow = m.glow;
        p.blend = blend;
        p.innerScale = solid.inner.scale;
        p.outerScale = solid.placement3.scale;
        p.pad = 0.0;
        return p;
    }

    /// How far a kind reaches from its centre, in its own space.
    float3 reachOf(uint kind, float4 size)
    {
        switch (kind)
        {
        case BLOCK: return size.xyz * 0.5;
        case ORB: return float3(size.x);
        case PILLAR: return float3(size.x, size.y * 0.5, size.x);
        case PILL: return float3(size.x, size.y * 0.5 + size.x, size.x);
        case HOOP: return float3(size.x + size.y, size.y, size.x + size.y);
        case CONE: return float3(size.x, size.y * 0.5, size.x);
        default: return float3(ENDLESS);
        }
    }

    /// A box through a placement: round its eight corners, placed.
    Bounds placed(Bounds b, Placement3 at)
    {
        Bounds r = Bounds(float3(1e30), float3(-1e30));
        for (uint k = 0; k < 8; k++)
        {
            float3 c = float3((k & 1) != 0 ? b.high.x : b.low.x, (k & 2) != 0 ? b.high.y : b.low.y, (k & 4) != 0 ? b.high.z : b.low.z);
            float3 w = at.toWorld(c);
            r.low = min(r.low, w);
            r.high = max(r.high, w);
        }
        return r;
    }

    /// The box round a mirror: each mirrored axis as wide on both sides.
    Bounds mirroredBox(Bounds b, uint flags)
    {
        bool3 on = bool3((flags & MIRROR_X) != 0, (flags & MIRROR_Y) != 0, (flags & MIRROR_Z) != 0);
        float3 most = max(abs(b.low), abs(b.high));
        return Bounds(select(on, -most, b.low), select(on, most, b.high));
    }

    /// The world box round a solid, grown by its rounding and shell: everywhere for a plane
    /// or an inverted solid.
    public Bounds boundsOf(Solid s)
    {
        float3 reach = reachOf(s.kind, s.size) + s.round + s.shell * 0.5;
        if ((s.flags & INVERTED) != 0 || reach.x >= ENDLESS)
            return Bounds(float3(-ENDLESS * 2.0), float3(ENDLESS * 2.0));
        Bounds b = placed(Bounds(-reach, reach), s.inner);
        bool mirrors = (s.flags & (MIRROR_X | MIRROR_Y | MIRROR_Z)) != 0;
        bool mirrorFirst = (s.flags & MIRROR_FIRST) != 0;
        // Undone innermost first: the op applied to p last.
        if (mirrors && !mirrorFirst)
            b = mirroredBox(b, s.flags);
        if ((s.flags & COPIES) != 0)
            b = Bounds(b.low - s.count * s.spacing, b.high + s.count * s.spacing);
        if (mirrors && mirrorFirst)
            b = mirroredBox(b, s.flags);
        return placed(b, s.placement3);
    }

    // ---- distances ------------------------------------------------------------------

    /// How far q, in a kind's own space, is from its surface: negative inside.
    public float kindDistance(uint kind, float4 size, float3 q)
    {
        switch (kind)
        {
        case BLOCK:
        {
            float r = min(size.w, min(size.x, min(size.y, size.z)) * 0.5);
            float3 d = abs(q) - size.xyz * 0.5 + r;
            return length(max(d, 0.0)) + min(max(d.x, max(d.y, d.z)), 0.0) - r;
        }
        case ORB:
            return length(q) - size.x;
        case PLANE:
            return dot(q, size.xyz);
        case PILLAR:
        {
            float2 d = float2(length(q.xz) - size.x, abs(q.y) - size.y * 0.5);
            return min(max(d.x, d.y), 0.0) + length(max(d, 0.0));
        }
        case PILL:
        {
            float3 c = q;
            c.y -= clamp(c.y, -size.y * 0.5, size.y * 0.5);
            return length(c) - size.x;
        }
        case HOOP:
            return length(float2(length(q.xz) - size.x, q.y)) - size.y;
        case CONE:
        {
            // Quilez's capped cone with its top radius 0, up as -y.
            float h = size.y * 0.5;
            float2 w = float2(length(q.xz), -q.y);
            float2 k1 = float2(0.0, h);
            float2 k2 = float2(-size.x, 2.0 * h);
            float2 ca = float2(w.x - min(w.x, w.y < 0.0 ? size.x : 0.0), abs(w.y) - h);
            float2 cb = w - k1 + k2 * saturate(dot(k1 - w, k2) / dot(k2, k2));
            float s = cb.x < 0.0 && ca.y < 0.0 ? -1.0 : 1.0;
            return s * sqrt(min(dot(ca, ca), dot(cb, cb)));
        }
        default:
            return 1e30;
        }
    }

    /// @hidden
    public float3 applied(float4 r0, float4 r1, float4 r2, float3 p) => float3(dot(r0.xyz, p) + r0.w, dot(r1.xyz, p) + r1.w, dot(r2.xyz, p) + r2.w);

    float3 mirroredPoint(float3 q, uint flags)
    {
        return select(bool3((flags & MIRROR_X) != 0, (flags & MIRROR_Y) != 0, (flags & MIRROR_Z) != 0), abs(q), q);
    }

    float3 copiedPoint(float3 q, float4 spacing, float4 count)
    {
        float3 step = max(spacing.xyz, 1e-5);
        float3 n = clamp(round(q / step), -count.xyz, count.xyz);
        return q - select(spacing.xyz > 0.0, n * step, float3(0.0));
    }

    /// How far world point p is from a part's solid: negative inside.
    public float partDistance(Part a, float3 p)
    {
        float3 q = applied(a.outer0, a.outer1, a.outer2, p);
        bool mirrors = (a.flags & (MIRROR_X | MIRROR_Y | MIRROR_Z)) != 0;
        bool mirrorFirst = (a.flags & MIRROR_FIRST) != 0;
        if (mirrors && mirrorFirst)
            q = mirroredPoint(q, a.flags);
        if ((a.flags & COPIES) != 0)
            q = copiedPoint(q, a.spacing, a.count);
        if (mirrors && !mirrorFirst)
            q = mirroredPoint(q, a.flags);
        float d = kindDistance(a.kind, a.size, applied(a.inner0, a.inner1, a.inner2, q)) * a.innerScale - a.spacing.w;
        if ((a.flags & SHELLED) != 0)
            d = abs(d) - a.count.w * 0.5;
        if ((a.flags & INVERTED) != 0)
            d = -d;
        return d * a.outerScale;
    }

    /// How far world point p is from an object: its parts, in order.
    public float objectDistance(List<Part> parts, Object o, float3 p)
    {
        float d = 1e30;
        for (uint k = o.first; k < o.first + o.count; k++)
        {
            Part a = parts[k];
            float e = partDistance(a, p);
            uint op = a.flags & 3u;
            if (op == ADD)
                d = min(d, e);
            else if (op == MELT)
            {
                float b = max(a.blend, 1e-5);
                float h = saturate(0.5 + 0.5 * (e - d) / b);
                d = lerp(e, d, h) - b * h * (1.0 - h);
            }
            else if (op == CUT)
            {
                if (a.blend <= 0.0)
                    d = max(d, -e);
                else
                {
                    float h = saturate(0.5 - 0.5 * (-e - d) / a.blend);
                    d = lerp(-e, d, h) + a.blend * h * (1.0 - h);
                }
            }
            else
                d = max(d, e);
        }
        return d;
    }

    /// An object's material at p (on its surface): its parts' materials, melts blended.
    public Material objectMaterial(List<Part> parts, Object o, float3 p)
    {
        float d = 1e30;
        Material m = Material(colours.white);
        for (uint k = o.first; k < o.first + o.count; k++)
        {
            Part a = parts[k];
            uint op = a.flags & 3u;
            if (op != ADD && op != MELT)
                continue;
            float e = partDistance(a, p);
            Material here = Material(a.tint, a.shine, a.glow);
            if (op == ADD)
            {
                if (e < d)
                {
                    d = e;
                    m = here;
                }
                continue;
            }
            float b = max(a.blend, 1e-5);
            float h = saturate(0.5 + 0.5 * (e - d) / b);
            m = here.mixed(m, h);
            d = lerp(e, d, h) - b * h * (1.0 - h);
        }
        return m;
    }

    /// How far p is from an object's box: 0 inside, never more than the way to its surface.
    public float boxDistance(Object o, float3 p) => length(max(max(o.low - p, p - o.high), 0.0));

    /// How many objects the scene holds.
    public uint objectCount(List<Object> objects) => objects[0].first;

    /// Whether an object's box is everywhere (a plane, an inverted solid).
    /// @hidden
    public bool endless(Object o) => o.high.x - o.low.x > ENDLESS;
}
