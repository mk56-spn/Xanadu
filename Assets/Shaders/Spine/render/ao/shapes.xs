module render.ao.shapes;
use render.shapes;

// Ambient occlusion from the shapes, in closed form: how much of the sky over a point each shape hides. A sphere by
// Quílez's exact cap formula; a capsule as the sphere at its nearest point; a patch as 16 discs, one a cell of a 4 x 4
// walk of its surface (Bunnell's disc form factor); a box exactly, by Lambert's form factor of each face that looks
// at the point, clipped to the point's horizon (the faces a convex box shows never overlap). Sheets are left to the probes: they are the large scale, and this
// is the small. A shape never hides the sky from itself.

float aoSphere(float3 at, float3 n, float4 sphere)
{
    float3 d = sphere.xyz - at;
    float l = length(d);
    float h = max(l / sphere.w, 1.0001);
    float nl = dot(n, d / l);
    float h2 = h * h, k2 = 1.0 - h2 * nl * nl;
    float hidden = max(0.0, nl) / h2;
    if (k2 > 0.001) {
        hidden = nl * acos(clamp(-nl * sqrt((h2 - 1.0) / max(1.0 - nl * nl, 1e-6)), -1.0, 1.0)) - sqrt(k2 * (h2 - 1.0));
        hidden = hidden / h2 + atan(sqrt(k2 / (h2 - 1.0)));
        hidden /= 3.1415927;
    }
    return saturate(hidden);
}

float aoDisc(float3 at, float3 n, float3 middle, float3 facing, float area)
{
    float3 d = middle - at;
    float d2 = max(dot(d, d), 1e-6);
    float3 to = d * rsqrt(d2);
    return area * saturate(dot(n, to)) * abs(dot(facing, to)) / (3.1415927 * d2 + area);
}

/// How much of the sky over (at, n) a convex polygon hides: Lambert's form factor, after the polygon is cut at the
/// horizon. `p` holds `count` corners (at most 4 in, 5 out of the cut), in order either way round.
float aoPolygon(float3 at, float3 n, float3 p[4])
{
    float3 cut[8];
    uint m = 0u;
    for (uint i = 0u; i < 4u; i++) {
        float3 a = p[i], b = p[(i + 1u) & 3u];
        float ha = dot(a - at, n) - 1e-4, hb = dot(b - at, n) - 1e-4;
        if (ha >= 0.0) cut[m++] = a;
        if ((ha >= 0.0) != (hb >= 0.0)) cut[m++] = a + (b - a) * (ha / (ha - hb));
    }
    if (m < 3u) return 0.0;
    float sum = 0.0;
    for (uint i = 0u; i < m; i++) {
        float3 a = normalize(cut[i] - at), b = normalize(cut[(i + 1u) % m] - at);
        float3 c = cross(a, b);
        float l = length(c);
        if (l < 1e-7) continue;
        sum += acos(clamp(dot(a, b), -1.0, 1.0)) * dot(n, c / l);
    }
    return abs(sum) / 6.2831853;
}

/// What a box hides: each face whose front the point stands before, by aoPolygon.
float aoBox(float3 at, float3 n, Shape s)
{
    ShapeFrame f = shapesFrame(s);
    float hidden = 0.0;
    for (uint face = 0u; face < 6u; face++) {
        uint k = face >> 1u;
        float side = (face & 1u) != 0u ? 1.0 : -1.0;
        float3 axes[3] = { f.x, f.y, f.z };
        float3 facing = axes[k] * side;
        float3 middle = f.middle + facing * f.halfSize[k];
        if (dot(at - middle, facing) <= 0.0) continue;
        uint ka = (k + 1u) % 3u, kb = (k + 2u) % 3u;
        float3 ea = axes[ka] * f.halfSize[ka], eb = axes[kb] * f.halfSize[kb];
        float3 corners[4] = { middle + ea + eb, middle + ea - eb, middle - ea - eb, middle - ea + eb };
        hidden += aoPolygon(at, n, corners);
    }
    return hidden;
}

/// How much sky shows at `at` (normal `n`, on entity `self`): 1 all of it.
float aoShapes(Shape* shapes, uint count, float4* patchPoints, float3 at, float3 n, uint self)
{
    float shown = 1.0;
    for (uint i = 0u; i < min(count, ShapesMost); i++) {
        Shape s = shapes[i];
        if (s.id == self) continue;
        float hidden = 0.0;
        if (s.kind == ShapeSphere) {
            hidden = aoSphere(at, n, s.a);
        } else if (s.kind == ShapeCapsule) {
            float3 ba = s.b.xyz - s.a.xyz;
            float3 q = s.a.xyz + ba * saturate(dot(at - s.a.xyz, ba) / max(dot(ba, ba), 1e-6));
            hidden = aoSphere(at, n, float4(q, s.a.w));
        } else if (s.kind == ShapeBox) {
            float3 d = s.a.xyz - at;
            float r = shapesBound(s), d2 = dot(d, d);
            if (dot(n, d) < -r || r * r < d2 * 0.0004) continue;   // all of it below the horizon, or a speck
            hidden = aoBox(at, n, s);
        } else if (s.kind == ShapePatch) {
            float4* p = patchPoints + s.patch * 16u;
            for (uint j = 0u; j < 4u; j++)
                for (uint k = 0u; k < 4u; k++) {
                    float3 du, dv;
                    float3 middle = shapesBezier(p, (float2(k, j) + 0.5) / 4.0, du, dv);
                    float3 across = cross(du, dv) / 16.0;
                    float area = length(across);
                    if (area > 1e-8) hidden += aoDisc(at, n, middle, across / area, area);
                }
        }
        shown *= 1.0 - saturate(hidden);
    }
    return shown;
}
