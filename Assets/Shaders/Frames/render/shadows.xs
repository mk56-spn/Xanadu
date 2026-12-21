module render.shadows;
using render.shapes;

// Shadows from the shapes. A light is a disc `spread` radians across its radius as seen from the point, and each shape
// hides part of it (spread 0: a hard shadow). For a sphere, capsule, sheet or box what counts is how far the ray to the
// light's middle passes from the shape's edge, as an angle (negative: through it), against the light's own: smooth, with
// no samples. A sphere and a capsule give that angle in closed form, a sheet where the ray crosses its plane, and a box
// by searching along the ray, where its distance over how far along is lowest once only. A patch, torus or tube takes
// rays over the disc (a fixed spiral, so still, never noisy) after a test of the cone against the sphere round it.
// Shapes multiply: two half-hiding shapes leave a quarter.

const uint DiscRays = 16;
const uint SearchSteps = 14;

/// How much of the light a sphere (c, r) leaves, for a ray from `o` along `d` to a light `far` away.
float behindSphere(float3 o, float3 d, float3 c, float r, float far, float spread)
{
    float3 oc = c - o;
    if (dot(oc, oc) <= r * r * 1.0004) return 1;   // on or in it: a convex shape never hides its own light
    float t = dot(oc, d);
    if (t <= 0 || t - r > far) return 1;            // behind the point, or past the light
    float past = length(oc - d * t) - r;            // how far the ray clears the edge (< 0: through)
    if (spread <= 0) return past < 0 ? 0 : 1;
    return smoothstep(-spread, spread, past / t);
}

/// The same for a capsule: the sphere at the point of its axis nearest the ray.
float behindCapsule(float3 o, float3 d, float3 a, float3 b, float r, float far, float spread)
{
    float3 ba = b - a, w = o - a;
    float bb = max(dot(ba, ba), 1e-8), db = dot(d, ba);
    float s = saturate((dot(ba, w) - db * dot(d, w)) / max(bb - db * db, 1e-8));
    float t = max(0.0, s * db - dot(d, w));
    s = saturate(dot(w + d * t, ba) / bb);
    return behindSphere(o, d, a + ba * s, r, far, spread);
}

/// How much of the light is left by a shape the ray passes `angle` radians clear of (negative: it goes through).
float leftBy(float angle, float spread) { return spread <= 0 ? (angle < 0 ? 0 : 1) : smoothstep(-spread, spread, angle); }

/// Whether the light's cone misses the whole sphere round a shape, so the shape hides none of it. A point inside that
/// sphere always has to ask the shape.
bool missesBound(float3 o, float3 d, float4 bound, float far, float spread)
{
    float3 oc = bound.xyz - o;
    if (dot(oc, oc) <= bound.w * bound.w) return false;
    float t = dot(oc, d);
    return t <= 0 || t - bound.w > far || length(oc - d * t) - bound.w > spread * t;
}

/// The same for a sheet: where the ray crosses its plane, how far from its edge, seen across the ray.
float behindSheet(float3 o, float3 d, Shape s, float far, float spread)
{
    float3 n = normalize(cross(s.b.xyz, s.c.xyz));
    float dn = dot(d, n);
    if (abs(dn) < 1e-6) return 1;
    float t = dot(s.a.xyz - o, n) / dn;
    if (t <= 0 || t >= far) return 1;
    float3 q = o + d * t - s.a.xyz;
    float lb = length(s.b.xyz), lc = length(s.c.xyz);
    float2 past = abs(float2(dot(q, s.b.xyz) / lb, dot(q, s.c.xyz) / lc)) - float2(lb, lc);
    float away = length(max(past, 0.0)) + min(max(past.x, past.y), 0.0);
    return leftBy(away * abs(dn) / t, spread);
}

float boxDistance(float3 p, float3 halfSize)
{
    float3 q = abs(p) - halfSize;
    return length(max(q, 0.0)) + min(max(q.x, max(q.y, q.z)), 0.0);
}

/// The same for a box. Its distance along the ray over how far along is lowest once only (a convex distance over a
/// straight line), so a golden-section search finds that lowest angle.
float behindBox(float3 o, float3 d, Shape s, float far, float spread)
{
    float along = dot(s.bound.xyz - o, d);
    float low = max(along - s.bound.w, 0.001), high = min(along + s.bound.w, far);
    if (low >= high) return 1;
    BoxFrame f = boxFrame(s);
    float3 r = o - f.middle;
    float3 ro = float3(dot(r, f.x), dot(r, f.y), dot(r, f.z)), rd = float3(dot(d, f.x), dot(d, f.y), dot(d, f.z));
    float a = high - (high - low) * 0.618034, b = low + (high - low) * 0.618034;
    float atA = boxDistance(ro + rd * a, f.halfSize) / a, atB = boxDistance(ro + rd * b, f.halfSize) / b;
    for (uint i = 0; i < SearchSteps; i++) {
        if (atA < atB) {
            high = b;
            b = a;
            atB = atA;
            a = high - (high - low) * 0.618034;
            atA = boxDistance(ro + rd * a, f.halfSize) / a;
        } else {
            low = a;
            a = b;
            atA = atB;
            b = low + (high - low) * 0.618034;
            atB = boxDistance(ro + rd * b, f.halfSize) / b;
        }
    }
    return leftBy(min(atA, atB), spread);
}

/// The share of the disc a shape leaves: rays to a spiral of points on it.
float behindByRays(Shape s, float3 o, float3 d, float far, float spread)
{
    float3 side = normalize(cross(d, abs(d.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
    float3 up = cross(d, side);
    float width = tan(spread);
    float3 n;
    uint rays = spread <= 0 ? 1 : DiscRays;
    float seen = 0;
    for (uint i = 0; i < rays; i++) {
        float k = (i + 0.5) / rays;
        float a = i * 2.3999632;   // the golden angle
        float3 ray = rays == 1 ? d : normalize(d + (side * cos(a) + up * sin(a)) * sqrt(k) * width);
        float t = meetShape(s, o, ray, n);
        seen += t > 0 && t < far ? 0 : 1;
    }
    return seen / rays;
}

/// How much light from `toLight` (unit), `far` away, reaches `at` (normal `normal`): 0 none to 1 all.
public float lightSeen(float3 at, float3 normal, float3 toLight, float far, float spread)
{
    float3 o = liftedFrom(at, normal);
    float seen = 1;
    for (uint i = 0, count = ShapeList.count; i < count && seen > 0; i++) {
        Shape s = ShapeList.shapes[i];
        if (s.kind == ShapeSphere) {
            seen *= behindSphere(o, toLight, s.a.xyz, s.a.w, far, spread);
        } else if (s.kind == ShapeCapsule) {
            seen *= behindCapsule(o, toLight, s.a.xyz, s.b.xyz, s.a.w, far, spread);
        } else if (s.kind == ShapeSheet) {
            seen *= behindSheet(o, toLight, s, far, spread);
        } else if (!missesBound(o, toLight, s.bound, far, spread)) {
            if (s.kind == ShapeBox)
                seen *= behindBox(o, toLight, s, far, spread);
            else
                seen *= behindByRays(s, o, toLight, far, spread);
        }
    }
    return seen;
}
