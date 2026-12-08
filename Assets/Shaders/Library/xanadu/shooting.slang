// xanadu.shooting: shooting a scene xanadu.scene recorded, under the same scene. namespace: which
// objects each tile sees and which can shadow it, rays marched through only the boxes they cross,
// soft shadows and occlusion, and the lit picture (scene.shot) or what a shared scene's makers
// write (scene.shoot, scene.surface).
module shooting;
import xanadu.stage;
import xanadu.math;
import xanadu.colour;
import xanadu.colours;
import xanadu.space;
import xanadu.march;
import xanadu.light;
import xanadu.scene;

public namespace scene
{
    // ---- shooting -------------------------------------------------------------------

    groupshared uint seen[LISTED];
    groupshared uint seenCount;
    groupshared uint shadowing[LISTED];
    groupshared uint shadowingCount;

    /// What a tile sees: inside the four planes through the eye and its corners, nearer than `far`.
    public Frustum tileView(Camera camera, Canvas canvas, float far)
    {
        float2 corners[4] = { group.low, float2(group.high.x, group.low.y), group.high, float2(group.low.x, group.high.y) };
        float3 dirs[4];
        Frustum v;
        v.far = far;
        v.eye = camera.eye;
        for (uint k = 0; k < 4; k++)
            dirs[k] = camera.ray((canvas.uvAt(corners[k]) - 0.5) * canvas.size).direction;
        float3 centre = camera.ray((canvas.uvAt((group.low + group.high) * 0.5) - 0.5) * canvas.size).direction;
        for (uint k = 0; k < 4; k++)
        {
            float3 plane = normalize(cross(dirs[k], dirs[(k + 1) & 3]));
            v.planes[k] = dot(plane, centre) < 0.0 ? -plane : plane;
        }
        return v;
    }

    /// Everywhere an object's shadow can fall: its box swept away from the sun and each lamp.
    Bounds shadowBox(Object o, Lighting light)
    {
        Bounds r = o.box;
        // A soft shadow's edge spreads as it goes (Quilez's penumbra, far / hardness wide at the far end): the far
        // end of the sweep grows by it, so tiles in the edge still list the object.
        float spread = light.far / max(light.shadows, 1e-3);
        if (any(light.sunlight.rgb > 0.0))
        {
            float3 away = -light.sun * light.far;
            r.low = min(r.low, o.low + away - spread);
            r.high = max(r.high, o.high + away + spread);
        }
        for (uint l = 0; l < light.lamps; l++)
        {
            for (uint k = 0; k < 8; k++)
            {
                float3 c = float3((k & 1) != 0 ? o.high.x : o.low.x, (k & 2) != 0 ? o.high.y : o.low.y, (k & 4) != 0 ? o.high.z : o.low.z);
                float3 w = c + normalize(c - light.lampAt[l].xyz + 1e-3) * light.far;
                r.low = min(r.low, w - spread);
                r.high = max(r.high, w + spread);
            }
        }
        return r;
    }

    /// The tile's lists: the objects it sees, and those whose shadows can fall in it. Every
    /// thread of the tile calls it (it waits for them all).
    void listTile(List<Object> objects, Frustum v, Lighting light)
    {
        if (group.index == 0)
        {
            seenCount = 0;
            shadowingCount = 0;
        }
        GroupMemoryBarrierWithGroupSync();
        uint n = objectCount(objects);
        bool shadows = light.shadows > 0.0;
        for (uint k = group.index; k < n; k += group.threads)
        {
            Object o = objects[1 + k];
            bool always = endless(o);
            uint at;
            // Seen, or near enough to close in what is: occlusion asks the seen list, and a floor beside an
            // object the tile doesn't see is still darkened by it.
            if (always || v.sees(o.box.grown(Lighting.OCCLUSION_REACH)))
            {
                InterlockedAdd(seenCount, 1, at);
                if (at < LISTED)
                    seen[at] = k;
            }
            if (shadows && (always || v.sees(shadowBox(o, light))))
            {
                InterlockedAdd(shadowingCount, 1, at);
                if (at < LISTED)
                    shadowing[at] = k;
            }
        }
        GroupMemoryBarrierWithGroupSync();
    }

    /// The objects one ray marches at once: the RAY whose boxes it enters first, past `from`.
    struct RayList
    {
        uint id[RAY];
        float enter[RAY];
        float leave[RAY];
        uint kept;
        /// The nearest entry of anything left out: march no further before gathering again.
        float cut;

        [mutating]
        void gather(List<Object> objects, Ray ray, float from, float limit, bool listed, uint skip)
        {
            kept = 0;
            cut = limit;
            float3 inverse = 1.0 / ray.direction;
            uint n = listed ? seenCount : objectCount(objects);
            for (uint k = 0; k < n; k++)
            {
                uint who = listed ? seen[k] : k;
                if (who == skip)
                    continue;
                Object o = objects[1 + who];
                Span s = endless(o) ? Span(0.0, limit) : o.box.entered(ray, inverse);
                if (s.missed || s.far < from || s.near >= limit)
                    continue;
                add(who, s);
            }
        }

        [mutating]
        void add(uint who, Span s)
        {
            if (kept == RAY)
            {
                if (s.near >= enter[RAY - 1])
                {
                    cut = min(cut, s.near);
                    return;
                }
                cut = min(cut, enter[RAY - 1]);
                kept--;
            }
            int at = int(kept);
            for (; at > 0 && enter[at - 1] > s.near; at--)
            {
                id[at] = id[at - 1];
                enter[at] = enter[at - 1];
                leave[at] = leave[at - 1];
            }
            id[at] = who;
            enter[at] = s.near;
            leave[at] = s.far;
            kept++;
        }

        /// A safe step from t along the ray (p there): how far each object still ahead is,
        /// worked out fully only for those whose box the ray is in or about to enter.
        float distance(List<Part> parts, List<Object> objects, float3 p, float t, inout uint nearest)
        {
            float d = 1e30;
            for (uint k = 0; k < kept; k++)
            {
                if (t > leave[k])
                    continue;
                float ahead = enter[k] - t;
                if (ahead > 1.0)
                {
                    d = min(d, ahead);
                    continue;
                }
                float e = objectDistance(parts, objects[1 + id[k]], p);
                if (e < d)
                {
                    d = e;
                    nearest = id[k];
                }
            }
            return d;
        }

        /// How far p is from what is near it of the list: for the normal at a hit.
        float near(List<Part> parts, List<Object> objects, float3 p, float reach)
        {
            float d = 1e30;
            for (uint k = 0; k < kept; k++)
            {
                Object o = objects[1 + id[k]];
                if (boxDistance(o, p) <= reach)
                    d = min(d, objectDistance(parts, o, p));
            }
            return d;
        }
    };

    /// The ray marched through the scene out to `limit`, gathering what it crosses as it goes. It stops
    /// within `pixel` of the surface per pixel of distance (half a pixel's width: 0.5 / the camera's
    /// focal), finer gains nothing on screen; the hit's normal only when `normal` asks for it.
    public Shot marched(List<Part> parts, List<Object> objects, Ray ray, float limit, bool listed,
        float pixel = 2e-4, bool normal = true, float start = 0.0)
    {
        Shot s = {};
        RayList list = {};
        float from = start;
        // A room the ray starts in is met where the ray leaves it, worked out, not marched: walls and floor are
        // most of a room's pixels, and they then cost no steps at all (depth only: the resolve finds its normal).
        uint room = NONE;
        float wall = limit;
        if (!normal)
            room = roomAround(parts, objects, ray, listed, wall);
        limit = min(limit, wall);
        for (uint round = 0; round < ROUNDS; round++)
        {
            list.gather(objects, ray, from, limit, listed, room);
            if (list.kept == 0)
                break;
            float end = min(list.cut, limit);
            float t = max(from, list.enter[0]);
            for (; s.steps < 256 && t <= end; s.steps++)
            {
                float3 p = ray.at(t);
                uint nearest = 0;
                float d = list.distance(parts, objects, p, t, nearest);
                float close = max(0.05, t * pixel);
                if (d < close)
                {
                    s.found = true;
                    s.t = t;
                    s.position = p;
                    s.object = nearest;
                    if (!normal)
                        return s;
                    float e = max(0.5, t * 5e-4);
                    const float2 k = float2(1.0, -1.0);
                    s.normal = normalize(k.xyy * list.near(parts, objects, p + k.xyy * e, 4.0 * e) + k.yyx * list.near(parts, objects, p + k.yyx * e, 4.0 * e)
                                       + k.yxy * list.near(parts, objects, p + k.yxy * e, 4.0 * e) + k.xxx * list.near(parts, objects, p + k.xxx * e, 4.0 * e));
                    return s;
                }
                t += d;
            }
            if (list.cut >= limit || s.steps >= 256)
                break;
            from = list.cut;
        }
        if (room != NONE && wall <= limit)
        {
            s.found = true;
            s.t = wall;
            s.position = ray.at(wall);
            s.object = room;
            s.wall = true;
        }
        return s;
    }

    /// No object.
    static const uint NONE = 0xFFFFFFFFu;

    /// Whether an object is a hollow: one plain inverted convex solid (a room, a dome), so from anywhere inside
    /// it, nothing of it stands between two points. Its one part in `a`.
    bool hollow(List<Part> parts, Object o, out Part a)
    {
        a = parts[o.first];
        return o.count == 1 && (a.flags & 3u) == ADD && (a.flags & ~3u) == INVERTED && a.spacing.w == 0.0
            && (a.kind == BLOCK || a.kind == ORB || a.kind == PILLAR || a.kind == PILL);
    }

    /// The square-cornered hollow block the ray starts inside, if any, and in `exit` how far along it leaves it.
    uint roomAround(List<Part> parts, List<Object> objects, Ray ray, bool listed, inout float exit)
    {
        uint found = NONE;
        uint n = listed ? seenCount : objectCount(objects);
        for (uint k = 0; k < n; k++)
        {
            uint who = listed ? seen[k] : k;
            Object o = objects[1 + who];
            Part a;
            if (!endless(o) || !hollow(parts, o, a) || a.kind != BLOCK || a.size.w != 0.0 || (a.flags & SHELLED) != 0)
                continue;
            // The ray in the block's own space: both places are affine, so t carries over.
            float3 origin = applied(a.inner0, a.inner1, a.inner2, applied(a.outer0, a.outer1, a.outer2, ray.origin));
            float3 way = turnedBy(a.inner0, a.inner1, a.inner2, turnedBy(a.outer0, a.outer1, a.outer2, ray.direction));
            float3 half = a.size.xyz * 0.5;
            if (any(abs(origin) >= half))
                continue;
            float3 leave = (sign(way) * half - origin) / select(abs(way) < 1e-9, float3(1e-9), way);
            float t = min(leave.x, min(leave.y, leave.z));
            if (t < exit)
            {
                exit = t;
                found = who;
            }
        }
        return found;
    }

    float3 turnedBy(float4 r0, float4 r1, float4 r2, float3 v) => float3(dot(r0.xyz, v), dot(r1.xyz, v), dot(r2.xyz, v));

    /// How much of the light towards `toLight` reaches p, 0..1, looking `far`: soft at
    /// `hardness` (Quilez's penumbra from the closest miss). Only the tile's shadowing objects
    /// whose box the way passes near are asked, and fully only when near enough to darken it.
    public float shadow(List<Part> parts, List<Object> objects, float3 p, float3 toLight, float far,
        float hardness, bool listed)
    {
        uint ids[SHADOW_RAY];
        uint kept = 0;
        Ray ray = Ray(p, toLight);
        float3 inverse = 1.0 / toLight;
        float margin = far / max(hardness, 1e-3);
        uint n = listed ? shadowingCount : objectCount(objects);
        for (uint k = 0; k < n && kept < SHADOW_RAY; k++)
        {
            uint who = listed ? shadowing[k] : k;
            Object o = objects[1 + who];
            // A hollow round both the point and the light (a room with its lamp inside) can't come between them.
            Part a;
            if (hollow(parts, o, a) && partDistance(a, p) > -1.0 && partDistance(a, ray.at(far)) > 0.0)
                continue;
            if (!endless(o))
            {
                Span s = o.box.grown(margin).entered(ray, inverse);
                if (s.missed || s.near > far)
                    continue;
            }
            ids[kept++] = who;
        }
        if (kept == 0)
            return 1.0;

        float lit = 1.0;
        float t = 1.0;
        for (uint step = 0; step < 40 && t < far; step++)
        {
            float3 q = ray.at(t);
            float matters = t / max(hardness, 1e-3) + 1.0;   // nearer than this darkens
            float h = 1e30, move = 1e30;
            for (uint k = 0; k < kept; k++)
            {
                Object o = objects[1 + ids[k]];
                float b = boxDistance(o, q);
                if (b > matters)
                {
                    move = min(move, b);
                    continue;
                }
                float e = objectDistance(parts, o, q);
                h = min(h, e);
                move = min(move, e);
            }
            lit = min(lit, hardness * h / t);
            // In full shadow already: nothing further can lighten it.
            if (h < 0.05 || lit < 0.01)
                return 0.0;
            // Steps no finer than the penumbra can show at this distance.
            t += clamp(move, max(1.0, t * 0.01), 400.0);
        }
        return saturate(lit);
    }

    /// How open p is, 0..1: 1 out in the open, less in creases and corners. Five steps out
    /// along the normal, `reach` pixels in all; an object only counts where its box is nearer
    /// than the step.
    public float occlusion(List<Part> parts, List<Object> objects, float3 p, float3 normal, float reach, bool listed)
    {
        float closed = 0.0;
        float weight = 1.0;
        uint n = listed ? seenCount : objectCount(objects);
        for (uint i = 1; i <= 5; i++)
        {
            float h = reach * i / 5.0;
            float3 q = p + normal * h;
            float d = h;
            for (uint k = 0; k < n; k++)
            {
                Object o = objects[1 + (listed ? seen[k] : k)];
                if (boxDistance(o, q) < d)
                    d = min(d, objectDistance(parts, o, q));
            }
            closed += (h - d) / reach * weight;
            weight *= 0.6;
        }
        return saturate(1.0 - closed * 1.5);
    }

    /// A recorded scene as a shadow caster, for Lighting.lit and deferred: its soft shadows and
    /// its occlusion, asked of the tile's lists when `listed`.
    public struct Shadows : IShadows
    {
        List<Part> parts;
        List<Object> objects;
        bool listed;

        public __init(List<Part> parts, List<Object> objects, bool listed)
        {
            this.parts = parts;
            this.objects = objects;
            this.listed = listed;
        }

        public float shadow(uint light, float3 p, float3 toLight, float far, float hardness)
        {
            return scene.shadow(parts, objects, p, toLight, far, hardness, listed);
        }

        public float open(float3 p, float3 normal, float reach) => occlusion(parts, objects, p, normal, reach, listed);
    };

    /// The scene casting shadows on this pixel pass's tile, whoever drew what is there: lists
    /// the tile first, so every thread of the tile must call it.
    public Shadows shadows(List<Part> parts, List<Object> objects, Camera camera, Canvas canvas, Lighting light)
    {
        listTile(objects, tileView(camera, canvas, light.far), light);
        return Shadows(parts, objects, seenCount <= LISTED && shadowingCount <= LISTED);
    }

    /// A hit lit: Lighting.lit with the scene's own shadows and occlusion.
    public colour lit(List<Part> parts, List<Object> objects, Shot hit, Ray ray, Camera camera, Lighting light, bool listed)
    {
        Surface s = Surface(hit.normal, objectMaterial(parts, objects[1 + hit.object], hit.position));
        return light.lit(s, hit.position, camera, Shadows(parts, objects, listed));
    }

    /// The scene through `camera` into this pixel pass's Visibility, out to `light.far` but only
    /// where it is nearer than what is there already: draw cheap things first and the march
    /// stops at them, so pixels they cover cost little. Lists the tile, so every thread of the
    /// tile must call it. Rebuild what it found with scene.surface and light it once after.
    public void shoot(List<Part> parts, List<Object> objects, Camera camera, Canvas canvas, Lighting light, Visibility into,
        float start = 0.0)
    {
        listTile(objects, tileView(camera, canvas, light.far), light);
        bool listed = seenCount <= LISTED && shadowingCount <= LISTED;
        float drawn = into.depthAt(group.pixel);
        float limit = drawn < Visibility.EMPTY * 0.5 ? min(light.far, camera.along(canvas.centred, drawn)) : light.far;
        // Depth and whose only: the resolve works the normal out, and half a pixel is close enough.
        Shot hit = marched(parts, objects, camera.ray(canvas.centred), limit, listed, 0.5 / camera.focal, false, min(start, limit));
        if (hit.found)
            into.put(group.pixel, camera.screenDepth(hit.position), makers.sdf(hit.object));
    }

    /// How far a cone through this pixel pass's texel (`every` pixels across, of a smaller image)
    /// gets before anything but a room it starts in comes within it: no ray through those pixels
    /// meets anything nearer, so shoot can start them there (Docs/render-graph.md "The shared scene").
    /// Lists the tile, so every thread of it must call it.
    public float coneDepth(List<Part> parts, List<Object> objects, Camera camera, Canvas canvas, Lighting light, uint every)
    {
        listTile(objects, tileView(camera, canvas, light.far), light);
        bool listed = seenCount <= LISTED && shadowingCount <= LISTED;
        // The cone takes in the texel's corners: half its diagonal, per pixel of distance.
        float spread = float(every) * 0.7072 / camera.focal;
        Shot hit = marched(parts, objects, camera.ray(canvas.centred), light.far, listed, spread, false);
        // Rooms are met where each ray leaves them, not here: a hit on one says nothing for the others.
        if (!hit.found || hit.wall)
            return light.far;
        return max(hit.t * (1.0 - spread) - 1.0, 0.0);
    }

    /// The surface of the object a pixel shows (a makers.sdf id, as shoot writes it): its normal
    /// from that object's field round the point, its material there, melts blended.
    public Surface surface(List<Part> parts, List<Object> objects, Seen seen)
    {
        Object o = objects[1 + makers.index(seen.id)];
        float3 p = seen.position;
        float e = max(0.5, length(p - seen.ray.origin) * 5e-4);
        const float2 k = float2(1.0, -1.0);
        float3 n = k.xyy * objectDistance(parts, o, p + k.xyy * e) + k.yyx * objectDistance(parts, o, p + k.yyx * e)
                 + k.yxy * objectDistance(parts, o, p + k.yxy * e) + k.xxx * objectDistance(parts, o, p + k.xxx * e);
        return Surface(n, objectMaterial(parts, o, p));
    }

    /// The heat scale the cost views use: dark, red, yellow, white.
    float3 heat(float x)
    {
        x = saturate(x);
        return saturate(float3(1.5 * x, 2.2 * x - 0.6, 3.0 * x - 2.0) + float3(0.05, 0.04, 0.12) * (1.0 - x));
    }

    /// What `shot` shows: the picture, or what it cost.
    public static const uint LIT = 0, STEPS = 1, TILE_LISTS = 2, NORMALS = 3;

    /// The scene through `camera` at this [Pixels] pass's pixel, in `light`: the tile lists what
    /// it sees and what can shadow it, the ray marches what it crosses, the hit is lit. `depth`
    /// is how far into the screen it is, for present (1e6 for the background; 0 where nothing
    /// shows). Every thread of the tile must call it. `view` shows the cost instead:
    /// scene.STEPS, scene.TILE_LISTS (red where a list overflowed), scene.NORMALS.
    public colour shot(List<Part> parts, List<Object> objects, Camera camera, Canvas canvas, Lighting light,
        out float depth, uint view = LIT)
    {
        depth = 0.0;
        listTile(objects, tileView(camera, canvas, light.far), light);
        bool listed = seenCount <= LISTED && shadowingCount <= LISTED;

        Ray ray = camera.ray(canvas.centred);
        Shot hit = marched(parts, objects, ray, light.far, listed);
        if (view == STEPS)
            return colour(heat(hit.steps / 128.0), 1.0);
        if (view == TILE_LISTS)
            return colour(!listed ? float3(0.9, 0.12, 0.2) : heat(max(seenCount, shadowingCount) / 64.0), 1.0);
        if (!hit.found)
        {
            if (light.background.a > 0.0)
                depth = 1e6;
            return light.background;
        }
        depth = camera.screenDepth(hit.position);
        if (view == NORMALS)
            return colour(hit.normal * 0.5 + 0.5, 1.0);
        return lit(parts, objects, hit, ray, camera, light, listed);
    }

    /// The scene through `camera` at this pixel system's pixel, in `light`, when the depth is not needed.
    public colour shot(List<Part> parts, List<Object> objects, Camera camera, Canvas canvas, Lighting light,
        uint view = LIT)
    {
        float depth;
        return shot(parts, objects, camera, canvas, light, depth, view);
    }
}
