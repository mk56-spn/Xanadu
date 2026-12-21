module engine.mesh;
using engine.view as view;
import xanadu.surfaces;
import xanadu.space;

// 3D shapes, cut into triangles on the GPU every frame. A shape is a prefab: its tag says which kind it is, its components
// its measurements and its Transform its place.
//
//     cmd.Spawn(mesh.SphereShape, mesh.Radius(0.5), mesh.Transform(position), Target(scene), Paint(red));
//     [Opaque] colour PaintLook(in Paint p, mesh.Shape, Pixel px) { return shade(p, mesh.shapePoint(e, px.uv).normal); }
//     void Frame() { MoveCamera(); …; mesh.CutShapes(); }
//
// The triangles only cover the pixels: shapePoint gives a look the exact point and normal of the shape. A shape is cut into
// cells of about CellPixels on screen, and each tile of 8 x 8 cells is a meshlet.
//
// A look draws a shape when both name a component or tag the shape has, such as mesh.Shape. A shape of a game's own is a
// function over the points of a grid:
//
//     [Grid(24, 16)] float3 PlaceFlag(GridPoint p, Flag) { return float3(p.uv - 0.5, 0.1 * sin(p.uv.x * 6 + time)); }

const uint TileCells = 8;          // cells along each side of a full tile
const float CellPixels = 12;       // size of a cell on screen

/// Everything engine.mesh draws.
public tag Shape;

/// The kinds of shape.
public tag SphereSurface;
public tag CapsuleSurface;
public tag SheetSurface;
public tag PatchSurface;
public tag BoxSurface;
public tag TorusSurface;
public tag CylinderSurface;

public component Radius { float radius = 0.5; }
public component Length { float length = 1; }
/// The radius of a torus's tube.
public component Thickness { float thickness = 0.1; }
/// Width and height of a sheet.
public component SheetSize { float2 size = float2(1, 1); }
/// Width (x), height (y) and depth (z) of a box.
public component BoxSize { float3 size = float3(1, 1, 1); }
/// The 4 x 4 control points of a bicubic Bézier patch, row by row from the top left. w is unused.
public component ControlPoints { float4 points[16]; }

/// Position, rotation (radians about x, then y, then z) and scale.
public component Transform { float3 position; float scale = 1; float3 angles; }

/// How many cells the shape has across (u) and down (v) this frame.
public component Cuts { uint2 cells = uint2(1, 1); }

public prefab SphereShape { Shape; SphereSurface; Radius; Transform; Cuts; }
public prefab CapsuleShape { Shape; CapsuleSurface; Radius; Length; Transform; Cuts; }
public prefab SheetShape { Shape; SheetSurface; SheetSize; Transform; Cuts; }
public prefab PatchShape { Shape; PatchSurface; ControlPoints; Transform; Cuts; }
public prefab BoxShape { Shape; BoxSurface; BoxSize; Transform; }
/// `Radius` is measured to the middle of the tube.
public prefab TorusShape { Shape; TorusSurface; Radius; Thickness; Transform; Cuts; }
/// An open tube. `Length` is its height.
public prefab CylinderShape { Shape; CylinderSurface; Radius; Length; Transform; Cuts; }

/// Finds this frame's views and computes how finely each shape is cut. Call it after cameras and shapes have moved.
public void CutShapes()
{
    view.FindViews();
    CountCells();
}

/// Cells along `span` units of a shape.
uint cellsAlong(float pixelsPerUnit, float span, uint least, uint most) { return clamp(uint(ceil(span * pixelsPerUnit / CellPixels)), least, most); }

void CountCells(Entity e, ref Cuts c, in Transform t)
{
    view.View v;
    if (!view.mainView(v)) return;
    float scale = view.viewPixels(v, t.position, t.scale);
    const float turn = 6.2831853;
    if (has<SphereSurface>(e.id)) {
        uint around = cellsAlong(scale, turn * get<Radius>(e.id).radius, 8, 128);
        c.cells = uint2(around, max(around / 2, 4));
    }
    else if (has<CapsuleSurface>(e.id)) {
        float radius = get<Radius>(e.id).radius;
        c.cells = uint2(cellsAlong(scale, turn * radius, 8, 128), cellsAlong(scale, turn * 0.5 * radius + get<Length>(e.id).length, 4, 128));
    }
    else if (has<PatchSurface>(e.id)) {
        ControlPoints* patch = at<ControlPoints>(e.id);
        uint n = cellsAlong(scale, length(patch->points[15].xyz - patch->points[0].xyz), 2, 64);
        c.cells = uint2(n, n);
    }
    else if (has<TorusSurface>(e.id)) {
        float radius = get<Radius>(e.id).radius, tube = get<Thickness>(e.id).thickness;
        c.cells = uint2(cellsAlong(scale, turn * (radius + tube), 12, 128), cellsAlong(scale, turn * tube, 6, 64));
    }
    else if (has<CylinderSurface>(e.id))
        c.cells = uint2(cellsAlong(scale, turn * get<Radius>(e.id).radius, 8, 128), cellsAlong(scale, get<Length>(e.id).length, 1, 16));
}

// ── Points on a shape ──

/// A point on a shape in the world, and its normal (outward, not turned to the camera).
public struct ShapePoint {
    float3 position;
    float3 normal;
};

Placement3 placementOf(Transform t) { return Placement3(t.position, t.angles, t.scale); }

/// The point of surface `s` at `uv`, moved by `t`. The slopes are taken a step to either side, away from the edges, where a
/// pole has no slope along u.
ShapePoint pointOn<S : ISurface>(S s, Transform t, float2 uv)
{
    const float h = 0.001;
    float2 near = clamp(uv, float2(h, h), float2(1 - h, 1 - h));
    float3 du = s.local(near + float2(h, 0)) - s.local(near - float2(h, 0));
    float3 dv = s.local(near + float2(0, h)) - s.local(near - float2(0, h));
    ShapePoint p;
    p.position = placementOf(t).toWorld(s.local(uv));
    p.normal = normalize(rotate3(cross(dv, du), t.angles));
    return p;
}

Patch patchOf(ControlPoints* c)
{
    Patch p = Patch(float2(1, 1));
    for (uint i = 0; i < 16; i++) p.points[i] = c->points[i].xyz;
    return p;
}

float3 axis(uint k) { return float3(k == 0 ? 1 : 0, k == 1 ? 1 : 0, k == 2 ? 1 : 0); }

/// A box's point at `uv`: u is face * 2 + the u within the face, v the v within the face. Faces are -x, +x, -y, +y, -z, +z.
ShapePoint pointOnBox(float3 size, Transform t, float2 uv)
{
    uint face = min(uint(uv.x * 0.5), 5);
    float2 inFace = float2(uv.x - float(face) * 2, uv.y) * 2 - 1;
    uint k = face / 2;
    bool positive = (face & 1) != 0;
    float3 a = axis((k + 1) % 3), b = axis((k + 2) % 3);
    float3 normal = axis(k) * (positive ? 1 : -1);
    float3 local = (normal + (positive ? b : a) * inFace.x + (positive ? a : b) * inFace.y) * size * 0.5;
    ShapePoint p;
    p.position = placementOf(t).toWorld(local);
    p.normal = rotate3(normal, t.angles);
    return p;
}

/// The point and normal of entity `e`'s shape at `uv` (a look's px.uv).
public ShapePoint shapePoint(Entity e, float2 uv)
{
    Transform t = get<Transform>(e.id);
    if (has<SphereSurface>(e.id)) return pointOn(Sphere(get<Radius>(e.id).radius), t, uv);
    if (has<BoxSurface>(e.id)) return pointOnBox(get<BoxSize>(e.id).size, t, uv);
    if (has<CapsuleSurface>(e.id)) return pointOn(Capsule(get<Radius>(e.id).radius, get<Length>(e.id).length), t, uv);
    if (has<TorusSurface>(e.id)) return pointOn(Torus(get<Radius>(e.id).radius, get<Thickness>(e.id).thickness), t, uv);
    if (has<CylinderSurface>(e.id)) return pointOn(Cylinder(get<Radius>(e.id).radius, get<Length>(e.id).length), t, uv);
    if (has<PatchSurface>(e.id)) return pointOn(patchOf(at<ControlPoints>(e.id)), t, uv);
    return pointOn(Sheet(get<SheetSize>(e.id).size), t, uv);
}

// ── Meshlets ──

/// The view a meshlet is drawn with.
public struct MeshView {
    bool found;
    view.View v;

    float4 clip(float3 p) { return view.viewClip(v, p); }
};

public MeshView meshView()
{
    MeshView m;
    m.found = view.drawnView(m.v);
    return m;
}

/// One tile of a grid of `total` cells: its first cell, how many cells it has each way, and its corner and triangle counts.
public struct MeshTile {
    uint2 first;
    uint2 cells;
    uint2 total;
    uint corners;
    uint triangles;

    float2 uv(uint corner)
    {
        uint2 at = uint2(corner % (cells.x + 1), corner / (cells.x + 1));
        return float2(first + at) / float2(total);
    }

    uint3 triangle(uint i)
    {
        uint cell = i / 2;
        uint a = cell / cells.x * (cells.x + 1) + cell % cells.x;
        uint b = a + 1, c = a + cells.x + 1, d = c + 1;
        return (i & 1) == 0 ? uint3(a, b, d) : uint3(a, d, c);
    }
};

/// How many tiles a grid of `cells` is cut into.
public uint gridTiles(uint2 cells)
{
    uint2 n = (max(cells, uint2(1, 1)) + TileCells - 1) / TileCells;
    return n.x * n.y;
}

/// Tile `part` of a grid of `cells`.
public MeshTile gridTile(uint2 cells, uint part)
{
    MeshTile t;
    t.total = max(cells, uint2(1, 1));
    uint across = (t.total.x + TileCells - 1) / TileCells;
    t.first = uint2(part % across, part / across) * TileCells;
    t.cells = min(t.total - t.first, uint2(TileCells, TileCells));
    t.corners = (t.cells.x + 1) * (t.cells.y + 1);
    t.triangles = 2 * t.cells.x * t.cells.y;
    return t;
}

/// The uv of point `i` of tile `t` and the ring of points around it, `w` points across, clamped to the grid's edge.
public float2 gridRingUv(MeshTile t, uint i, uint w)
{
    int2 at = int2(t.first + uint2(i % w, i / w)) - 1;
    return float2(clamp(at, int2(0, 0), int2(t.total))) / float2(t.total);
}

/// Point `p` of an entity's own space, in the world.
public float3 meshPlaced(uint id, float3 p) { return has<Transform>(id) ? placementOf(get<Transform>(id)).toWorld(p) : p; }

/// Every shape but a box: a tile of its uv.
[Meshlet(81, 128, gridTiles(c.cells))]
void PlaceTile(Meshlet m, Entity e, in Cuts c, Shape)
{
    MeshView v = meshView();
    MeshTile tile = gridTile(c.cells, m.part);
    m.setCounts(v.found ? tile.corners : 0, v.found ? tile.triangles : 0);
    if (!v.found) return;
    for (uint i = m.thread; i < tile.corners; i += 32) {
        float2 uv = tile.uv(i);
        ShapePoint p = shapePoint(e, uv);
        m.setCorner(i, v.clip(p.position), uv, uv, float2(1, 1), p.position, p.normal);
    }
    for (uint i = m.thread; i < tile.triangles; i += 32) {
        uint3 k = tile.triangle(i);
        m.setTriangle(i, k.x, k.y, k.z);
    }
}

/// A box: two triangles for each face.
[Meshlet(24, 12)]
void PlaceBox(Meshlet m, in BoxSize b, in Transform t, Shape, BoxSurface)
{
    MeshView v = meshView();
    m.setCounts(v.found ? 24 : 0, v.found ? 12 : 0);
    if (!v.found) return;
    if (m.thread < 24) {
        float2 uv = float2(m.thread / 4 * 2 + (m.thread & 1), m.thread / 2 & 1);
        ShapePoint p = pointOnBox(b.size, t, uv);
        m.setCorner(m.thread, v.clip(p.position), uv, uv, float2(1, 1), p.position, p.normal);
    }
    if (m.thread < 12) {
        uint first = m.thread / 2 * 4;
        if ((m.thread & 1) == 0) m.setTriangle(m.thread, first, first + 1, first + 3);
        else m.setTriangle(m.thread, first, first + 3, first + 2);
    }
}
