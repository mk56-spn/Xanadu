module engine.mesh;
use engine.view;
import xanadu.surfaces;
import xanadu.space;

// Shapes as data, cut into triangles on the GPU every frame (Docs/xslang/lighting.md). A shape is a tag for its kind
// and the atoms it is made of: a sphere is SphereSurface + Radius, a capsule adds Length, a sheet is SheetSurface +
// Size, a box BoxSurface + Extent, a Bézier patch PatchSurface + ControlPoints, a torus TorusSurface + Radius (to the
// tube's middle) + Thickness (the tube's), an open tube CylinderSurface + Radius + Length (its height); each also wears a Transform, and the
// curved ones Cuts. The shape is what xanadu.surfaces
// says it is: the triangles only cover the screen, and a look asks meshPointAt(e, px) for the exact point and normal.
//
// Each frame mesh_cut_* works out from the eye how many cells a shape is cut into (about MeshCellPixels a cell), and
// draw prep gives it a meshlet a tile of up to 8 x 8 cells; mesh_* builds each tile's corners from the shape.
//
// Space is xanadu.space's: y down. px.uv in a look is the shape's own (u, v).

public const uint MeshTileCells = 8u;
public const float MeshCellPixels = 12.0;

/// What kind of shape: one tag each.
public tag SphereSurface;
public tag CapsuleSurface;
public tag SheetSurface;
public tag PatchSurface;
public tag BoxSurface;
public tag TorusSurface;
public tag CylinderSurface;

public component Radius {
    float r;
}

public component Length {
    float l;
}

/// How thick a thing is round: a torus's tube.
public component Thickness {
    float t;
}

public component Size {
    float2 size;
}

/// A size in three dimensions: across (x), down (y) and deep (z), edge to edge.
public component Extent {
    float3 size;
}

/// A bicubic Bézier patch's 4 x 4 control points, row by row from the top left (xyz; w unused).
public component ControlPoints {
    float4 points[16];
}

/// Where a thing sits: moved by offset, turned by angles (radians, x then y then z, as rotate3), scaled by scale.
public component Transform {
    float3 offset;
    float scale;
    float3 angles;
    float pad;
}

/// How many cells a shape is cut into across (u) and down (v) this frame.
public component Cuts {
    uint2 cells;
}

/// A point on a shape in the world: where, and its normal (not yet turned to the eye).
public struct MeshPoint {
    float3 at;
    float3 normal;
};

Placement3 meshPlacing(Transform t) { return Placement3(t.offset, t.angles, t.scale); }

/// The world point and normal of surface `s` at `uv`, placed by `t`. The normal comes from the surface's own slopes
/// (a step either side), nudged in from the edges where a pole pinches u. The slopes are taken in the surface's own
/// space and only their cross turned: the scale is the same every way, so turning once points it as turning each
/// would (two turns, not five).
public MeshPoint meshPoint<S : ISurface>(S s, Transform t, float2 uv)
{
    const float h = 0.001;
    float2 at = clamp(uv, float2(h, h), float2(1.0 - h, 1.0 - h));
    float3 du = s.local(at + float2(h, 0.0)) - s.local(at - float2(h, 0.0));
    float3 dv = s.local(at + float2(0.0, h)) - s.local(at - float2(0.0, h));
    MeshPoint p;
    p.at = meshPlacing(t).toWorld(s.local(uv));
    p.normal = normalize(rotate3(cross(dv, du), t.angles));
    return p;
}

Patch meshPatch(ControlPoints c)
{
    Patch p = Patch(float2(1.0, 1.0));
    for (uint i = 0u; i < 16u; i++)
        p.points[i] = c.points[i].xyz;
    return p;
}

float3 meshAxis(uint k) { return k == 0u ? float3(1.0, 0.0, 0.0) : (k == 1u ? float3(0.0, 1.0, 0.0) : float3(0.0, 0.0, 1.0)); }

/// A box's point at `uv`: u is face * 2 + the face's own u (the gap of 1 keeps faces apart as uv is carried across a
/// triangle), v the face's own v. Faces go -x, +x, -y, +y, -z, +z; each face's (u, v) turns so cross(dv, du) points out.
public MeshPoint meshBoxPoint(float3 size, Transform t, float2 uv)
{
    uint face = min(uint(uv.x * 0.5), 5u);
    float2 f = float2(uv.x - float(face) * 2.0, uv.y);
    uint k = face >> 1u;
    float side = (face & 1u) != 0u ? 1.0 : -1.0;
    float3 ea = meshAxis((k + 1u) % 3u), eb = meshAxis((k + 2u) % 3u);
    float3 across = side > 0.0 ? eb : ea, down = side > 0.0 ? ea : eb;
    float3 halfSize = size * 0.5;
    float3 facing = meshAxis(k) * side;
    float3 local = (facing + across * (f.x * 2.0 - 1.0) + down * (f.y * 2.0 - 1.0)) * halfSize;
    MeshPoint p;
    p.at = meshPlacing(t).toWorld(local);
    p.normal = rotate3(facing, t.angles);
    return p;
}

/// Entity `id`'s shape under pixel `px`: what a look calls for the surface there, exact for engine.mesh's shapes (at
/// the pixel's uv), and as the corners carried it for any other (a shape written one point at a time).
public MeshPoint meshPointAt(uint id, SpineFragmentInput px)
{
    float2 uv = px.uv;
    Transform t = get<Transform>(id);
    if (has<SphereSurface>(id)) return meshPoint(Sphere(get<Radius>(id).r), t, uv);
    if (has<CapsuleSurface>(id)) return meshPoint(Capsule(get<Radius>(id).r, get<Length>(id).l), t, uv);
    if (has<PatchSurface>(id)) return meshPoint(meshPatch(get<ControlPoints>(id)), t, uv);
    if (has<BoxSurface>(id)) return meshBoxPoint(get<Extent>(id).size, t, uv);
    if (has<TorusSurface>(id)) return meshPoint(Torus(get<Radius>(id).r, get<Thickness>(id).t), t, uv);
    if (has<CylinderSurface>(id)) return meshPoint(Cylinder(get<Radius>(id).r, get<Length>(id).l), t, uv);
    if (has<SheetSurface>(id)) return meshPoint(Sheet(get<Size>(id).size), t, uv);
    MeshPoint carried;
    carried.at = px.worldPos;
    carried.normal = normalize(px.normal);
    return carried;
}

// ── Cutting into tiles ─────────────────────────────────────────────────────────────────────────────────────────────

/// Meshlets a shape takes: a tile each of up to 8 x 8 cells.
uint meshTiles(Cuts c)
{
    uint2 n = (max(c.cells, uint2(1u, 1u)) + MeshTileCells - 1u) / MeshTileCells;
    return n.x * n.y;
}

/// Tile `part` of a shape cut into `cells`: its first cell, its cells, its corners and triangles.
struct MeshTile {
    uint2 first;
    uint2 cells;
    uint2 total;
    uint corners;
    uint triangles;

    float2 uv(uint corner)
    {
        uint2 at = uint2(corner % (cells.x + 1u), corner / (cells.x + 1u));
        return float2(first + at) / float2(total);
    }

    uint3 triangle(uint i)
    {
        uint cell = i >> 1u;
        uint a = (cell / cells.x) * (cells.x + 1u) + cell % cells.x;
        uint b = a + 1u, c = a + cells.x + 1u, d = c + 1u;
        return (i & 1u) == 0u ? uint3(a, b, d) : uint3(a, d, c);
    }
};

MeshTile meshTile(Cuts c, uint part)
{
    MeshTile t;
    t.total = max(c.cells, uint2(1u, 1u));
    uint across = (t.total.x + MeshTileCells - 1u) / MeshTileCells;
    uint row = part / across;
    t.first = uint2(part % across, row) * MeshTileCells;
    t.cells = min(t.total - t.first, uint2(MeshTileCells, MeshTileCells));
    t.corners = (t.cells.x + 1u) * (t.cells.y + 1u);
    t.triangles = 2u * t.cells.x * t.cells.y;
    return t;
}

// ── Shapes one point at a time ─────────────────────────────────────────────────────────────────────────────────────
// `each point v of grid (a, b) of entity e (…) { v.place(p); }` (spine.md §9.3 item 3, level 2): the compiler makes the
// body a function of v.uv and draws it with these (XSlang SpineGrids).

/// A point of a grid shape: where on the grid (uv, 0..1 both ways), whose it is, and where the body placed it.
struct SpineGridPoint {
    float2 uv;
    uint entity;
    float3 at;

    /// Puts the point at `p`, in the shape's own space (its Transform places it in the world).
    [mutating] void place(float3 p) { at = p; }
};

SpineGridPoint spineGridPoint(float2 uv, uint entity)
{
    SpineGridPoint v;
    v.uv = uv;
    v.entity = entity;
    v.at = float3(uv.x - 0.5, uv.y - 0.5, 0.0);
    return v;
}

/// A grid `cells` across and down, as meshTiles cuts it.
uint meshTilesOf(uint2 cells)
{
    Cuts c;
    c.cells = cells;
    return meshTiles(c);
}

MeshTile meshGridTile(uint2 cells, uint part)
{
    Cuts c;
    c.cells = cells;
    return meshTile(c, part);
}

/// Point `i` of tile `t` and the ring round it (`w` across, cells.x + 3): its uv on the grid, clamped to the shape's edge.
float2 meshGridRingUv(MeshTile t, uint i, uint w)
{
    uint row = i / w;
    int2 at = int2(t.first + uint2(i % w, row)) - int2(1, 1);
    return float2(clamp(at, int2(0, 0), int2(t.total))) / float2(t.total);
}

/// Cells along a stretch `span` long at `p`, about MeshCellPixels each on screen, within `least` and `most`.
uint meshCellsAlong(View v, float3 p, float span, uint least, uint most)
{
    return clamp(uint(ceil(viewPixels(v, p, span) / MeshCellPixels)), least, most);
}

// ── Detail: cells by size on screen ────────────────────────────────────────────────────────────────────────────────

system mesh_cut_spheres
    after view_find
    each entity e (in Radius r, in Transform t, inout Cuts c) with SphereSurface
{
    uint view = view_find.found[0];
    if (view == 0u) return;
    View v = get<View>(view - 1u);
    float round = 6.2831853 * r.r * t.scale;
    uint u = meshCellsAlong(v, t.offset, round, 8u, 128u);
    c.cells = uint2(u, max(u >> 1u, 4u));
}

system mesh_cut_capsules
    after view_find
    each entity e (in Radius r, in Length l, in Transform t, inout Cuts c) with CapsuleSurface
{
    uint view = view_find.found[0];
    if (view == 0u) return;
    View v = get<View>(view - 1u);
    float round = 6.2831853 * r.r * t.scale;
    float along = (3.1415927 * r.r + l.l) * t.scale;
    c.cells = uint2(meshCellsAlong(v, t.offset, round, 8u, 128u), meshCellsAlong(v, t.offset, along, 4u, 128u));
}

system mesh_cut_patches
    after view_find
    each entity e (in ControlPoints p, in Transform t, inout Cuts c) with PatchSurface
{
    uint view = view_find.found[0];
    if (view == 0u) return;
    View v = get<View>(view - 1u);
    float across = length(p.points[15].xyz - p.points[0].xyz) * t.scale;
    uint n = meshCellsAlong(v, t.offset, across, 2u, 64u);
    c.cells = uint2(n, n);
}

system mesh_cut_tori
    after view_find
    each entity e (in Radius r, in Thickness k, in Transform t, inout Cuts c) with TorusSurface
{
    uint view = view_find.found[0];
    if (view == 0u) return;
    View v = get<View>(view - 1u);
    float round = 6.2831853 * (r.r + k.t) * t.scale;
    float tube = 6.2831853 * k.t * t.scale;
    c.cells = uint2(meshCellsAlong(v, t.offset, round, 12u, 128u), meshCellsAlong(v, t.offset, tube, 6u, 64u));
}

system mesh_cut_cylinders
    after view_find
    each entity e (in Radius r, in Length l, in Transform t, inout Cuts c) with CylinderSurface
{
    uint view = view_find.found[0];
    if (view == 0u) return;
    View v = get<View>(view - 1u);
    float round = 6.2831853 * r.r * t.scale;
    // Straight up and down, it needs no cells along its height but for the light across it.
    c.cells = uint2(meshCellsAlong(v, t.offset, round, 8u, 128u), meshCellsAlong(v, t.offset, l.l * t.scale, 1u, 16u));
}

/// A sheet is flat: two triangles are it exactly, whatever its size.
system mesh_cut_sheets
    each entity e (inout Cuts c) with SheetSurface
{
    c.cells = uint2(1u, 1u);
}

// ── The meshlets ───────────────────────────────────────────────────────────────────────────────────────────────────
// One a shape kind; each builds its tile's corners from the shape through the pass's view, and its triangles.

system mesh_spheres
    each meshlet m (81 corners, 128 triangles) of entity e (in Radius r, in Transform t, in Cuts c) with SphereSurface
    parts meshTiles(c)
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    MeshTile tile = meshTile(c, m.part);
    bool seen = view != 0u;
    m.setCounts(seen ? tile.corners : 0u, seen ? tile.triangles : 0u);
    if (!seen) return;
    View v = get<View>(view - 1u);
    Sphere s = Sphere(r.r);
    for (uint i = m.thread; i < tile.corners; i += 32u) {
        float2 uv = tile.uv(i);
        MeshPoint p = meshPoint(s, t, uv);
        m.setCorner(i, viewClip(v, p.at), uv, uv, float2(1.0, 1.0), p.at, p.normal);
    }
    for (uint i = m.thread; i < tile.triangles; i += 32u) {
        uint3 k = tile.triangle(i);
        m.setTriangle(i, k.x, k.y, k.z);
    }
}

system mesh_capsules
    each meshlet m (81 corners, 128 triangles) of entity e (in Radius r, in Length l, in Transform t, in Cuts c) with CapsuleSurface
    parts meshTiles(c)
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    MeshTile tile = meshTile(c, m.part);
    bool seen = view != 0u;
    m.setCounts(seen ? tile.corners : 0u, seen ? tile.triangles : 0u);
    if (!seen) return;
    View v = get<View>(view - 1u);
    Capsule s = Capsule(r.r, l.l);
    for (uint i = m.thread; i < tile.corners; i += 32u) {
        float2 uv = tile.uv(i);
        MeshPoint p = meshPoint(s, t, uv);
        m.setCorner(i, viewClip(v, p.at), uv, uv, float2(1.0, 1.0), p.at, p.normal);
    }
    for (uint i = m.thread; i < tile.triangles; i += 32u) {
        uint3 k = tile.triangle(i);
        m.setTriangle(i, k.x, k.y, k.z);
    }
}

system mesh_patches
    each meshlet m (81 corners, 128 triangles) of entity e (in ControlPoints cp, in Transform t, in Cuts c) with PatchSurface
    parts meshTiles(c)
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    MeshTile tile = meshTile(c, m.part);
    bool seen = view != 0u;
    m.setCounts(seen ? tile.corners : 0u, seen ? tile.triangles : 0u);
    if (!seen) return;
    View v = get<View>(view - 1u);
    Patch s = meshPatch(cp);
    for (uint i = m.thread; i < tile.corners; i += 32u) {
        float2 uv = tile.uv(i);
        MeshPoint p = meshPoint(s, t, uv);
        m.setCorner(i, viewClip(v, p.at), uv, uv, float2(1.0, 1.0), p.at, p.normal);
    }
    for (uint i = m.thread; i < tile.triangles; i += 32u) {
        uint3 k = tile.triangle(i);
        m.setTriangle(i, k.x, k.y, k.z);
    }
}

system mesh_sheets
    each meshlet m (4 corners, 2 triangles) of entity e (in Size z, in Transform t) with SheetSurface
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    bool seen = view != 0u;
    m.setCounts(seen ? 4u : 0u, seen ? 2u : 0u);
    if (!seen) return;
    View v = get<View>(view - 1u);
    Sheet s = Sheet(z.size);
    if (m.thread < 4u) {
        float2 uv = float2(float(m.thread & 1u), float(m.thread >> 1u));
        MeshPoint p = meshPoint(s, t, uv);
        m.setCorner(m.thread, viewClip(v, p.at), uv, uv, float2(1.0, 1.0), p.at, p.normal);
    }
    if (m.thread == 0u) {
        m.setTriangle(0u, 0u, 1u, 3u);
        m.setTriangle(1u, 0u, 3u, 2u);
    }
}

/// A box is flat a face: two triangles each, exact whatever its size.
system mesh_boxes
    each meshlet m (24 corners, 12 triangles) of entity e (in Extent x, in Transform t) with BoxSurface
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    bool seen = view != 0u;
    m.setCounts(seen ? 24u : 0u, seen ? 12u : 0u);
    if (!seen) return;
    View v = get<View>(view - 1u);
    if (m.thread < 24u) {
        uint corner = m.thread & 3u;
        float2 uv = float2(float(m.thread >> 2u) * 2.0 + float(corner & 1u), float(corner >> 1u));
        MeshPoint p = meshBoxPoint(x.size, t, uv);
        m.setCorner(m.thread, viewClip(v, p.at), uv, uv, float2(1.0, 1.0), p.at, p.normal);
    }
    if (m.thread < 12u) {
        uint b = (m.thread >> 1u) * 4u;
        if ((m.thread & 1u) == 0u) m.setTriangle(m.thread, b, b + 1u, b + 3u);
        else m.setTriangle(m.thread, b, b + 3u, b + 2u);
    }
}

system mesh_tori
    each meshlet m (81 corners, 128 triangles) of entity e (in Radius r, in Thickness k, in Transform t, in Cuts c) with TorusSurface
    parts meshTiles(c)
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    MeshTile tile = meshTile(c, m.part);
    bool seen = view != 0u;
    m.setCounts(seen ? tile.corners : 0u, seen ? tile.triangles : 0u);
    if (!seen) return;
    View v = get<View>(view - 1u);
    Torus s = Torus(r.r, k.t);
    for (uint i = m.thread; i < tile.corners; i += 32u) {
        float2 uv = tile.uv(i);
        MeshPoint p = meshPoint(s, t, uv);
        m.setCorner(i, viewClip(v, p.at), uv, uv, float2(1.0, 1.0), p.at, p.normal);
    }
    for (uint i = m.thread; i < tile.triangles; i += 32u) {
        uint3 k3 = tile.triangle(i);
        m.setTriangle(i, k3.x, k3.y, k3.z);
    }
}

system mesh_cylinders
    each meshlet m (81 corners, 128 triangles) of entity e (in Radius r, in Length l, in Transform t, in Cuts c) with CylinderSurface
    parts meshTiles(c)
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    MeshTile tile = meshTile(c, m.part);
    bool seen = view != 0u;
    m.setCounts(seen ? tile.corners : 0u, seen ? tile.triangles : 0u);
    if (!seen) return;
    View v = get<View>(view - 1u);
    Cylinder s = Cylinder(r.r, l.l);
    for (uint i = m.thread; i < tile.corners; i += 32u) {
        float2 uv = tile.uv(i);
        MeshPoint p = meshPoint(s, t, uv);
        m.setCorner(i, viewClip(v, p.at), uv, uv, float2(1.0, 1.0), p.at, p.normal);
    }
    for (uint i = m.thread; i < tile.triangles; i += 32u) {
        uint3 k = tile.triangle(i);
        m.setTriangle(i, k.x, k.y, k.z);
    }
}
