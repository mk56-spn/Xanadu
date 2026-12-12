module render.shapes;
use engine.mesh;
import xanadu.surfaces;
import xanadu.space;

// The shapes as the lighting queries see them: every frame each drawn shape is written once into a list in world
// terms (a sphere's middle and radius, a capsule's ends, a sheet's middle and half edges, a box's middle and half
// edges, a patch's control points),
// and rays and occlusion test that list exactly: no triangles. A patch is found by its control net's bounds, a
// coarse walk of its grid, then Newton steps onto the true surface.

public const uint ShapesMost = 256u;
public const uint ShapesPatchesMost = 32u;
public const uint ShapeSphere = 0u;
public const uint ShapeCapsule = 1u;
public const uint ShapeSheet = 2u;
public const uint ShapePatch = 3u;
public const uint ShapeBox = 4u;
public const float ShapesFar = 100000.0;

/// One shape in world terms. Sphere: a = middle, radius. Capsule: a = one end, radius; b = the other end. Sheet: a =
/// middle; b, c = half edges. Box: a = middle, half its depth; b, c = half edges across and down (the third is
/// at right angles to both), b.w the radius of a sphere round it. Patch: a = bounding middle, radius; its points at patch * 16 in the patch list.
public struct Shape {
    float4 a;
    float4 b;
    float4 c;
    uint kind;
    uint id;
    uint patch;
    uint pad;
};

/// A ray's nearest hit: how far, the shape's entity, and the normal there (not turned).
public struct ShapeHit {
    float t;
    uint id;
    float3 normal;
};

// ── The list ─────────────────────────────────────────────────────────────────────────────────────────────────────

system shapes_clear
    once
{
    list Shape shapes[ShapesMost];
    list float4 patchPoints[512];   // ShapesPatchesMost * 16
    list uint count[2];             // shapes, patches
    count[0] = 0u;
    count[1] = 0u;
}

Shape shapeOf(uint kind, uint id)
{
    Shape s;
    s.a = float4(0.0, 0.0, 0.0, 0.0);
    s.b = s.a;
    s.c = s.a;
    s.kind = kind;
    s.id = id;
    s.patch = 0u;
    s.pad = 0u;
    return s;
}

uint shapesSlot(uint* count)
{
    uint at;
    InterlockedAdd(count[0], 1u, at);
    return at;
}

system shapes_spheres
    after shapes_clear
    each entity e (in Radius r, in Transform t) with SphereSurface
{
    uint at = shapesSlot(shapes_clear.count);
    if (at >= ShapesMost) return;
    Shape s = shapeOf(ShapeSphere, e.id);
    s.a = float4(t.offset, r.r * t.scale);
    shapes_clear.shapes[at] = s;
}

system shapes_capsules
    after shapes_clear
    each entity e (in Radius r, in Length l, in Transform t) with CapsuleSurface
{
    uint at = shapesSlot(shapes_clear.count);
    if (at >= ShapesMost) return;
    Placement3 place = Placement3(t.offset, t.angles, t.scale);
    Shape s = shapeOf(ShapeCapsule, e.id);
    s.a = float4(place.toWorld(float3(0.0, -l.l * 0.5, 0.0)), r.r * t.scale);
    s.b = float4(place.toWorld(float3(0.0, l.l * 0.5, 0.0)), 0.0);
    shapes_clear.shapes[at] = s;
}

system shapes_sheets
    after shapes_clear
    each entity e (in Size z, in Transform t) with SheetSurface
{
    uint at = shapesSlot(shapes_clear.count);
    if (at >= ShapesMost) return;
    Placement3 place = Placement3(t.offset, t.angles, t.scale);
    float3 middle = place.toWorld(float3(0.0, 0.0, 0.0));
    Shape s = shapeOf(ShapeSheet, e.id);
    s.a = float4(middle, 0.0);
    s.b = float4(place.toWorld(float3(z.size.x * 0.5, 0.0, 0.0)) - middle, 0.0);
    s.c = float4(place.toWorld(float3(0.0, z.size.y * 0.5, 0.0)) - middle, 0.0);
    shapes_clear.shapes[at] = s;
}

system shapes_boxes
    after shapes_clear
    each entity e (in Extent x, in Transform t) with BoxSurface
{
    uint at = shapesSlot(shapes_clear.count);
    if (at >= ShapesMost) return;
    Placement3 place = Placement3(t.offset, t.angles, t.scale);
    float3 middle = place.toWorld(float3(0.0, 0.0, 0.0));
    Shape s = shapeOf(ShapeBox, e.id);
    s.a = float4(middle, x.size.z * 0.5 * t.scale);
    s.b = float4(place.toWorld(float3(x.size.x * 0.5, 0.0, 0.0)) - middle, 0.0);
    s.c = float4(place.toWorld(float3(0.0, x.size.y * 0.5, 0.0)) - middle, 0.0);
    s.b.w = sqrt(dot(s.b.xyz, s.b.xyz) + dot(s.c.xyz, s.c.xyz) + s.a.w * s.a.w);
    shapes_clear.shapes[at] = s;
}

system shapes_patches
    after shapes_clear
    each entity e (in ControlPoints cp, in Transform t) with PatchSurface
{
    uint patch;
    InterlockedAdd(shapes_clear.count[1], 1u, patch);
    if (patch >= ShapesPatchesMost) return;
    uint at = shapesSlot(shapes_clear.count);
    if (at >= ShapesMost) return;
    Placement3 place = Placement3(t.offset, t.angles, t.scale);
    float3 lo = float3(1e30, 1e30, 1e30), hi = -lo;
    for (uint i = 0u; i < 16u; i++) {
        float3 p = place.toWorld(cp.points[i].xyz);
        shapes_clear.patchPoints[patch * 16u + i] = float4(p, 0.0);
        lo = min(lo, p);
        hi = max(hi, p);
    }
    Shape s = shapeOf(ShapePatch, e.id);
    s.a = float4((lo + hi) * 0.5, length(hi - lo) * 0.5);   // the hull holds the patch, so this sphere does too
    s.patch = patch;
    shapes_clear.shapes[at] = s;
}

// ── Rays ─────────────────────────────────────────────────────────────────────────────────────────────────────────

/// Where a ray from `o` along unit `d` first meets sphere (c, r), or -1 (from inside: where it leaves).
float shapesSphere(float3 o, float3 d, float3 c, float r)
{
    float3 oc = o - c;
    float b = dot(oc, d), k = dot(oc, oc) - r * r;
    float h = b * b - k;
    if (h < 0.0) return -1.0;
    h = sqrt(h);
    return -b - h > 0.0 ? -b - h : (-b + h > 0.0 ? -b + h : -1.0);
}

/// Where a ray meets capsule (pa, pb, r), or -1; its normal through `normal`.
float shapesCapsule(float3 o, float3 d, float3 pa, float3 pb, float r, out float3 normal)
{
    normal = float3(0.0, 0.0, 0.0);
    float3 ba = pb - pa, oa = o - pa;
    float baba = dot(ba, ba), bard = dot(ba, d), baoa = dot(ba, oa), rdoa = dot(d, oa), oaoa = dot(oa, oa);
    float a = baba - bard * bard;
    float b = baba * rdoa - baoa * bard;
    float c = baba * oaoa - baoa * baoa - r * r * baba;
    float h = b * b - a * c;
    float t = -1.0;
    if (h >= 0.0) {
        float side = (-b - sqrt(h)) / a;
        float y = baoa + side * bard;
        if (y > 0.0 && y < baba && side > 0.0) {
            t = side;
        } else {
            float3 oc = y <= 0.0 ? oa : o - pb;
            float bb = dot(d, oc), cc = dot(oc, oc) - r * r;
            float hh = bb * bb - cc;
            if (hh > 0.0 && -bb - sqrt(hh) > 0.0) t = -bb - sqrt(hh);
        }
    }
    if (t > 0.0) {
        float3 p = o + d * t;
        float3 q = pa + ba * clamp(dot(p - pa, ba) / baba, 0.0, 1.0);
        normal = normalize(p - q);
    }
    return t;
}

/// Where a ray meets the sheet (middle m, half edges u, v), or -1.
float shapesSheet(float3 o, float3 d, float3 m, float3 u, float3 v, out float3 normal)
{
    normal = normalize(cross(u, v));
    float dn = dot(d, normal);
    if (abs(dn) < 1e-8) return -1.0;
    float t = dot(m - o, normal) / dn;
    if (t <= 0.0) return -1.0;
    float3 q = o + d * t - m;
    return abs(dot(q, u)) <= dot(u, u) && abs(dot(q, v)) <= dot(v, v) ? t : -1.0;
}

float3 shapesBezier(float4* p, float2 uv, out float3 du, out float3 dv)
{
    float4 bu = surfaces.bernstein(uv.x), bv = surfaces.bernstein(uv.y);
    float s = 1.0 - uv.x, w = 1.0 - uv.y;
    float4 du4 = 3.0 * float4(-s * s, s * s - 2.0 * s * uv.x, 2.0 * s * uv.x - uv.x * uv.x, uv.x * uv.x);
    float4 dv4 = 3.0 * float4(-w * w, w * w - 2.0 * w * uv.y, 2.0 * w * uv.y - uv.y * uv.y, uv.y * uv.y);
    float3 at = float3(0.0, 0.0, 0.0);
    du = at;
    dv = at;
    for (uint j = 0u; j < 4u; j++)
        for (uint i = 0u; i < 4u; i++) {
            float3 q = p[j * 4u + i].xyz;
            at += q * bu[i] * bv[j];
            du += q * du4[i] * bv[j];
            dv += q * bu[i] * dv4[j];
        }
    return at;
}

/// Where a ray meets a Bézier patch (its 16 world points at `p`), or -1: the nearest of a coarse 6 x 6 walk of its
/// grid's triangles, then Newton steps on P(u, v) = o + t d until it sits on the surface itself.
float shapesPatch(float3 o, float3 d, float4* p, out float3 normal)
{
    normal = float3(0.0, 0.0, 0.0);
    const uint n = 6u;
    float best = ShapesFar;
    float3 guess = float3(0.0, 0.0, -1.0);   // u, v, t
    float3 du, dv;
    for (uint j = 0u; j < n; j++)
        for (uint i = 0u; i < n; i++) {
            float step = 1.0 / float(n);
            float2 uv0 = float2(i, j) * step;
            float3 c00 = shapesBezier(p, uv0, du, dv);
            float3 c10 = shapesBezier(p, uv0 + float2(step, 0.0), du, dv);
            float3 c01 = shapesBezier(p, uv0 + float2(0.0, step), du, dv);
            float3 c11 = shapesBezier(p, uv0 + float2(step, step), du, dv);
            for (uint k = 0u; k < 2u; k++) {
                float3 a = c00, b = k == 0u ? c10 : c11, c = k == 0u ? c11 : c01;
                float3 e1 = b - a, e2 = c - a, q = cross(d, e2);
                float det = dot(e1, q);
                if (abs(det) < 1e-12) continue;
                float3 s = o - a;
                float bu = dot(s, q) / det;
                float3 r = cross(s, e1);
                float bv = dot(d, r) / det, t = dot(e2, r) / det;
                if (bu < -0.05 || bv < -0.05 || bu + bv > 1.1 || t <= 0.0 || t >= best) continue;
                best = t;
                float2 w = k == 0u ? float2(bu + bv, bv) : float2(bu, bu + bv);
                guess = float3(uv0 + w * step, t);
            }
        }
    if (guess.z < 0.0) return -1.0;
    for (uint it = 0u; it < 4u; it++) {
        float3 at = shapesBezier(p, guess.xy, du, dv);
        float3 f = at - (o + d * guess.z);
        float3 nd = -d;
        float det = dot(du, cross(dv, nd));
        if (abs(det) < 1e-12) break;
        float3 step = float3(dot(f, cross(dv, nd)), dot(du, cross(f, nd)), dot(du, cross(dv, f))) / det;
        guess -= step;
    }
    if (any(guess.xy < -1e-3) || any(guess.xy > 1.0 + 1e-3) || guess.z <= 0.0) return -1.0;
    shapesBezier(p, guess.xy, du, dv);
    normal = normalize(cross(dv, du));
    return guess.z;
}

/// A box's frame: its middle, its three unit edges and its half sizes along them.
struct ShapeFrame {
    float3 middle;
    float3 x;
    float3 y;
    float3 z;
    float3 halfSize;

    float3 toLocal(float3 p) { float3 r = p - middle; return float3(dot(r, x), dot(r, y), dot(r, z)); }
    float3 turnLocal(float3 d) { return float3(dot(d, x), dot(d, y), dot(d, z)); }
    float3 turnWorld(float3 d) { return x * d.x + y * d.y + z * d.z; }
};

ShapeFrame shapesFrame(Shape s)
{
    ShapeFrame f;
    float lx = length(s.b.xyz), ly = length(s.c.xyz);
    f.middle = s.a.xyz;
    f.x = s.b.xyz / lx;
    f.y = s.c.xyz / ly;
    f.z = normalize(cross(f.x, f.y));
    f.halfSize = float3(lx, ly, s.a.w);
    return f;
}

/// The radius of a sphere round the whole shape, about its `a`.
float shapesBound(Shape s)
{
    if (s.kind == ShapeBox) return s.b.w;
    if (s.kind == ShapeCapsule) return length(s.b.xyz - s.a.xyz) + s.a.w;
    return s.a.w;
}

/// Where a ray meets a box, or -1 (from inside: where it leaves), by its slabs in the box's own frame.
float shapesBox(float3 o, float3 d, Shape s, out float3 normal)
{
    normal = float3(0.0, 0.0, 0.0);
    ShapeFrame f = shapesFrame(s);
    float3 ro = f.toLocal(o), rd = f.turnLocal(d);
    rd = float3(rd.x >= 0.0 ? 1.0 : -1.0, rd.y >= 0.0 ? 1.0 : -1.0, rd.z >= 0.0 ? 1.0 : -1.0) * max(abs(rd), 1e-8);
    float3 m = 1.0 / rd, n = m * ro, k = abs(m) * f.halfSize;
    float3 t1 = -n - k, t2 = -n + k;
    float tNear = max(max(t1.x, t1.y), t1.z), tFar = min(min(t2.x, t2.y), t2.z);
    if (tNear > tFar || tFar <= 0.0) return -1.0;
    float3 local;
    if (tNear > 0.0) {
        local = -sign(rd) * step(t1.yzx, t1) * step(t1.zxy, t1);
    } else {
        local = sign(rd) * step(t2, t2.yzx) * step(t2, t2.zxy);
    }
    normal = normalize(f.turnWorld(local));
    return tNear > 0.0 ? tNear : tFar;
}

/// How far a ray from `o` along unit `d` goes before it meets shape `s` (-1: it doesn't), and the normal there.
float shapesMeet(Shape s, float4* patchPoints, float3 o, float3 d, out float3 normal)
{
    normal = float3(0.0, 0.0, 0.0);
    if (s.kind == ShapeSphere) {
        float t = shapesSphere(o, d, s.a.xyz, s.a.w);
        if (t > 0.0) normal = normalize(o + d * t - s.a.xyz);
        return t;
    }
    if (s.kind == ShapeCapsule) return shapesCapsule(o, d, s.a.xyz, s.b.xyz, s.a.w, normal);
    if (s.kind == ShapeSheet) return shapesSheet(o, d, s.a.xyz, s.b.xyz, s.c.xyz, normal);
    if (s.kind == ShapeBox) return shapesBox(o, d, s, normal);
    if (shapesSphere(o, d, s.a.xyz, s.a.w) < 0.0) return -1.0;
    return shapesPatch(o, d, patchPoints + s.patch * 16u, normal);
}

/// Whether a ray from `o` along unit `d` can meet a box or patch before `far`: false when it passes wide of the
/// sphere round it, or that sphere lies wholly behind `o` or past `far`. Spheres, capsules and sheets are cheap enough
/// to meet outright.
bool shapesMayMeet(Shape s, float3 o, float3 d, float far)
{
    if (s.kind != ShapeBox && s.kind != ShapePatch) return true;
    float r = s.kind == ShapeBox ? s.b.w : s.a.w;
    float3 oc = s.a.xyz - o;
    float along = dot(oc, d);
    return dot(oc, oc) - along * along <= r * r && along + r > 0.0 && along - r < far;
}

/// The nearest shape a ray meets before `far` (hit.t < 0: none).
ShapeHit shapesNearest(Shape* shapes, uint count, float4* patchPoints, float3 o, float3 d, float far)
{
    ShapeHit hit;
    hit.t = -1.0;
    hit.id = 0u;
    hit.normal = float3(0.0, 0.0, 0.0);
    float best = far;
    for (uint i = 0u; i < min(count, ShapesMost); i++) {
        if (!shapesMayMeet(shapes[i], o, d, best)) continue;
        float3 n;
        float t = shapesMeet(shapes[i], patchPoints, o, d, n);
        if (t > 0.0 && t < best) {
            best = t;
            hit.t = t;
            hit.id = shapes[i].id;
            hit.normal = n;
        }
    }
    return hit;
}

/// Whether anything stands between `o` and `far` along `d`.
bool shapesBlocked(Shape* shapes, uint count, float4* patchPoints, float3 o, float3 d, float far)
{
    for (uint i = 0u; i < min(count, ShapesMost); i++) {
        if (!shapesMayMeet(shapes[i], o, d, far)) continue;
        float3 n;
        float t = shapesMeet(shapes[i], patchPoints, o, d, n);
        if (t > 0.0 && t < far) return true;
    }
    return false;
}
