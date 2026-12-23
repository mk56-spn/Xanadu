module engine.touch_points;

// Where two solids touch. A solid is a box of half extents `half`, turned by a quaternion and rounded out by `radius`: with
// no half extents it is a ball, with one a capsule. engine.touch finds which shapes to ask about; this is the geometry.

public struct Solid { float3 position; float radius; float3 half; float4 rotation; };

/// How two solids meet: the unit vector from the first to the second, the gap between them along it (negative where they
/// overlap), and up to 4 points halfway between the two surfaces, w the gap there.
public struct Meeting {
    float3 normal;
    float apart;
    uint count;
    float4 points[4];
};

// ── Rotations: unit quaternions ──

public float3 turned(float4 q, float3 v)
{
    float3 t = 2 * cross(q.xyz, v);
    return v + q.w * t + cross(q.xyz, t);
}

public float3 unturned(float4 q, float3 v) { return turned(float4(-q.xyz, q.w), v); }

/// The rotation `first`, then `second`.
public float4 turnedBy(float4 first, float4 second)
{
    return float4(second.w * first.xyz + first.w * second.xyz + cross(second.xyz, first.xyz), second.w * first.w - dot(second.xyz, first.xyz));
}

// ── A solid's axes ──

struct Axes { float3 of[3]; };

Axes axesOf(float4 q)
{
    Axes a;
    a.of[0] = turned(q, float3(1, 0, 0));
    a.of[1] = turned(q, float3(0, 1, 0));
    a.of[2] = turned(q, float3(0, 0, 1));
    return a;
}

/// How far a box reaches from its middle along the unit vector n.
float reachAlong(Axes a, float3 half, float3 n)
{
    return abs(dot(a.of[0], n)) * half.x + abs(dot(a.of[1], n)) * half.y + abs(dot(a.of[2], n)) * half.z;
}

/// The point of a solid's box nearest to p.
float3 nearestIn(Solid s, Axes a, float3 p)
{
    float3 d = p - s.position, at = s.position;
    for (uint k = 0; k < 3; k++) at += a.of[k] * clamp(dot(d, a.of[k]), -s.half[k], s.half[k]);
    return at;
}

float3 cornerOf(Solid s, Axes a, uint corner)
{
    return s.position + a.of[0] * ((corner & 1) != 0 ? s.half.x : -s.half.x) + a.of[1] * ((corner & 2) != 0 ? s.half.y : -s.half.y);
}

/// The nearest points of two boxes that are apart. In the plane one of them is a corner. In space each point is moved to
/// the nearest one of the other box in turn, which settles in a few rounds.
void nearestPoints(Solid a, Axes fa, Solid b, Axes fb, bool flat, out float3 pa, out float3 pb)
{
    if (flat) {
        float best = 1e30;
        pa = a.position;
        pb = b.position;
        for (uint c = 0; c < 8; c++) {
            bool ofA = c < 4;
            float3 p = ofA ? cornerOf(a, fa, c) : cornerOf(b, fb, c - 4);
            float3 q = ofA ? nearestIn(b, fb, p) : nearestIn(a, fa, p);
            float distance = dot(q - p, q - p);
            if (distance >= best) continue;
            best = distance;
            pa = ofA ? p : q;
            pb = ofA ? q : p;
        }
        return;
    }
    pa = nearestIn(a, fa, b.position);
    pb = nearestIn(b, fb, pa);
    for (uint i = 0; i < 32; i++) {
        float3 next = nearestIn(a, fa, pb);
        if (all(next == pa)) break;
        pa = next;
        pb = nearestIn(b, fb, pa);
    }
}

/// The part of a box furthest along n: a corner, an edge or a face. `free` has a bit for each axis the part extends along.
struct Side { float3 middle; uint free; };

Side sideOf(Solid s, Axes a, float3 n)
{
    Side side;
    side.middle = s.position;
    side.free = 0;
    for (uint k = 0; k < 3; k++) {
        float along = dot(a.of[k], n);
        // Within about 11 degrees of flat the whole edge or face counts, so a box about to lie flat has all its points.
        if (abs(along) < 0.2 && s.half[k] > 0) side.free |= 1 << k;
        else side.middle += a.of[k] * (along < 0 ? -s.half[k] : s.half[k]);
    }
    return side;
}

void addPoint(inout Meeting m, float3 at, float apart, float within)
{
    if (apart > within || m.count >= 4) return;
    m.points[m.count] = float4(at, apart);
    m.count++;
}

/// How `a` and `b` meet. False when more than `within` apart. `flat`: both are in the z = 0 plane and turn only about z.
public bool meet(Solid a, Solid b, float within, bool flat, out Meeting m)
{
    m = {};
    float3 between = b.position - a.position;
    float round = a.radius + b.radius;
    float most = length(a.half) + length(b.half) + round + within;
    if (dot(between, between) > most * most) return false;
    Axes fa = axesOf(a.rotation), fb = axesOf(b.rotation);

    // The axis with the largest gap (or least overlap) between the boxes. One neither box has a size on doesn't count,
    // which is z in a 2D game. b's axes have to beat a's by a little, so that boxes lying flat keep one axis: a little of the
    // smaller box, for the other may be a ground as wide as the world.
    float slack = 0.001 * min(length(a.half), length(b.half));
    float3 normal = float3(1, 0, 0);
    float gap = -1e30;
    uint axes = flat ? 2 : 3;
    for (uint i = 0; i < 2 * axes; i++) {
        float3 n = i < axes ? fa.of[i] : fb.of[i - axes];
        float span = reachAlong(fa, a.half, n) + reachAlong(fb, b.half, n), along = dot(between, n);
        if (span <= 0 || abs(along) - span <= gap + (i == axes ? slack : 0)) continue;
        gap = abs(along) - span;
        normal = along < 0 ? -n : n;
    }
    bool balls = gap == -1e30;
    for (uint i = 0; !flat && !balls && i < 9; i++) {
        float3 n = cross(fa.of[i / 3], fb.of[i % 3]);
        float size = dot(n, n);
        if (size < 1e-6 || a.half[i / 3] <= 0 || b.half[i % 3] <= 0) continue;
        n /= sqrt(size);
        float along = dot(between, n), apart = abs(along) - reachAlong(fa, a.half, n) - reachAlong(fb, b.half, n);
        if (apart <= gap + 0.05 * abs(gap) + slack) continue;
        gap = apart;
        normal = along < 0 ? -n : n;
    }

    // Boxes that are apart meet at their nearest points.
    float3 pa = a.position, pb = b.position;
    bool nearest = gap > 0 || balls;
    if (nearest) {
        if (!balls) nearestPoints(a, fa, b, fb, flat, pa, pb);
        float distance = length(pb - pa);
        if (balls) gap = distance;
        if (distance > 1e-6) {
            float3 n = (pb - pa) / distance;
            if (balls || dot(n, normal) < 0.99) { normal = n; gap = distance; }
        }
    }
    m.normal = normal;
    m.apart = gap - round;
    if (m.apart > within) return false;

    Side sa = sideOf(a, fa, normal), sb = sideOf(b, fb, -normal);
    uint na = countbits(sa.free), nb = countbits(sb.free);
    if (na == 2 || nb == 2) facePoints(m, a, fa, sa, b, fb, sb, na == 2, within);
    else if (na == 1 && nb == 1) {
        float3 ea = fa.of[firstbitlow(sa.free)], eb = fb.of[firstbitlow(sb.free)];
        float ha = a.half[firstbitlow(sa.free)], hb = b.half[firstbitlow(sb.free)];
        if (dot(ea, eb) < 0) eb = -eb;
        if (dot(ea, eb) > 0.9) {
            // Two edges side by side touch along the length they share: a point at each end of it.
            float3 t = normalize(ea - normal * dot(ea, normal));
            float ka = dot(ea, t), kb = dot(eb, t), middle = dot(sb.middle - sa.middle, t);
            float low = max(-ha * ka, middle - hb * kb), high = min(ha * ka, middle + hb * kb);
            for (uint i = 0; i < 2 && high - low > slack; i++) {
                float s = i == 0 ? low : high;
                float3 qa = sa.middle + ea * (s / ka) + normal * a.radius, qb = sb.middle + eb * ((s - middle) / kb) - normal * b.radius;
                addPoint(m, 0.5 * (qa + qb), dot(qb - qa, normal), within);
            }
        }
        else if (!nearest) {
            // Two edges across each other: the point of a's nearest to b's.
            float3 r = sa.middle - sb.middle;
            float k = dot(ea, eb);
            pa = sa.middle + ea * clamp((k * dot(eb, r) - dot(ea, r)) / (1 - k * k), -ha, ha);
        }
    }
    if (m.count > 0) return true;
    // One point: the nearest one, or the corner that is furthest in.
    float3 at = nearest || (na == 1 && nb == 1) ? pa + normal * (a.radius + 0.5 * m.apart)
        : na == 0 ? sa.middle + normal * (a.radius + 0.5 * m.apart) : sb.middle - normal * (b.radius + 0.5 * m.apart);
    m.points[0] = float4(at, m.apart);
    m.count = 1;
    return true;
}

/// The points of a face against a corner, an edge or a face: the other's side cut to the face's, at most 4 of its corners.
void facePoints(inout Meeting m, Solid a, Axes fa, Side sa, Solid b, Axes fb, Side sb, bool faceOfA, float within)
{
    Solid face = faceOfA ? a : b, other = faceOfA ? b : a;
    Axes ff = faceOfA ? fa : fb, fo = faceOfA ? fb : fa;
    Side sf = faceOfA ? sa : sb, so = faceOfA ? sb : sa;
    float3 outward = faceOfA ? m.normal : -m.normal;
    uint u = (sf.free & 1) != 0 ? 0 : 1, v = (sf.free & 4) != 0 ? 2 : 1, up = 3 - u - v;
    float3 n = ff.of[up] * (dot(ff.of[up], outward) < 0 ? -1 : 1);

    float3 poly[8];
    uint count = 1;
    poly[0] = so.middle;
    if (so.free != 0) {
        uint first = firstbitlow(so.free), last = firstbithigh(so.free);
        float3 e = fo.of[first] * other.half[first], f = fo.of[last] * other.half[last];
        if (first == last) { poly[0] = so.middle - e; poly[1] = so.middle + e; count = 2; }
        else {
            poly[0] = so.middle - e - f; poly[1] = so.middle + e - f;
            poly[2] = so.middle + e + f; poly[3] = so.middle - e + f;
            count = 4;
        }
    }
    for (uint side = 0; side < 4 && count > 0; side++) {
        uint axis = side < 2 ? u : v;
        float3 cut = ff.of[axis] * ((side & 1) != 0 ? -1 : 1);
        float limit = face.half[axis] + dot(sf.middle, cut);
        float3 kept[8];
        uint n2 = 0;
        for (uint i = 0; i < count; i++) {
            float3 p = poly[i], q = poly[(i + 1) % count];
            float dp = dot(p, cut) - limit, dq = dot(q, cut) - limit;
            if (dp <= 0 && n2 < 8) kept[n2++] = p;
            // An edge on its own is cut once, not there and back.
            if ((dp < 0) != (dq < 0) && dp != 0 && dq != 0 && (count > 2 || i == 0) && n2 < 8) kept[n2++] = lerp(p, q, dp / (dp - dq));
        }
        count = n2;
        for (uint i = 0; i < count; i++) poly[i] = kept[i];
    }

    float round = a.radius + b.radius;
    float gaps[8];
    uint deepest = 0;
    for (uint i = 0; i < count; i++) {
        gaps[i] = dot(poly[i] - sf.middle, n) - round;
        if (gaps[i] < gaps[deepest]) deepest = i;
    }
    if (count == 0) return;
    // Of more than 4: the deepest, the one furthest from it, and the furthest to each side of the line between them.
    uint pick[4] = { 0, 1, 2, 3 };
    if (count > 4) {
        uint far = deepest, left = deepest, right = deepest;
        float mostFar = -1, mostLeft = 0, mostRight = 0;
        for (uint i = 0; i < count; i++) {
            float3 d = poly[i] - poly[deepest];
            if (dot(d, d) > mostFar) { mostFar = dot(d, d); far = i; }
        }
        for (uint i = 0; i < count; i++) {
            float area = dot(cross(poly[far] - poly[deepest], poly[i] - poly[deepest]), n);
            if (area > mostLeft) { mostLeft = area; left = i; }
            if (area < mostRight) { mostRight = area; right = i; }
        }
        pick[0] = deepest; pick[1] = far; pick[2] = left; pick[3] = right;
    }
    for (uint i = 0; i < min(count, 4); i++) {
        bool twice = false;
        for (uint k = 0; k < i; k++) twice = twice || pick[k] == pick[i];
        if (!twice) addPoint(m, poly[pick[i]] - n * (other.radius + 0.5 * gaps[pick[i]]), gaps[pick[i]], within);
    }
}

// ── Rays ──

/// How far p is outside the solid, both in its own space, and the way out from there. Negative inside. An axis the box has no
/// size on is no way out of it, which is z in a 2D game.
float gapTo(Solid s, float3 p, out float3 n)
{
    float3 q = abs(p) - s.half, side = float3(p.x < 0 ? -1 : 1, p.y < 0 ? -1 : 1, p.z < 0 ? -1 : 1);
    float3 away = max(q, float3(0)) * side;
    float distance = length(away);
    if (distance > 1e-6) { n = away / distance; return distance - s.radius; }
    float least = -1e30;
    n = unturned(s.rotation, float3(0, -1, 0));
    for (uint k = 0; k < 3; k++) {
        if (s.half[k] <= 0 || q[k] <= least) continue;
        least = q[k];
        n = float3(k == 0 ? side.x : 0, k == 1 ? side.y : 0, k == 2 ? side.z : 0);
    }
    return (least == -1e30 ? 0 : least) - s.radius;
}

/// Where the ray from `from` along `way`, a unit vector or 0, first meets the solid within `far`, and the way the surface
/// faces there. A ray that starts inside meets it at 0, `depth` in. One that starts on the surface and doesn't go in misses it.
public bool rayMeets(Solid s, float3 from, float3 way, float far, out float at, out float3 normal, out float depth)
{
    at = 0;
    depth = 0;
    normal = float3(0);
    float3 o = unturned(s.rotation, from - s.position), d = unturned(s.rotation, way), big = s.half + s.radius, n;
    // As near as numbers of this size come to it.
    float close = 1e-5 * length(big);
    float left = gapTo(s, o, n);
    if (left <= close) {
        if (left > -close && dot(d, n) >= 0) return false;
        normal = turned(s.rotation, n);
        depth = max(-left, 0);
        return true;
    }
    // The box around it.
    float enter = 0, leave = far;
    for (uint k = 0; k < 3; k++) {
        if (abs(d[k]) < 1e-9) { if (abs(o[k]) > big[k]) return false; continue; }
        float t0 = (-big[k] - o[k]) / d[k], t1 = (big[k] - o[k]) / d[k];
        enter = max(enter, min(t0, t1));
        leave = min(leave, max(t0, t1));
    }
    if (enter > leave) return false;
    // Then on by the distance left, which never passes through the surface.
    at = enter;
    for (uint i = 0; i < 64; i++) {
        left = gapTo(s, o + d * at, n);
        if (left <= close) break;
        at += left;
        if (at > leave) return false;
    }
    normal = turned(s.rotation, n);
    return true;
}
