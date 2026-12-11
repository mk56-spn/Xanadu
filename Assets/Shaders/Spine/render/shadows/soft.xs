module render.shadows.soft;
use render.shapes;

// Soft shadows from the shapes: the light is a disc `spread` radians across as seen from the point, and each shape
// hides part of it. A sphere or a capsule by its cone: how far the ray to the light's middle passes from the shape's
// edge, as an angle, against the light's own; that angle needs no samples and is exact for one occluder. A patch has
// no closed form, nor does a box's penumbra, so they take rays over the disc (a fixed spiral, so still, never noisy),
// after a test of the cone against their bounding sphere. Sheets are thin and flat:
// they shadow hard. Shapes multiply: two half-hiding shapes leave a quarter.

const uint SoftRays = 8u;

/// How much of the light a sphere (c, r) leaves, for a ray from `o` along `d` to a light `far` away.
float softSphere(float3 o, float3 d, float3 c, float r, float far, float spread)
{
    float3 oc = c - o;
    if (dot(oc, oc) <= r * r * 1.0004) return 1.0;   // on or in it: a convex shape never hides its own light
    float t = dot(oc, d);
    if (t <= 0.0 || t - r > far) return 1.0;          // behind the point, or past the light
    float pass = length(oc - d * t) - r;              // how far the ray clears the edge (< 0: through)
    if (spread <= 0.0) return pass < 0.0 ? 0.0 : 1.0;
    return smoothstep(-spread, spread, pass / t);
}

/// The same for a capsule: the sphere at the point of its axis nearest the ray.
float softCapsule(float3 o, float3 d, float3 a, float3 b, float r, float far, float spread)
{
    float3 ba = b - a, w = o - a;
    float bb = max(dot(ba, ba), 1e-8), db = dot(d, ba);
    float s = saturate((dot(ba, w) - db * dot(d, w)) / max(bb - db * db, 1e-8));
    float t = max(0.0, s * db - dot(d, w));
    s = saturate(dot(w + d * t, ba) / bb);
    return softSphere(o, d, a + ba * s, r, far, spread);
}

/// The share of the disc a patch or a box leaves: rays to a spiral of points on it.
float softRays(Shape s, float4* patchPoints, float3 o, float3 d, float far, float spread)
{
    float3 side = normalize(cross(d, abs(d.y) < 0.9 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0)));
    float3 up = cross(d, side);
    float width = tan(spread);
    float3 n;
    if (spread <= 0.0) {
        float t = shapesMeet(s, patchPoints, o, d, n);
        return t > 0.0 && t < far ? 0.0 : 1.0;
    }
    float seen = 0.0;
    for (uint i = 0u; i < SoftRays; i++) {
        float k = (float(i) + 0.5) / float(SoftRays);
        float a = float(i) * 2.3999632;   // the golden angle
        float3 ray = normalize(d + (side * cos(a) + up * sin(a)) * sqrt(k) * width);
        float t = shapesMeet(s, patchPoints, o, ray, n);
        seen += t > 0.0 && t < far ? 0.0 : 1.0;
    }
    return seen / float(SoftRays);
}

float shadowSoft(Shape* shapes, uint count, float4* patchPoints, float3 at, float3 normal, float3 toLight, float far,
    float spread)
{
    float3 o = at + normal * 0.002 * max(1.0, length(at) * 0.01);
    float seen = 1.0;
    for (uint i = 0u; i < min(count, ShapesMost) && seen > 0.0; i++) {
        Shape s = shapes[i];
        if (s.kind == ShapeSphere) {
            seen *= softSphere(o, toLight, s.a.xyz, s.a.w, far, spread);
        } else if (s.kind == ShapeCapsule) {
            seen *= softCapsule(o, toLight, s.a.xyz, s.b.xyz, s.a.w, far, spread);
        } else if (s.kind == ShapeSheet) {
            float3 n;
            float t = shapesSheet(o, toLight, s.a.xyz, s.b.xyz, s.c.xyz, n);
            if (t > 0.0 && t < far) seen = 0.0;
        } else {
            // the bounding sphere, widened by the cone, before any ray; a point inside it always asks
            float3 oc = s.a.xyz - o;
            float r = shapesBound(s);
            if (dot(oc, oc) <= r * r || softSphere(o, toLight, s.a.xyz, r, far, spread) < 1.0)
                seen *= softRays(s, patchPoints, o, toLight, far, spread);
        }
    }
    return seen;
}
