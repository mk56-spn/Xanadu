module misc.shard_wall;
use engine.view;
use engine.mesh;
import xanadu.surfaces;
import xanadu.space;

// SHARD WALL: six engine.mesh shapes, each drawn as its own loose triangles (Shards), every triangle's corners worked
// out each frame from its shape's own data (meshPoint, meshBoxPoint) where it now is. On a loop every triangle leaves
// its shape on an arc, spinning, for a place in one flat wall of triangles, waits there while the wall ripples, then
// goes back to where its shape has turned to since. Nothing is copied: a triangle reads its shape's Radius, Extent and
// Transform the way the shape's own meshes would.
//
// Run: ./run.sh game --stack=misc/shard_wall

public const float ShardPeriod = 11.0;   // seconds a loop
public const float ShardOut = 2.0;       // when the first leave their shapes
public const float ShardBack = 7.0;      // when the first leave the wall
public const float ShardFlight = 1.6;    // seconds a triangle flies
public const float ShardStagger = 0.9;   // the latest start after the first
public const uint WallColumns = 192u;
public const float WallWidth = 15.0;
public const float3 WallMiddle = float3(0.0, -3.0, 3.5);

/// A shape's triangles: the first one's place among all of them, how many it has, and all there are. Its shape is cut
/// into cells across and down (a box: cells.x each way on each face), two triangles a cell.
public component Shards {
    uint first;
    uint count;
    uint total;
    uint pad;
    uint2 cells;
}

public component Tint {
    float4 colour;
}

/// It turns round the upright axis, this fast (radians a second).
public component Spin {
    float speed;
}

uint shardsOf(uint2 cells, bool box) { return box ? 12u * cells.x * cells.x : 2u * cells.x * cells.y; }

system shard_start once
{
    list uint made[2];   // triangles in all; whether the scene is made
    list float began[1]; // when it was made: the loop counts from here
    if (made[1] != 0u) return;
    made[1] = 1u;
    began[0] = time;

    let cam = spawn;
    View view = viewLooking(float3(0.0, -2.6, -10.5), 0.0, 0.03, 0.8);
    add View(row0: view.row0, row1: view.row1, row2: view.row2, row3: view.row3, eye: view.eye) to cam;

    uint first = 0u;

    let s0 = spawn;
    add SphereSurface to s0;
    add Radius(r: 1.05) to s0;
    uint n0 = shardsOf(uint2(48u, 24u), false);
    add Shards(first: first, count: n0, total: 0u, pad: 0u, cells: uint2(48u, 24u)) to s0;
    add Tint(colour: float4(0.95, 0.42, 0.22, 1.0)) to s0;
    add Spin(speed: 0.45) to s0;
    add Transform(offset: float3(-4.6, -2.0, 0.0), scale: 1.0, angles: float3(0.3, 0.0, 0.2), pad: 0.0) to s0;
    first += n0;

    let s1 = spawn;
    add TorusSurface to s1;
    add Radius(r: 1.0) to s1;
    add Thickness(t: 0.38) to s1;
    uint n1 = shardsOf(uint2(64u, 24u), false);
    add Shards(first: first, count: n1, total: 0u, pad: 0u, cells: uint2(64u, 24u)) to s1;
    add Tint(colour: float4(0.30, 0.66, 0.95, 1.0)) to s1;
    add Spin(speed: -0.35) to s1;
    add Transform(offset: float3(-1.5, -2.6, 0.4), scale: 1.0, angles: float3(0.3, 0.0, 0.2), pad: 0.0) to s1;
    first += n1;

    let s2 = spawn;
    add BoxSurface to s2;
    add Extent(size: float3(1.6, 1.6, 1.6)) to s2;
    uint n2 = shardsOf(uint2(12u, 12u), true);
    add Shards(first: first, count: n2, total: 0u, pad: 0u, cells: uint2(12u, 12u)) to s2;
    add Tint(colour: float4(0.50, 0.85, 0.38, 1.0)) to s2;
    add Spin(speed: 0.55) to s2;
    add Transform(offset: float3(1.6, -2.0, 0.2), scale: 1.0, angles: float3(0.3, 0.0, 0.2), pad: 0.0) to s2;
    first += n2;

    let s3 = spawn;
    add CapsuleSurface to s3;
    add Radius(r: 0.55) to s3;
    add Length(l: 1.6) to s3;
    uint n3 = shardsOf(uint2(32u, 24u), false);
    add Shards(first: first, count: n3, total: 0u, pad: 0u, cells: uint2(32u, 24u)) to s3;
    add Tint(colour: float4(0.86, 0.40, 0.80, 1.0)) to s3;
    add Spin(speed: -0.5) to s3;
    add Transform(offset: float3(4.4, -2.4, 0.0), scale: 1.0, angles: float3(0.3, 0.0, 0.2), pad: 0.0) to s3;
    first += n3;

    let s4 = spawn;
    add CylinderSurface to s4;
    add Radius(r: 0.7) to s4;
    add Length(l: 1.4) to s4;
    uint n4 = shardsOf(uint2(40u, 8u), false);
    add Shards(first: first, count: n4, total: 0u, pad: 0u, cells: uint2(40u, 8u)) to s4;
    add Tint(colour: float4(0.95, 0.80, 0.30, 1.0)) to s4;
    add Spin(speed: 0.4) to s4;
    add Transform(offset: float3(-3.0, -4.6, -0.6), scale: 1.0, angles: float3(0.3, 0.0, 0.2), pad: 0.0) to s4;
    first += n4;

    let s5 = spawn;
    add SphereSurface to s5;
    add Radius(r: 0.75) to s5;
    uint n5 = shardsOf(uint2(32u, 16u), false);
    add Shards(first: first, count: n5, total: 0u, pad: 0u, cells: uint2(32u, 16u)) to s5;
    add Tint(colour: float4(0.40, 0.90, 0.85, 1.0)) to s5;
    add Spin(speed: -0.6) to s5;
    add Transform(offset: float3(2.9, -4.7, -0.8), scale: 1.0, angles: float3(0.3, 0.0, 0.2), pad: 0.0) to s5;
    first += n5;
    made[0] = first;
}

/// Every shape learns how many triangles there are in all, once they are all made.
system shard_count
    after shard_start
    each entity e (inout Shards s)
{
    s.total = shard_start.made[0];
}

system shard_spin
    each entity e (in Spin s, inout Transform t)
{
    t.angles.y += s.speed * dt;
}

// ── One triangle ───────────────────────────────────────────────────────────────────────────────────────────────────

/// Where on its shape a triangle's corner sits: the shape's own (u, v), as engine.mesh lays them out.
float2 shardUv(Shards s, bool box, uint k, uint corner)
{
    uint2 g = box ? uint2(s.cells.x, s.cells.x) : s.cells;
    uint face = 0u;
    if (box) {
        face = k / (2u * g.x * g.y);
        k = k % (2u * g.x * g.y);
    }
    uint cell = k >> 1u;
    uint2 at = uint2(cell % g.x, cell / g.x);
    static const uint2 even[3] = { uint2(0u, 0u), uint2(1u, 0u), uint2(1u, 1u) };
    static const uint2 odd[3] = { uint2(0u, 0u), uint2(1u, 1u), uint2(0u, 1u) };
    float2 uv = float2(at + ((k & 1u) == 0u ? even[corner] : odd[corner])) / float2(g);
    if (box) uv.x += float(face) * 2.0;
    return uv;
}

/// A corner of entity `id`'s shape at `uv`, where its Transform puts it now.
MeshPoint shardPoint(uint id, Transform t, float2 uv)
{
    if (has<BoxSurface>(id)) return meshBoxPoint(get<Extent>(id).size, t, uv);
    if (has<TorusSurface>(id)) return meshPoint(Torus(get<Radius>(id).r, get<Thickness>(id).t), t, uv);
    if (has<CapsuleSurface>(id)) return meshPoint(Capsule(get<Radius>(id).r, get<Length>(id).l), t, uv);
    if (has<CylinderSurface>(id)) return meshPoint(Cylinder(get<Radius>(id).r, get<Length>(id).l), t, uv);
    return meshPoint(Sphere(get<Radius>(id).r), t, uv);
}

float shardHash(uint x)
{
    x ^= x >> 16u; x *= 0x7FEB352Du; x ^= x >> 15u; x *= 0x846CA68Bu; x ^= x >> 16u;
    return float(x) / 4294967295.0;
}

/// Corner `corner` of the wall's triangle `slot`: rows of triangles pointing up and down in turn, edge to edge.
float3 shardWall(uint slot, uint total, uint corner)
{
    uint rows = (total + WallColumns - 1u) / WallColumns;
    float a = WallWidth / (float(WallColumns) * 0.5 + 0.5);
    float h = a * 0.8660254;
    uint row = slot / WallColumns, col = slot % WallColumns;
    float x0 = -WallWidth * 0.5 + float(col) * a * 0.5;
    float y0 = -float(rows) * h * 0.5 + float(row) * h;
    bool up = ((row + col) & 1u) == 0u;
    float2 p = corner == 0u ? float2(x0, up ? y0 + h : y0)
        : (corner == 1u ? float2(x0 + a, up ? y0 + h : y0) : float2(x0 + a * 0.5, up ? y0 : y0 + h));
    float ripple = 0.18 * sin(p.x * 0.9 + time * 2.4) * sin(p.y * 1.3 - time * 1.7);
    return WallMiddle + float3(p, ripple);
}

/// `v` turned by `angle` round unit axis `k`.
float3 shardTurn(float3 v, float3 k, float angle)
{
    float c = cos(angle), s = sin(angle);
    return v * c + cross(k, v) * s + k * dot(k, v) * (1.0 - c);
}

float shardEase(float x) { return x * x * (3.0 - 2.0 * x); }

/// How far triangle `j` is from its shape to the wall now: 0 on its shape, 1 in the wall.
float shardAway(uint j, float began)
{
    float at = fmod(max(time - began, 0.0), ShardPeriod);
    float late = shardHash(j * 3u + 1u) * ShardStagger;
    float leave = shardEase(saturate((at - ShardOut - late) / ShardFlight));
    float home = shardEase(saturate((at - ShardBack - late) / ShardFlight));
    return leave - home;
}

// ── Drawing ────────────────────────────────────────────────────────────────────────────────────────────────────────
// A meshlet is 32 of a shape's triangles, three corners of their own each, so each can fly by itself.

system shard_mesh
    each meshlet m (96 corners, 32 triangles) of entity e (in Shards s, in Transform t)
    parts (s.count + 31u) / 32u
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    uint first = m.part * 32u;
    uint n = view == 0u || s.total == 0u || first >= s.count ? 0u : min(32u, s.count - first);
    m.setCounts(n * 3u, n);
    if (m.thread < n) {
        View v = get<View>(view - 1u);
        uint k = first + m.thread;
        uint j = s.first + k;
        bool box = has<BoxSurface>(e.id);
        uint slot = (j * 7919u + 13u) % s.total;
        float f = shardAway(j, shard_start.began[0]);
        float lift = sin(3.1415927 * f);

        MeshPoint home[3];
        float3 wall[3];
        for (uint c = 0u; c < 3u; c++) {
            home[c] = shardPoint(e.id, t, shardUv(s, box, k, c));
            wall[c] = shardWall(slot, s.total, c);
        }
        float3 fromHome = (home[0].at + home[1].at + home[2].at) / 3.0;
        float3 fromWall = (wall[0] + wall[1] + wall[2]) / 3.0;
        // Up and towards the eye on the way, a little to one side, and turning about an axis of its own.
        float3 arc = float3(shardHash(j * 5u + 2u) - 0.5, -1.0, -0.7) * (1.2 + 1.6 * shardHash(j * 7u + 3u));
        float3 axis = normalize(float3(shardHash(j * 11u + 4u), shardHash(j * 13u + 5u), shardHash(j * 17u + 6u)) - 0.5 + 1e-4);
        float turn = lift * 3.1415927 * (1.0 + 2.0 * shardHash(j * 19u + 7u));
        float3 middle = lerp(fromHome, fromWall, f) + arc * lift;

        for (uint c = 0u; c < 3u; c++) {
            float3 p = middle + shardTurn(lerp(home[c].at - fromHome, wall[c] - fromWall, f), axis, turn);
            float3 nrm = shardTurn(normalize(lerp(home[c].normal, float3(0.0, 0.0, -1.0), f)), axis, turn);
            m.setCorner(m.thread * 3u + c, viewClip(v, p), float2(f, shardHash(j)), float2(lift, shardHash(j)),
                float2(1.0, 1.0), p, nrm);
        }
        m.setTriangle(m.thread, m.thread * 3u, m.thread * 3u + 1u, m.thread * 3u + 2u);
    }
    raster m;
}

/// Lit from above and behind the eye, with a rim; hotter while it flies, a shade of its own in the wall.
[Opaque]
system shard_look
    each fragment px of entity e (in Shards s, in Tint c)
{
    uint view = view_find.found[0];
    View v = get<View>(view - 1u);
    float3 toEye = normalize(v.eye.xyz - px.worldPos);
    float3 n = normalize(px.normal);
    if (dot(n, toEye) < 0.0) n = -n;
    float3 sun = normalize(float3(-0.45, -0.8, -0.55));
    float lit = 0.18 + 0.82 * saturate(dot(n, sun));
    float rim = pow(1.0 - saturate(dot(n, toEye)), 3.0);
    float f = px.uv.x, flying = px.local.x, own = px.local.y;
    float3 base = c.colour.rgb * lerp(1.0, 0.75 + 0.5 * own, f);
    float3 colour = base * lit + rim * 0.35 * base + flying * (base * 0.8 + float3(0.25, 0.2, 0.15));
    merge float4(colour, 1.0) into e.target;
}
