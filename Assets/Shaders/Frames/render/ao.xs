module render.ao;
using render.shapes;

// Ambient occlusion from the shapes, in closed form: how much of the sky over a point each shape hides. A sphere by
// Quílez's exact cap formula; a capsule or a tube as the sphere at its nearest point, a torus as the sphere at the
// nearest point of its ring; a patch as 16 discs, one a cell of a 4 x 4 walk of its surface; a box exactly, by Lambert's
// form factor of each face that looks at the point, clipped to the point's horizon. Sheets are left to the probes: they
// are the large scale, and this is the small. A shape never hides the sky from itself.

/// How strongly the shapes' occlusion darkens (0 off to 1 fully).
[Default(1)] uniform float aoStrength;

float hiddenBySphere(float3 at, float3 n, float3 middle, float r)
{
    float3 d = middle - at;
    float l = length(d);
    float h = max(l / r, 1.0001);
    float nl = dot(n, d / l);
    float h2 = h * h, k2 = 1 - h2 * nl * nl;
    float hidden = max(0.0, nl) / h2;
    if (k2 > 0.001) {
        hidden = nl * acos(clamp(-nl * sqrt((h2 - 1) / max(1 - nl * nl, 1e-6)), -1.0, 1.0)) - sqrt(k2 * (h2 - 1));
        hidden = hidden / h2 + atan(sqrt(k2 / (h2 - 1)));
        hidden /= 3.1415927;
    }
    return saturate(hidden);
}

float hiddenByDisc(float3 at, float3 n, float3 middle, float3 facing, float area)
{
    float3 d = middle - at;
    float d2 = max(dot(d, d), 1e-6);
    float3 to = d * rsqrt(d2);
    return area * saturate(dot(n, to)) * abs(dot(facing, to)) / (3.1415927 * d2 + area);
}

/// How much of the sky over (at, n) a four-cornered face hides: Lambert's form factor, after the face is cut at the
/// horizon.
float hiddenByFace(float3 at, float3 n, float3 p[4])
{
    float3 cut[8];
    uint m = 0;
    for (uint i = 0; i < 4; i++) {
        float3 a = p[i], b = p[(i + 1) & 3];
        float ha = dot(a - at, n) - 1e-4, hb = dot(b - at, n) - 1e-4;
        if (ha >= 0) cut[m++] = a;
        if ((ha >= 0) != (hb >= 0)) cut[m++] = a + (b - a) * (ha / (ha - hb));
    }
    if (m < 3) return 0;
    float sum = 0;
    for (uint i = 0; i < m; i++) {
        float3 a = normalize(cut[i] - at), b = normalize(cut[(i + 1) % m] - at);
        float3 c = cross(a, b);
        float l = length(c);
        if (l < 1e-7) continue;
        sum += acos(clamp(dot(a, b), -1.0, 1.0)) * dot(n, c / l);
    }
    return abs(sum) / 6.2831853;
}

/// What a box hides: each face whose front the point stands before.
float hiddenByBox(float3 at, float3 n, Shape s)
{
    BoxFrame f = boxFrame(s);
    float hidden = 0;
    for (uint face = 0; face < 6; face++) {
        uint k = face / 2;
        float side = (face & 1) != 0 ? 1 : -1;
        float3 axes[3] = { f.x, f.y, f.z };
        float3 facing = axes[k] * side;
        float3 middle = f.middle + facing * f.halfSize[k];
        if (dot(at - middle, facing) <= 0) continue;
        uint ka = (k + 1) % 3, kb = (k + 2) % 3;
        float3 ea = axes[ka] * f.halfSize[ka], eb = axes[kb] * f.halfSize[kb];
        float3 corners[4] = { middle + ea + eb, middle + ea - eb, middle - ea - eb, middle - ea + eb };
        hidden += hiddenByFace(at, n, corners);
    }
    return hidden;
}

float hiddenByShape(float3 at, float3 n, Shape s)
{
    switch (s.kind) {
    case ShapeSphere: return hiddenBySphere(at, n, s.a.xyz, s.a.w);
    case ShapeCapsule: {
        float3 ba = s.b.xyz - s.a.xyz;
        float3 q = s.a.xyz + ba * saturate(dot(at - s.a.xyz, ba) / max(dot(ba, ba), 1e-6));
        return hiddenBySphere(at, n, q, s.a.w);
    }
    case ShapeCylinder: {
        float3 q = s.a.xyz + s.b.xyz * clamp(dot(at - s.a.xyz, s.b.xyz), -s.b.w, s.b.w);
        return hiddenBySphere(at, n, q, s.a.w);
    }
    case ShapeTorus: {
        float3 d = at - s.a.xyz;
        float3 flat = d - s.b.xyz * dot(d, s.b.xyz);
        return hiddenBySphere(at, n, s.a.xyz + normalize(flat + 1e-6) * s.a.w, s.b.w);
    }
    case ShapeBox: {
        float3 d = s.a.xyz - at;
        float r = s.bound.w, d2 = dot(d, d);
        if (dot(n, d) < -r || r * r < d2 * 0.0004) return 0;   // all of it below the horizon, or a speck
        return hiddenByBox(at, n, s);
    }
    case ShapePatch: {
        float4* p = (float4*)ShapeList.patchPoints.baseAddr + s.patch * 16;
        float hidden = 0;
        for (uint j = 0; j < 4; j++)
            for (uint k = 0; k < 4; k++) {
                float3 du, dv;
                float3 middle = bezierPoint(p, (float2(k, j) + 0.5) / 4, du, dv);
                float3 across = cross(du, dv) / 16;
                float area = length(across);
                if (area > 1e-8) hidden += hiddenByDisc(at, n, middle, across / area, area);
            }
        return hidden;
    }
    default: return 0;
    }
}

/// How much sky shows at `at` (normal `n`, on the entity `self`): 1 all of it.
public float skyShown(float3 at, float3 n, uint self)
{
    float shown = 1;
    for (uint i = 0, count = ShapeList.count; i < count; i++) {
        Shape s = ShapeList.shapes[i];
        if (s.id != self) shown *= 1 - saturate(hiddenByShape(at, n, s));
    }
    return lerp(1, shown, saturate(aoStrength));
}
