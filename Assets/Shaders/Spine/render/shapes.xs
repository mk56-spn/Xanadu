module render.shapes;
using engine.mesh as mesh;
using engine.place as place;
import xanadu.surfaces;

// The lit shapes as the lighting's rays see them. Each frame every engine.mesh shape with a Material is written in world
// terms into one list, and shadow, reflection and probe rays and ambient occlusion test that list exactly: no triangles.
// A Bézier patch is found by a coarse walk of its grid and then Newton steps onto the true surface, a torus by stepping
// along its distance function.

/// How a lit shape takes light: its colour (linear), how rough (0 is a mirror, 1 is chalk) and how metal (0 to 1).
public component Material { float3 colour = float3(0.8, 0.8, 0.8); float roughness = 0.6; float metal = 0; }

public const uint ShapeSphere = 0, ShapeCapsule = 1, ShapeSheet = 2, ShapePatch = 3, ShapeBox = 4, ShapeTorus = 5, ShapeCylinder = 6;
public const float RayFar = 100000;

/// One shape in world terms. `bound` is a sphere round all of it (middle, radius). Then, by kind:
/// sphere: a = middle, radius. Capsule: a = one end, radius; b = the other end. Sheet: a = middle; b, c = half edges.
/// Box: a = middle, half its depth; b, c = half edges across and down (the third is at right angles to both).
/// Torus: a = middle, ring radius; b = axis, tube radius. Cylinder: a = middle, radius; b = axis, half length.
/// Patch: its 16 points are patchPoints[patch * 16 ...].
public struct Shape {
    float4 bound;
    float4 a;
    float4 b;
    float4 c;
    uint kind;
    uint id;
    uint patch;
};

/// A ray's nearest hit: how far (negative: none), the shape's entity and the normal there (not turned to the ray).
public struct RayHit {
    float distance;
    uint id;
    float3 normal;
    /// The ray started inside this sphere or box and met it on its way out.
    bool inside;
};

[Scratch] public singleton ShapeList {
    FrameSlice<Shape> shapes;
    FrameSlice<float4> patchPoints;
    uint count;
    uint patchCount;
}

/// After this, ShapeList holds every lit shape in world terms, and rays can test them.
public void ListShapes()
{
    AllocShapeList();
    GatherShapes();
}

void AllocShapeList()
{
    ShapeList.shapes = frameArena.alloc<Shape>(Count<Material>());
    ShapeList.patchPoints = frameArena.alloc<float4>(Count<mesh.PatchSurface>() * 16);
    ShapeList.count = 0;
    ShapeList.patchCount = 0;
}

void GatherShapes(Entity e, place.Position, Material, mesh.Shape)
{
    place.Place t = place.shown(e.id);
    Shape s = {};
    s.id = e.id;
    if (has<mesh.SphereSurface>(e.id)) {
        s.kind = ShapeSphere;
        s.a = float4(t.position, get<mesh.Radius>(e.id).radius * t.scale);
        s.bound = s.a;
    } else if (has<mesh.CapsuleSurface>(e.id)) {
        s.kind = ShapeCapsule;
        float radius = get<mesh.Radius>(e.id).radius * t.scale, length = get<mesh.Length>(e.id).length;
        s.a = float4(place.toWorld(t, float3(0, -length * 0.5, 0)), radius);
        s.b = float4(place.toWorld(t, float3(0, length * 0.5, 0)), 0);
        s.bound = float4(t.position, length * 0.5 * t.scale + radius);
    } else if (has<mesh.SheetSurface>(e.id)) {
        s.kind = ShapeSheet;
        float2 size = get<mesh.SheetSize>(e.id).size;
        s.a = float4(t.position, 0);
        s.b = float4(place.toWorld(t, float3(size.x * 0.5, 0, 0)) - t.position, 0);
        s.c = float4(place.toWorld(t, float3(0, size.y * 0.5, 0)) - t.position, 0);
        s.bound = float4(t.position, sqrt(dot(s.b.xyz, s.b.xyz) + dot(s.c.xyz, s.c.xyz)));
    } else if (has<mesh.BoxSurface>(e.id)) {
        s.kind = ShapeBox;
        float3 size = get<mesh.BoxSize>(e.id).size;
        s.a = float4(t.position, size.z * 0.5 * t.scale);
        s.b = float4(place.toWorld(t, float3(size.x * 0.5, 0, 0)) - t.position, 0);
        s.c = float4(place.toWorld(t, float3(0, size.y * 0.5, 0)) - t.position, 0);
        s.bound = float4(t.position, sqrt(dot(s.b.xyz, s.b.xyz) + dot(s.c.xyz, s.c.xyz) + s.a.w * s.a.w));
    } else if (has<mesh.TorusSurface>(e.id)) {
        s.kind = ShapeTorus;
        float ring = get<mesh.Radius>(e.id).radius * t.scale, tube = get<mesh.Thickness>(e.id).thickness * t.scale;
        s.a = float4(t.position, ring);
        s.b = float4(place.turn(t.rotation, float3(0, 1, 0)), tube);
        s.bound = float4(t.position, ring + tube);
    } else if (has<mesh.CylinderSurface>(e.id)) {
        s.kind = ShapeCylinder;
        float radius = get<mesh.Radius>(e.id).radius * t.scale, half = get<mesh.Length>(e.id).length * 0.5 * t.scale;
        s.a = float4(t.position, radius);
        s.b = float4(place.turn(t.rotation, float3(0, 1, 0)), half);
        s.bound = float4(t.position, sqrt(radius * radius + half * half));
    } else if (has<mesh.PatchSurface>(e.id)) {
        s.kind = ShapePatch;
        mesh.ControlPoints* control = at<mesh.ControlPoints>(e.id);
        s.patch = ShapeList.patchCount++;
        float3 low = float3(1e30, 1e30, 1e30), high = -low;
        for (uint i = 0; i < 16; i++) {
            float3 p = place.toWorld(t, control->points[i].xyz);
            ShapeList.patchPoints[s.patch * 16 + i] = float4(p, 0);
            low = min(low, p);
            high = max(high, p);
        }
        s.bound = float4((low + high) * 0.5, length(high - low) * 0.5);   // the points hold the patch, so this does
    } else
        return;
    uint at = ShapeList.count++;
    ShapeList.shapes[at] = s;
}

// ── Rays ──

/// Where a ray from `o` along unit `d` first meets sphere (c, r), or -1 (from inside: where it leaves).
public float meetSphere(float3 o, float3 d, float3 c, float r)
{
    float3 oc = o - c;
    float b = dot(oc, d), k = dot(oc, oc) - r * r;
    float h = b * b - k;
    if (h < 0) return -1;
    h = sqrt(h);
    return -b - h > 0 ? -b - h : (-b + h > 0 ? -b + h : -1);
}

float meetCapsule(float3 o, float3 d, float3 pa, float3 pb, float r, out float3 normal)
{
    normal = float3(0, 0, 0);
    float3 ba = pb - pa, oa = o - pa;
    float baba = dot(ba, ba), bard = dot(ba, d), baoa = dot(ba, oa), rdoa = dot(d, oa), oaoa = dot(oa, oa);
    float a = baba - bard * bard;
    float b = baba * rdoa - baoa * bard;
    float c = baba * oaoa - baoa * baoa - r * r * baba;
    float h = b * b - a * c;
    float t = -1;
    if (h >= 0) {
        float side = (-b - sqrt(h)) / a;
        float y = baoa + side * bard;
        if (y > 0 && y < baba && side > 0) {
            t = side;
        } else {
            float3 oc = y <= 0 ? oa : o - pb;
            float bb = dot(d, oc), cc = dot(oc, oc) - r * r;
            float hh = bb * bb - cc;
            if (hh > 0 && -bb - sqrt(hh) > 0) t = -bb - sqrt(hh);
        }
    }
    if (t > 0) {
        float3 p = o + d * t;
        float3 q = pa + ba * clamp(dot(p - pa, ba) / baba, 0.0, 1.0);
        normal = normalize(p - q);
    }
    return t;
}

/// Where a ray meets the sheet (middle m, half edges u and v), or -1.
public float meetSheet(float3 o, float3 d, float3 m, float3 u, float3 v, out float3 normal)
{
    normal = normalize(cross(u, v));
    float dn = dot(d, normal);
    if (abs(dn) < 1e-8) return -1;
    float t = dot(m - o, normal) / dn;
    if (t <= 0) return -1;
    float3 q = o + d * t - m;
    return abs(dot(q, u)) <= dot(u, u) && abs(dot(q, v)) <= dot(v, v) ? t : -1;
}

/// A box's frame: its middle, three unit edges and half sizes along them.
public struct BoxFrame {
    float3 middle;
    float3 x;
    float3 y;
    float3 z;
    float3 halfSize;
};

public BoxFrame boxFrame(Shape s)
{
    BoxFrame f;
    float lx = length(s.b.xyz), ly = length(s.c.xyz);
    f.middle = s.a.xyz;
    f.x = s.b.xyz / lx;
    f.y = s.c.xyz / ly;
    f.z = normalize(cross(f.x, f.y));
    f.halfSize = float3(lx, ly, s.a.w);
    return f;
}

/// Where a ray meets a box, or -1 (from inside: where it leaves), by its slabs in the box's own frame.
float meetBox(float3 o, float3 d, Shape s, out float3 normal)
{
    BoxFrame f = boxFrame(s);
    float3 r = o - f.middle;
    float3 ro = float3(dot(r, f.x), dot(r, f.y), dot(r, f.z));
    float3 rd = float3(dot(d, f.x), dot(d, f.y), dot(d, f.z));
    rd = select(rd >= 0, 1.0, -1.0) * max(abs(rd), 1e-8);
    float3 m = 1 / rd, n = m * ro, k = abs(m) * f.halfSize;
    float3 t1 = -n - k, t2 = -n + k;
    float near = max(max(t1.x, t1.y), t1.z), far = min(min(t2.x, t2.y), t2.z);
    normal = float3(0, 0, 0);
    if (near > far || far <= 0) return -1;
    float3 local = near > 0 ? -sign(rd) * step(t1.yzx, t1) * step(t1.zxy, t1) : sign(rd) * step(t2, t2.yzx) * step(t2, t2.zxy);
    normal = normalize(f.x * local.x + f.y * local.y + f.z * local.z);
    return near > 0 ? near : far;
}

/// Where a ray meets an open tube (middle c, unit axis a, radius r, half length h), or -1.
float meetCylinder(float3 o, float3 d, float3 c, float3 a, float r, float h, out float3 normal)
{
    normal = float3(0, 0, 0);
    float3 oc = o - c;
    float3 dp = d - a * dot(d, a), op = oc - a * dot(oc, a);
    float aa = dot(dp, dp), bb = dot(op, dp), cc = dot(op, op) - r * r;
    float disc = bb * bb - aa * cc;
    if (disc < 0 || aa < 1e-8) return -1;
    float root = sqrt(disc);
    for (uint i = 0; i < 2; i++) {
        float t = (-bb + (i == 0 ? -root : root)) / aa;
        if (t <= 0 || abs(dot(oc + d * t, a)) > h) continue;
        normal = normalize(op + dp * t);
        return t;
    }
    return -1;
}

/// Where a ray meets a torus (middle c, unit axis a, ring and tube radius), or -1: steps of its distance, which is exact,
/// from where the ray enters the sphere round it.
float meetTorus(float3 o, float3 d, float3 c, float3 a, float ring, float tube, out float3 normal)
{
    normal = float3(0, 0, 0);
    float3 oc = o - c;
    float bound = ring + tube;
    float b = dot(oc, d), h = b * b - (dot(oc, oc) - bound * bound);
    if (h < 0) return -1;
    h = sqrt(h);
    float t = max(-b - h, 0.0), far = -b + h;
    for (uint i = 0; i < 48 && t <= far; i++) {
        float3 p = oc + d * t;
        float y = dot(p, a);
        float3 flat = p - a * y;
        float s = length(float2(length(flat) - ring, y)) - tube;
        if (s < 0.001) {
            normal = normalize(p - normalize(flat) * ring);
            return t;
        }
        t += s;
    }
    return -1;
}

/// A Bézier patch's point and its two slopes at `uv`.
public float3 bezierPoint(float4* p, float2 uv, out float3 du, out float3 dv)
{
    float4 bu = surfaces.bernstein(uv.x), bv = surfaces.bernstein(uv.y);
    float s = 1 - uv.x, w = 1 - uv.y;
    float4 du4 = 3 * float4(-s * s, s * s - 2 * s * uv.x, 2 * s * uv.x - uv.x * uv.x, uv.x * uv.x);
    float4 dv4 = 3 * float4(-w * w, w * w - 2 * w * uv.y, 2 * w * uv.y - uv.y * uv.y, uv.y * uv.y);
    float3 at = float3(0, 0, 0);
    du = at;
    dv = at;
    for (uint j = 0; j < 4; j++)
        for (uint i = 0; i < 4; i++) {
            float3 q = p[j * 4 + i].xyz;
            at += q * bu[i] * bv[j];
            du += q * du4[i] * bv[j];
            dv += q * bu[i] * dv4[j];
        }
    return at;
}

/// Where a ray meets a patch, or -1: the nearest triangle of a coarse 6 x 6 walk of its grid, then Newton steps on
/// P(u, v) = o + t d until it sits on the surface itself.
float meetPatch(float3 o, float3 d, float4* p, out float3 normal)
{
    normal = float3(0, 0, 0);
    const uint n = 6;
    float best = RayFar;
    float3 guess = float3(0, 0, -1);   // u, v, t
    float3 du, dv;
    for (uint j = 0; j < n; j++)
        for (uint i = 0; i < n; i++) {
            float step = 1.0 / n;
            float2 uv0 = float2(i, j) * step;
            float3 c00 = bezierPoint(p, uv0, du, dv);
            float3 c10 = bezierPoint(p, uv0 + float2(step, 0), du, dv);
            float3 c01 = bezierPoint(p, uv0 + float2(0, step), du, dv);
            float3 c11 = bezierPoint(p, uv0 + float2(step, step), du, dv);
            for (uint k = 0; k < 2; k++) {
                float3 a = c00, b = k == 0 ? c10 : c11, c = k == 0 ? c11 : c01;
                float3 e1 = b - a, e2 = c - a, q = cross(d, e2);
                float det = dot(e1, q);
                if (abs(det) < 1e-12) continue;
                float3 s = o - a;
                float bu = dot(s, q) / det;
                float3 r = cross(s, e1);
                float bv = dot(d, r) / det, t = dot(e2, r) / det;
                if (bu < -0.05 || bv < -0.05 || bu + bv > 1.1 || t <= 0 || t >= best) continue;
                best = t;
                float2 w = k == 0 ? float2(bu + bv, bv) : float2(bu, bu + bv);
                guess = float3(uv0 + w * step, t);
            }
        }
    if (guess.z < 0) return -1;
    for (uint it = 0; it < 4; it++) {
        float3 at = bezierPoint(p, guess.xy, du, dv);
        float3 f = at - (o + d * guess.z);
        float3 nd = -d;
        float det = dot(du, cross(dv, nd));
        if (abs(det) < 1e-12) break;
        guess -= float3(dot(f, cross(dv, nd)), dot(du, cross(f, nd)), dot(du, cross(dv, f))) / det;
    }
    if (any(guess.xy < -1e-3) || any(guess.xy > 1 + 1e-3) || guess.z <= 0) return -1;
    bezierPoint(p, guess.xy, du, dv);
    normal = normalize(cross(dv, du));
    return guess.z;
}

/// How far a ray from `o` along unit `d` goes before it meets shape `s` (negative: it doesn't), and the normal there.
public float meetShape(Shape s, float3 o, float3 d, out float3 normal)
{
    normal = float3(0, 0, 0);
    switch (s.kind) {
    case ShapeSphere: {
        float t = meetSphere(o, d, s.a.xyz, s.a.w);
        if (t > 0) normal = normalize(o + d * t - s.a.xyz);
        return t;
    }
    case ShapeCapsule: return meetCapsule(o, d, s.a.xyz, s.b.xyz, s.a.w, normal);
    case ShapeSheet: return meetSheet(o, d, s.a.xyz, s.b.xyz, s.c.xyz, normal);
    case ShapeBox: return meetBox(o, d, s, normal);
    case ShapeTorus: return meetTorus(o, d, s.a.xyz, s.b.xyz, s.a.w, s.b.w, normal);
    case ShapeCylinder: return meetCylinder(o, d, s.a.xyz, s.b.xyz, s.a.w, s.b.w, normal);
    default: {
        if (meetSphere(o, d, s.bound.xyz, s.bound.w) < 0) return -1;
        return meetPatch(o, d, (float4*)ShapeList.patchPoints.baseAddr + s.patch * 16, normal);
    }
    }
}

/// False when a ray passes wide of the sphere round shape `s`, or that sphere lies wholly behind `o` or past `far`.
/// Spheres, capsules and sheets are cheap enough to meet outright.
bool mayMeet(Shape s, float3 o, float3 d, float far)
{
    if (s.kind == ShapeSphere || s.kind == ShapeCapsule || s.kind == ShapeSheet) return true;
    float3 oc = s.bound.xyz - o;
    float along = dot(oc, d), r = s.bound.w;
    return dot(oc, oc) - along * along <= r * r && along + r > 0 && along - r < far;
}

/// The nearest shape a ray meets before `far`.
public RayHit nearestHit(float3 o, float3 d, float far)
{
    RayHit hit = {};
    hit.distance = -1;
    float best = far;
    for (uint i = 0, n = ShapeList.count; i < n; i++) {
        Shape s = ShapeList.shapes[i];
        if (!mayMeet(s, o, d, best)) continue;
        float3 normal;
        float t = meetShape(s, o, d, normal);
        if (t > 0 && t < best) {
            best = t;
            hit.distance = t;
            hit.id = s.id;
            hit.normal = normal;
            hit.inside = (s.kind == ShapeSphere || s.kind == ShapeBox) && dot(normal, d) > 0;
        }
    }
    return hit;
}

/// Whether anything stands between `o` and `far` along `d`.
public bool rayBlocked(float3 o, float3 d, float far)
{
    for (uint i = 0, count = ShapeList.count; i < count; i++) {
        Shape s = ShapeList.shapes[i];
        if (!mayMeet(s, o, d, far)) continue;
        float3 normal;
        float t = meetShape(s, o, d, normal);
        if (t > 0 && t < far) return true;
    }
    return false;
}

/// Where a ray from `at` should start so that it does not meet its own surface.
public float3 liftedFrom(float3 at, float3 normal) { return at + normal * 0.002 * max(1.0, length(at) * 0.01); }
