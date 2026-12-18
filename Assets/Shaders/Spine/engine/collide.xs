module engine.collide;

// Collision detection on the Spine (Docs/xslang/spine.md §9.4k). An entity takes part by wearing a Position and one
// shape component: Circle(radius) or Box2D(half) in 2D (z ignored, shapes live in the z = 0 plane), Sphere(radius) or
// Box3D(half) in 3D (an axis-aligned box, half extents). If an entity wears more than one shape, the first in the
// order Circle, Box2D, Sphere, Box3D is the one used. An optional CollisionLayer(layer, mask) filters pairs: two
// colliders collide when (a.layer & b.mask) != 0 and (b.layer & a.mask) != 0; without the component a collider has
// layer 1 and mask 0xFFFFFFFF.
//
// Each frame, before the stack's own systems run: the colliders are gathered, fingerprinted (count and two summed
// record hashes) and, when the fingerprint changed, rebuilt. A uniform grid (cell size = twice the largest half
// extent, one entry per collider hashed by its centre cell) is sorted with a four-pass 8-bit multi-workgroup radix
// sort; each collider probes half of its 3 x 3 (2D) or 3 x 3 x 3 (3D) neighbouring cells, tests AABB overlap and
// emits candidate pairs once; the narrow phase tests each pair exactly and writes contacts; those are sorted by
// (a.id, b.id) with a five-pass radix sort (entity ids are 20 bits) and compared with the previous frame's sorted
// contacts. When nothing moved (same fingerprint) the grid, narrow phase and sorts are skipped and the previous
// contacts simply raise CollisionStayed again.
//
// Events are emitted in ascending (a.id, b.id) order: CollisionStarted for a pair new this frame, CollisionStayed
// for a pair that was already in contact, CollisionEnded for a pair in contact last frame that is no longer. a is
// always the lower id, normal is the unit vector from a to b and depth the penetration depth (0 for Ended).
// CollisionEnded is raised with the previous frame's entity handles, so a despawned entity's contacts end cleanly.
// The event streams hold CollisionEventCapacity (16384) rows a frame; more raises the world's events cap error when
// the stream is consumed.

/// Where a collider sits in the world (2D shapes use x and y and sit at z = 0).
public component Position {
    float3 at;
}

/// Layer and mask bits for collision filtering (optional: layer 1 and mask 0xFFFFFFFF when absent).
public component CollisionLayer {
    uint layer = 1u;
    uint mask = 0xFFFFFFFFu;
}

/// A 2D circle: its radius.
public component Circle {
    float radius = 1.0;
}

/// A 2D axis-aligned box: its half extents in x and y.
public component Box2D {
    float2 half = float2(0.5, 0.5);
}

/// A 3D sphere: its radius.
public component Sphere {
    float radius = 1.0;
}

/// A 3D axis-aligned box: its half extents in x, y and z.
public component Box3D {
    float3 half = float3(0.5, 0.5, 0.5);
}

/// Most colliders gathered in a frame; more overflows (see collisionOverflowed) and drops the rest.
public const uint CollisionMaxColliders = 131072u;

/// Most candidate pairs a frame; more overflows and drops the rest.
public const uint CollisionMaxCandidates = 1048576u;

/// Most contacts (overlapping pairs) a frame; more overflows and drops the rest.
public const uint CollisionMaxContacts = 262144u;

/// Rows an event stream holds a frame.
public const uint CollisionEventCapacity = 16384u;

/// A pair came into contact this frame. normal points from a to b; depth is the penetration depth.
public event CollisionStarted[16384] {
    Entity a;
    Entity b;
    float3 normal;
    float depth;
}

/// A pair stayed in contact this frame.
public event CollisionStayed[16384] {
    Entity a;
    Entity b;
    float3 normal;
    float depth;
}

/// A pair in contact last frame is no longer in contact. normal and depth are zero.
public event CollisionEnded[16384] {
    Entity a;
    Entity b;
    float3 normal;
    float depth;
}

/// Whether the last collision step overflowed a capacity (colliders, candidates or contacts). Call from a system.
public bool collisionOverflowed() {
    return collideState.slot(0u)[StOverflow] != 0u;
}

// ── Internal state, records and buffers ─────────────────────────────────────
const uint StColliderCount = 0u;
const uint StHashA = 1u;
const uint StHashB = 2u;
const uint StMaxHalf = 3u;
const uint StChanged = 4u;
const uint StRun = 5u;
const uint StCellSize = 6u;
const uint StCandidateCount = 7u;
const uint StContactCount = 8u;
const uint StEmitCount = 9u;
const uint StEndCount = 10u;
const uint StOverflow = 11u;
const uint StColPrevCount = 12u;
const uint StColPrevHashA = 13u;
const uint StColPrevHashB = 14u;
const uint StContactPrevCount = 15u;
const uint StFrameStamp = 16u;
const uint StHasShape = 17u;
const uint StShapeCount0 = 18u;
const uint StShapeOffset0 = 22u;
const uint StResetWords = 12u;
const uint CollisionGridTable = 262144u;
const uint CollisionMaxWarps = 4096u;

const uint KindCircle = 0u;
const uint KindBox2D = 1u;
const uint KindSphere = 2u;
const uint KindBox3D = 3u;

struct ColliderRec {
    Entity e;
    uint kind;
    uint layer;
    uint mask;
    float3 center;
    float3 half;
    float radius;
};

struct ContactRec {
    Entity a;
    Entity b;
    float3 normal;
    float depth;
};

struct ContactHit {
    bool hit;
    float3 normal;
    float depth;
};

pool Buffer collideState[1] { type: uint, rows: 32 };
pool Buffer colliderTempEntity[1] { type: uint2, rows: CollisionMaxColliders * 4u };
pool Buffer colliderTempMeta[1] { type: uint4, rows: CollisionMaxColliders * 4u };
pool Buffer colliderTempCenter[1] { type: float4, rows: CollisionMaxColliders * 4u };
pool Buffer colliderTempHalf[1] { type: float4, rows: CollisionMaxColliders * 4u };
pool Buffer shapeWarpCounts[1] { type: uint2, rows: CollisionMaxWarps * 4u };
pool Buffer colliderEntity[1] { type: uint2, rows: CollisionMaxColliders };
pool Buffer colliderMeta[1] { type: uint4, rows: CollisionMaxColliders };
pool Buffer colliderCenter[1] { type: float4, rows: CollisionMaxColliders };
pool Buffer colliderHalf[1] { type: float4, rows: CollisionMaxColliders };
pool Buffer colliderCells[1] { type: int4, rows: CollisionMaxColliders };
pool Buffer gridHead[1] { type: uint, rows: CollisionGridTable };
pool Buffer gridNext[1] { type: uint, rows: CollisionMaxColliders };
pool Buffer candidatePairs[1] { type: uint2, rows: CollisionMaxCandidates };
pool Buffer contactSortA[1] { type: ContactRec, rows: CollisionMaxContacts };
pool Buffer contactSortB[1] { type: ContactRec, rows: CollisionMaxContacts };
pool Buffer contactPrev[1] { type: ContactRec, rows: CollisionMaxContacts };
pool Buffer radixCounts[1] { type: uint, rows: CollisionMaxContacts };

// ── Helpers ─────────────────────────────────────────────────────────────────
ColliderRec collideLoad(uint i) {
    ColliderRec c;
    uint2 e = colliderEntity.slot(0u)[i];
    uint4 m = colliderMeta.slot(0u)[i];
    float4 ce = colliderCenter.slot(0u)[i];
    float4 hf = colliderHalf.slot(0u)[i];
    c.e.id = e.x;
    c.e.gen = e.y;
    c.kind = m.x;
    c.layer = m.y;
    c.mask = m.z;
    c.radius = asfloat(m.w);
    c.center = ce.xyz;
    c.half = hf.xyz;
    return c;
}

ColliderRec collideLoadTemp(uint shape, uint local) {
    uint i = shape * CollisionMaxColliders + local;
    ColliderRec c;
    uint2 e = colliderTempEntity.slot(0u)[i];
    uint4 m = colliderTempMeta.slot(0u)[i];
    float4 ce = colliderTempCenter.slot(0u)[i];
    float4 hf = colliderTempHalf.slot(0u)[i];
    c.e.id = e.x;
    c.e.gen = e.y;
    c.kind = m.x;
    c.layer = m.y;
    c.mask = m.z;
    c.radius = asfloat(m.w);
    c.center = ce.xyz;
    c.half = hf.xyz;
    return c;
}

uint collideMix(uint h, uint v) { return (h ^ v) * 16777619u; }

uint collideRecHashA(ColliderRec c) {
    uint h = 2166136261u;
    h = collideMix(h, c.e.id);
    h = collideMix(h, c.e.gen);
    h = collideMix(h, c.kind);
    h = collideMix(h, c.layer);
    h = collideMix(h, c.mask);
    h = collideMix(h, asuint(c.center.x));
    h = collideMix(h, asuint(c.center.y));
    h = collideMix(h, asuint(c.center.z));
    h = collideMix(h, asuint(c.half.x));
    h = collideMix(h, asuint(c.half.y));
    h = collideMix(h, asuint(c.half.z));
    h = collideMix(h, asuint(c.radius));
    return h;
}

uint collideRecHashB(ColliderRec c) {
    uint h = 0x9E3779B9u;
    h = (h + c.e.id) * 0x85EBCA6Bu;
    h = (h ^ (h >> 13u)) + c.e.gen;
    h = (h + c.kind + 0x165667B1u) * 0xC2B2AE35u;
    h = (h ^ c.layer) * 0x27D4EB2Fu;
    h = (h ^ c.mask) + 0x165667B1u;
    h = (h ^ asuint(c.center.x)) * 0x9E3779B1u;
    h = (h + asuint(c.center.y)) * 0x85EBCA77u;
    h = (h ^ asuint(c.center.z)) * 0xC2B2AE3Du;
    h = (h + asuint(c.half.x)) * 0x27D4EB2Du;
    h = (h ^ asuint(c.half.y)) * 0x165667B1u;
    h = (h + asuint(c.half.z)) * 0x9E3779B1u;
    h = (h ^ asuint(c.radius)) * 0x85EBCA6Bu;
    return h ^ (h >> 15u);
}

float collideMaxHalf(ColliderRec c) {
    return max(max(c.half.x, c.half.y), c.half.z);
}

uint collideCellHash(int3 c) {
    uint h = asuint(c.x) * 73856093u ^ asuint(c.y) * 19349663u ^ asuint(c.z) * 83492791u;
    h ^= h >> 16u;
    h *= 0x7feb352du;
    h ^= h >> 15u;
    h *= 0x846ca68bu;
    h ^= h >> 16u;
    return h;
}

int3 collideCellOffset(uint k, bool dim3) {
    if (!dim3) {
        if (k == 0u) return int3(0, 0, 0);
        if (k == 1u) return int3(1, 0, 0);
        if (k == 2u) return int3(-1, 1, 0);
        if (k == 3u) return int3(0, 1, 0);
        return int3(1, 1, 0);
    }
    if (k == 0u) return int3(0, 0, 0);
    if (k <= 9u) {
        uint q = k - 1u;
        int dx = int(q % 3u) - 1;
        int dy = int((q / 3u) % 3u) - 1;
        return int3(dx, dy, 1);
    }
    uint q = k - 10u;
    if (q == 0u) return int3(1, 0, 0);
    if (q == 1u) return int3(-1, 1, 0);
    if (q == 2u) return int3(0, 1, 0);
    return int3(1, 1, 0);
}

uint collideContactDigit(ContactRec c, uint pass) {
    uint64_t key = (uint64_t(c.a.id) << 20u) | uint64_t(c.b.id);
    return uint((key >> uint64_t(pass * 8u)) & 255ull);
}

ContactHit collideNoHit() {
    ContactHit h;
    h.hit = false;
    h.normal = float3(0.0, 0.0, 0.0);
    h.depth = 0.0;
    return h;
}

ContactHit collideBallBall(float3 ca, float ra, float3 cb, float rb, bool dim3) {
    ContactHit h = collideNoHit();
    float3 d = cb - ca;
    if (!dim3) d.z = 0.0;
    float dist = length(d);
    float sum = ra + rb;
    if (dist > sum) return h;
    h.hit = true;
    h.depth = sum - dist;
    h.normal = dist > 1e-6 ? d / dist : float3(1.0, 0.0, 0.0);
    return h;
}

ContactHit collideBoxBox(float3 ca, float3 ha, float3 cb, float3 hb, bool dim3) {
    ContactHit h = collideNoHit();
    float3 d = cb - ca;
    float3 ov = ha + hb - abs(d);
    if (ov.x < 0.0 || ov.y < 0.0 || (dim3 && ov.z < 0.0)) return h;
    float depth = ov.x;
    float3 n = float3(d.x >= 0.0 ? 1.0 : -1.0, 0.0, 0.0);
    if (ov.y < depth) {
        depth = ov.y;
        n = float3(0.0, d.y >= 0.0 ? 1.0 : -1.0, 0.0);
    }
    if (dim3 && ov.z < depth) {
        depth = ov.z;
        n = float3(0.0, 0.0, d.z >= 0.0 ? 1.0 : -1.0);
    }
    h.hit = true;
    h.normal = n;
    h.depth = depth;
    return h;
}

ContactHit collideBallBox(float3 ball, float r, float3 boxC, float3 boxH, bool dim3) {
    ContactHit h = collideNoHit();
    float3 p = ball - boxC;
    if (!dim3) p.z = 0.0;
    float3 bh = boxH;
    if (!dim3) bh.z = 0.0;
    float3 q = clamp(p, -bh, bh);
    float3 diff = p - q;
    float dist = length(diff);
    if (dist > 1e-6) {
        if (dist > r) return h;
        h.hit = true;
        h.depth = r - dist;
        h.normal = -diff / dist;
        if (!dim3) h.normal.z = 0.0;
        return h;
    }
    // The ball's centre is inside the box: leave through the nearest face.
    float best = bh.x - abs(p.x);
    uint axis = 0u;
    float oy = bh.y - abs(p.y);
    if (oy < best) { best = oy; axis = 1u; }
    if (dim3) {
        float oz = bh.z - abs(p.z);
        if (oz < best) { best = oz; axis = 2u; }
    }
    float coord = axis == 0u ? p.x : (axis == 1u ? p.y : p.z);
    float sign = coord >= 0.0 ? -1.0 : 1.0;
    h.hit = true;
    h.depth = best + r;
    h.normal = axis == 0u ? float3(sign, 0.0, 0.0) : (axis == 1u ? float3(0.0, sign, 0.0) : float3(0.0, 0.0, sign));
    return h;
}

ContactHit collideNarrow(ColliderRec a, ColliderRec b) {
    ContactHit none = collideNoHit();
    if (a.e.id == b.e.id) return none;
    bool a2 = a.kind < 2u, b2 = b.kind < 2u;
    if (a2 != b2) return none;
    if (a.kind == KindCircle && b.kind == KindCircle)
        return collideBallBall(a.center, a.radius, b.center, b.radius, false);
    if (a.kind == KindBox2D && b.kind == KindBox2D)
        return collideBoxBox(a.center, a.half, b.center, b.half, false);
    if (a.kind == KindSphere && b.kind == KindSphere)
        return collideBallBall(a.center, a.radius, b.center, b.radius, true);
    if (a.kind == KindBox3D && b.kind == KindBox3D)
        return collideBoxBox(a.center, a.half, b.center, b.half, true);
    if (a.kind == KindCircle && b.kind == KindBox2D)
        return collideBallBox(a.center, a.radius, b.center, b.half, false);
    if (a.kind == KindBox2D && b.kind == KindCircle) {
        ContactHit h = collideBallBox(b.center, b.radius, a.center, a.half, false);
        h.normal = -h.normal;
        return h;
    }
    if (a.kind == KindSphere && b.kind == KindBox3D)
        return collideBallBox(a.center, a.radius, b.center, b.half, true);
    if (a.kind == KindBox3D && b.kind == KindSphere) {
        ContactHit h = collideBallBox(b.center, b.radius, a.center, a.half, true);
        h.normal = -h.normal;
        return h;
    }
    return none;
}

void collideGather(Entity e, uint kind, float3 center, float3 half, float radius, uint shape, uint tid) {
    uint layer = 1u, mask = 0xFFFFFFFFu;
    if (has<CollisionLayer>(e)) {
        CollisionLayer f = get<CollisionLayer>(e);
        layer = f.layer;
        mask = f.mask;
    }
    uint* st = collideState.slot(0u);
    uint stamp = st[StFrameStamp];
    if (tid == 0u) st[StHasShape] = 1u;
    uint lane = WaveGetLaneIndex();
    uint lanes = WaveGetLaneCount();
    uint active = WaveActiveCountBits(true);
    if (lane == 0u) {
        uint warp = tid / lanes;
        if (warp < CollisionMaxWarps)
            shapeWarpCounts.slot(0u)[shape * CollisionMaxWarps + warp] = uint2(stamp, active);
    }
    if (tid >= CollisionMaxColliders) {
        st[StOverflow] = 1u;
        return;
    }
    uint slot = shape * CollisionMaxColliders + tid;
    colliderTempEntity.slot(0u)[slot] = uint2(e.id, e.gen);
    colliderTempMeta.slot(0u)[slot] = uint4(kind, layer, mask, asuint(radius));
    colliderTempCenter.slot(0u)[slot] = float4(center, 0.0);
    colliderTempHalf.slot(0u)[slot] = float4(half, 0.0);
}

void collideGridPairs(uint i, uint n) {
    ColliderRec a = collideLoad(i);
    int4 ac = colliderCells.slot(0u)[i];
    bool dim3 = a.kind >= 2u;
    uint cells = dim3 ? 14u : 5u;
    for (uint k = 0u; k < cells; k++) {
        int3 off = collideCellOffset(k, dim3);
        int3 cc = int3(ac.x + off.x, ac.y + off.y, ac.z + off.z);
        uint hash = collideCellHash(cc);
        uint j = gridHead.slot(0u)[hash & (CollisionGridTable - 1u)];
        while (j != 0xFFFFFFFFu) {
            uint nextJ = gridNext.slot(0u)[j];
            int4 jc = colliderCells.slot(0u)[j];
            if (jc.x == cc.x && jc.y == cc.y && jc.z == cc.z && !(k == 0u && j <= i)) {
                ColliderRec b = collideLoad(j);
                if (a.e.id != b.e.id && (a.kind < 2u) == (b.kind < 2u)
                    && (a.layer & b.mask) != 0u && (b.layer & a.mask) != 0u) {
                    float3 d = abs(a.center - b.center);
                    if (d.x <= a.half.x + b.half.x && d.y <= a.half.y + b.half.y && d.z <= a.half.z + b.half.z) {
                        uint slot;
                        InterlockedAdd(collideState.slot(0u)[StCandidateCount], 1u, slot);
                        if (slot < CollisionMaxCandidates) candidatePairs.slot(0u)[slot] = uint2(i, j);
                        else collideState.slot(0u)[StOverflow] = 1u;
                    }
                }
            }
            j = nextJ;
        }
    }
}

bool collidePrevHas(ContactRec c) {
    uint n = min(collideState.slot(0u)[StContactPrevCount], CollisionMaxContacts);
    uint64_t key = (uint64_t(c.a.id) << 20u) | uint64_t(c.b.id);
    uint lo = 0u, hi = n;
    while (lo < hi) {
        uint mid = (lo + hi) >> 1u;
        ContactRec m = contactPrev.slot(0u)[mid];
        uint64_t mk = (uint64_t(m.a.id) << 20u) | uint64_t(m.b.id);
        if (mk < key) lo = mid + 1u;
        else hi = mid;
    }
    if (lo >= n) return false;
    ContactRec m = contactPrev.slot(0u)[lo];
    return m.a.id == c.a.id && m.a.gen == c.a.gen && m.b.id == c.b.id && m.b.gen == c.b.gen;
}

bool collideCurHas(ContactRec c) {
    uint n = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    uint64_t key = (uint64_t(c.a.id) << 20u) | uint64_t(c.b.id);
    uint lo = 0u, hi = n;
    while (lo < hi) {
        uint mid = (lo + hi) >> 1u;
        ContactRec m = contactSortB.slot(0u)[mid];
        uint64_t mk = (uint64_t(m.a.id) << 20u) | uint64_t(m.b.id);
        if (mk < key) lo = mid + 1u;
        else hi = mid;
    }
    if (lo >= n) return false;
    ContactRec m = contactSortB.slot(0u)[lo];
    return m.a.id == c.a.id && m.a.gen == c.a.gen && m.b.id == c.b.id && m.b.gen == c.b.gen;
}

// ── Frame start: gather and fingerprint ─────────────────────────────────────
system collide_begin once
{
    uint* st = collideState.slot(0u);
    for (uint i = 0u; i < StResetWords; i++) st[i] = 0u;
    st[StHasShape] = 0u;
    for (uint s = 0u; s < 4u; s++) st[StShapeCount0 + s] = 0u;
    st[StFrameStamp] = st[StFrameStamp] + 1u;
    if (st[StFrameStamp] == 0u) st[StFrameStamp] = 1u;
}

system collide_gather_circle
    after collide_begin
    each entity e (in Position p, in Circle c)
{
    float r = max(c.radius, 0.0);
    collideGather(e, KindCircle, float3(p.at.x, p.at.y, 0.0), float3(r, r, 0.0), r, 0u, _tid.x);
}

system collide_gather_box2d
    after collide_begin
    each entity e (in Position p, in Box2D b)
    without Circle
{
    float2 h = abs(b.half);
    collideGather(e, KindBox2D, float3(p.at.x, p.at.y, 0.0), float3(h.x, h.y, 0.0), 0.0, 1u, _tid.x);
}

system collide_gather_sphere
    after collide_begin
    each entity e (in Position p, in Sphere s)
    without Circle, Box2D
{
    float r = max(s.radius, 0.0);
    collideGather(e, KindSphere, p.at, float3(r, r, r), r, 2u, _tid.x);
}

system collide_gather_box3d
    after collide_begin
    each entity e (in Position p, in Box3D b)
    without Circle, Box2D, Sphere
{
    float3 h = abs(b.half);
    collideGather(e, KindBox3D, p.at, h, 0.0, 3u, _tid.x);
}

system collide_counts
    after collide_gather_circle, collide_gather_box2d, collide_gather_sphere, collide_gather_box3d
    when collideState[StHasShape] != 0u
    groups 4 of 256
{
    groupshared uint warpSums[256];
    uint shape = _wg.x;
    uint g = _gid.x;
    uint stamp = collideState.slot(0u)[StFrameStamp];
    uint sum = 0u;
    for (uint w = g; w < CollisionMaxWarps; w += 256u) {
        uint2 v = shapeWarpCounts.slot(0u)[shape * CollisionMaxWarps + w];
        if (v.x == stamp) sum += v.y;
    }
    warpSums[g] = sum;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 128u; step > 0u; step >>= 1u) {
        if (g < step) warpSums[g] += warpSums[g + step];
        GroupMemoryBarrierWithGroupSync();
    }
    if (g == 0u) collideState.slot(0u)[StShapeCount0 + shape] = warpSums[0];
}

system collide_offsets
    after collide_counts
    once
{
    uint* st = collideState.slot(0u);
    uint off = 0u;
    bool over = st[StOverflow] != 0u;
    for (uint shape = 0u; shape < 4u; shape++) {
        st[StShapeOffset0 + shape] = off;
        uint count = st[StShapeCount0 + shape];
        uint room = CollisionMaxColliders - off;
        if (count > room) { over = true; count = room; }
        off += count;
    }
    st[StColliderCount] = off;
    if (over) st[StOverflow] = 1u;
}

system collide_prepare
    after collide_offsets
    groups (min(collideState[StColliderCount], CollisionMaxColliders) + 255u) / 256u of 256
{
    groupshared uint sA[256];
    groupshared uint sB[256];
    groupshared uint sM[256];
    uint g = _gid.x;
    uint t = _tid.x;
    uint n = min(collideState.slot(0u)[StColliderCount], CollisionMaxColliders);
    uint hA = 0u, hB = 0u, m = 0u;
    if (t < n) {
        uint off0 = collideState.slot(0u)[StShapeOffset0];
        uint off1 = collideState.slot(0u)[StShapeOffset0 + 1u];
        uint off2 = collideState.slot(0u)[StShapeOffset0 + 2u];
        uint off3 = collideState.slot(0u)[StShapeOffset0 + 3u];
        uint shape = 0u, local = t;
        if (t >= off1) {
            if (t < off2) { shape = 1u; local = t - off1; }
            else if (t < off3) { shape = 2u; local = t - off2; }
            else { shape = 3u; local = t - off3; }
        }
        uint src = shape * CollisionMaxColliders + local;
        uint2 e = colliderTempEntity.slot(0u)[src];
        uint4 mt = colliderTempMeta.slot(0u)[src];
        float4 ce = colliderTempCenter.slot(0u)[src];
        float4 hf = colliderTempHalf.slot(0u)[src];
        colliderEntity.slot(0u)[t] = e;
        colliderMeta.slot(0u)[t] = mt;
        colliderCenter.slot(0u)[t] = ce;
        colliderHalf.slot(0u)[t] = hf;
        ColliderRec c;
        c.e.id = e.x;
        c.e.gen = e.y;
        c.kind = mt.x;
        c.layer = mt.y;
        c.mask = mt.z;
        c.radius = asfloat(mt.w);
        c.center = ce.xyz;
        c.half = hf.xyz;
        hA = collideRecHashA(c);
        hB = collideRecHashB(c);
        m = asuint(collideMaxHalf(c));
    }
    sA[g] = hA;
    sB[g] = hB;
    sM[g] = m;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 128u; step > 0u; step >>= 1u) {
        if (g < step) {
            sA[g] += sA[g + step];
            sB[g] += sB[g + step];
            sM[g] = max(sM[g], sM[g + step]);
        }
        GroupMemoryBarrierWithGroupSync();
    }
    if (g == 0u) {
        uint* st = collideState.slot(0u);
        InterlockedAdd(st[StHashA], sA[0]);
        InterlockedAdd(st[StHashB], sB[0]);
        InterlockedMax(st[StMaxHalf], sM[0]);
    }
}

system collide_decide
    after collide_prepare
    once
{
    uint* st = collideState.slot(0u);
    uint actual = st[StColliderCount];
    uint n = min(actual, CollisionMaxColliders);
    uint hA = st[StHashA];
    uint hB = st[StHashB];
    bool changed = actual != st[StColPrevCount] || hA != st[StColPrevHashA] || hB != st[StColPrevHashB]
        || st[StOverflow] != 0u;
    st[StChanged] = changed ? 1u : 0u;
    st[StRun] = changed && n >= 2u ? 1u : 0u;
    float maxHalf = asfloat(st[StMaxHalf]);
    float cell = max(maxHalf * 2.0 * 1.0005 + 0.0001, 0.0001);
    st[StCellSize] = asuint(cell);
}

// ── Uniform grid broad phase: hashed cells with chained buckets ──────────────
system collide_grid_clear
    after collide_decide
    when collideState[StRun] != 0u
    groups (CollisionGridTable + 255u) / 256u of 256
{
    uint t = _tid.x;
    if (t < CollisionGridTable) gridHead.slot(0u)[t] = 0xFFFFFFFFu;
}

system collide_grid_build
    after collide_grid_clear
    when collideState[StRun] != 0u
    groups (min(collideState[StColliderCount], CollisionMaxColliders) + 255u) / 256u of 256
{
    uint t = _tid.x;
    uint n = min(collideState.slot(0u)[StColliderCount], CollisionMaxColliders);
    if (t >= n) return;
    float4 ce = colliderCenter.slot(0u)[t];
    float cell = asfloat(collideState.slot(0u)[StCellSize]);
    int3 cc = int3(int(floor(ce.x / cell)), int(floor(ce.y / cell)), int(floor(ce.z / cell)));
    uint hash = collideCellHash(cc);
    colliderCells.slot(0u)[t] = int4(cc.x, cc.y, cc.z, int(hash));
    uint old;
    InterlockedExchange(gridHead.slot(0u)[hash & (CollisionGridTable - 1u)], t, old);
    gridNext.slot(0u)[t] = old;
}

system collide_pairs
    after collide_grid_build
    when collideState[StRun] != 0u
    groups (min(collideState[StColliderCount], CollisionMaxColliders) + 63u) / 64u of 64
{
    uint t = _tid.x;
    uint n = min(collideState.slot(0u)[StColliderCount], CollisionMaxColliders);
    if (t >= n) return;
    collideGridPairs(t, n);
}

system collide_narrow
    after collide_pairs
    when collideState[StRun] != 0u && collideState[StCandidateCount] > 0u
    groups (min(collideState[StCandidateCount], CollisionMaxCandidates) + 63u) / 64u of 64
{
    groupshared uint totalHits;
    groupshared uint blockBase;
    groupshared uint hitRank[64];
    uint g = _gid.x;
    uint t = _tid.x;
    uint pairN = min(collideState.slot(0u)[StCandidateCount], CollisionMaxCandidates);
    if (g == 0u) totalHits = 0u;
    GroupMemoryBarrierWithGroupSync();
    bool hit = false;
    ContactRec c;
    if (t < pairN) {
        uint2 pr = candidatePairs.slot(0u)[t];
        ColliderRec a = collideLoad(pr.x);
        ColliderRec b = collideLoad(pr.y);
        if (a.e.id > b.e.id) {
            ColliderRec tmp = a;
            a = b;
            b = tmp;
        }
        ContactHit h = collideNarrow(a, b);
        if (h.hit) {
            hit = true;
            c.a = a.e;
            c.b = b.e;
            c.normal = h.normal;
            c.depth = h.depth;
        }
    }
    uint rank = 0u;
    if (hit) InterlockedAdd(totalHits, 1u, rank);
    hitRank[g] = rank;
    GroupMemoryBarrierWithGroupSync();
    if (g == 0u && totalHits > 0u) {
        uint base;
        InterlockedAdd(collideState.slot(0u)[StContactCount], totalHits, base);
        blockBase = base;
    }
    GroupMemoryBarrierWithGroupSync();
    if (hit) {
        uint slot = blockBase + hitRank[g];
        if (slot < CollisionMaxContacts) contactSortA.slot(0u)[slot] = c;
        else collideState.slot(0u)[StOverflow] = 1u;
    }
}

// ── Contact radix sort: five 8-bit passes over the 40-bit pair key ──────────
system collide_contact_hist0
    after collide_narrow
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups (min(collideState[StContactCount], CollisionMaxContacts) + 255u) / 256u of 256
{
    groupshared uint cbins0[256];
    uint lane = _gid.x, block = _wg.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    cbins0[lane] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint idx = block * 256u + lane;
    if (idx < rows) {
        uint d = collideContactDigit(contactSortA.slot(0u)[idx], 0u);
        uint prev;
        InterlockedAdd(cbins0[d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    radixCounts.slot(0u)[block * 256u + lane] = cbins0[lane];
}

system collide_contact_scan0
    after collide_contact_hist0
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups 1 of 256
{
    groupshared uint csums0[256];
    uint d = _gid.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    uint blocks = (rows + 255u) / 256u;
    uint total = 0u;
    for (uint b = 0u; b < blocks; b++) total += radixCounts.slot(0u)[b * 256u + d];
    csums0[d] = total;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1u; step < 256u; step <<= 1u) {
        uint add = d >= step ? csums0[d - step] : 0u;
        GroupMemoryBarrierWithGroupSync();
        csums0[d] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint base = csums0[d] - total;
    for (uint b = 0u; b < blocks; b++) {
        uint c = radixCounts.slot(0u)[b * 256u + d];
        radixCounts.slot(0u)[b * 256u + d] = base;
        base += c;
    }
}

system collide_contact_scatter0
    after collide_contact_scan0
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups (min(collideState[StContactCount], CollisionMaxContacts) + 255u) / 256u of 256
{
    groupshared uint cdigits0[256];
    groupshared uint cwarp0[2048];
    uint lane = _gid.x, block = _wg.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    uint idx = block * 256u + lane;
    bool inside = idx < rows;
    ContactRec rec = inside ? contactSortA.slot(0u)[idx] : (ContactRec)0;
    uint d = inside ? collideContactDigit(rec, 0u) : 256u;
    cdigits0[lane] = d;
    for (uint k = lane; k < 2048u; k += 256u) cwarp0[k] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint lanes = WaveGetLaneCount();
    uint warp = lane / lanes;
    if (inside) {
        uint prev;
        InterlockedAdd(cwarp0[warp * 256u + d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    if (!inside) return;
    uint rank = 0u;
    uint warpBase = warp * lanes;
    for (uint j = warpBase; j < lane; j++) if (cdigits0[j] == d) rank++;
    for (uint w = 0u; w < warp; w++) rank += cwarp0[w * 256u + d];
    uint to = radixCounts.slot(0u)[block * 256u + d] + rank;
    contactSortB.slot(0u)[to] = rec;
}

system collide_contact_hist1
    after collide_contact_scatter0
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups (min(collideState[StContactCount], CollisionMaxContacts) + 255u) / 256u of 256
{
    groupshared uint cbins1[256];
    uint lane = _gid.x, block = _wg.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    cbins1[lane] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint idx = block * 256u + lane;
    if (idx < rows) {
        uint d = collideContactDigit(contactSortB.slot(0u)[idx], 1u);
        uint prev;
        InterlockedAdd(cbins1[d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    radixCounts.slot(0u)[block * 256u + lane] = cbins1[lane];
}

system collide_contact_scan1
    after collide_contact_hist1
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups 1 of 256
{
    groupshared uint csums1[256];
    uint d = _gid.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    uint blocks = (rows + 255u) / 256u;
    uint total = 0u;
    for (uint b = 0u; b < blocks; b++) total += radixCounts.slot(0u)[b * 256u + d];
    csums1[d] = total;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1u; step < 256u; step <<= 1u) {
        uint add = d >= step ? csums1[d - step] : 0u;
        GroupMemoryBarrierWithGroupSync();
        csums1[d] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint base = csums1[d] - total;
    for (uint b = 0u; b < blocks; b++) {
        uint c = radixCounts.slot(0u)[b * 256u + d];
        radixCounts.slot(0u)[b * 256u + d] = base;
        base += c;
    }
}

system collide_contact_scatter1
    after collide_contact_scan1
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups (min(collideState[StContactCount], CollisionMaxContacts) + 255u) / 256u of 256
{
    groupshared uint cdigits1[256];
    groupshared uint cwarp1[2048];
    uint lane = _gid.x, block = _wg.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    uint idx = block * 256u + lane;
    bool inside = idx < rows;
    ContactRec rec = inside ? contactSortB.slot(0u)[idx] : (ContactRec)0;
    uint d = inside ? collideContactDigit(rec, 1u) : 256u;
    cdigits1[lane] = d;
    for (uint k = lane; k < 2048u; k += 256u) cwarp1[k] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint lanes = WaveGetLaneCount();
    uint warp = lane / lanes;
    if (inside) {
        uint prev;
        InterlockedAdd(cwarp1[warp * 256u + d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    if (!inside) return;
    uint rank = 0u;
    uint warpBase = warp * lanes;
    for (uint j = warpBase; j < lane; j++) if (cdigits1[j] == d) rank++;
    for (uint w = 0u; w < warp; w++) rank += cwarp1[w * 256u + d];
    uint to = radixCounts.slot(0u)[block * 256u + d] + rank;
    contactSortA.slot(0u)[to] = rec;
}

system collide_contact_hist2
    after collide_contact_scatter1
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups (min(collideState[StContactCount], CollisionMaxContacts) + 255u) / 256u of 256
{
    groupshared uint cbins2[256];
    uint lane = _gid.x, block = _wg.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    cbins2[lane] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint idx = block * 256u + lane;
    if (idx < rows) {
        uint d = collideContactDigit(contactSortA.slot(0u)[idx], 2u);
        uint prev;
        InterlockedAdd(cbins2[d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    radixCounts.slot(0u)[block * 256u + lane] = cbins2[lane];
}

system collide_contact_scan2
    after collide_contact_hist2
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups 1 of 256
{
    groupshared uint csums2[256];
    uint d = _gid.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    uint blocks = (rows + 255u) / 256u;
    uint total = 0u;
    for (uint b = 0u; b < blocks; b++) total += radixCounts.slot(0u)[b * 256u + d];
    csums2[d] = total;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1u; step < 256u; step <<= 1u) {
        uint add = d >= step ? csums2[d - step] : 0u;
        GroupMemoryBarrierWithGroupSync();
        csums2[d] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint base = csums2[d] - total;
    for (uint b = 0u; b < blocks; b++) {
        uint c = radixCounts.slot(0u)[b * 256u + d];
        radixCounts.slot(0u)[b * 256u + d] = base;
        base += c;
    }
}

system collide_contact_scatter2
    after collide_contact_scan2
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups (min(collideState[StContactCount], CollisionMaxContacts) + 255u) / 256u of 256
{
    groupshared uint cdigits2[256];
    groupshared uint cwarp2[2048];
    uint lane = _gid.x, block = _wg.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    uint idx = block * 256u + lane;
    bool inside = idx < rows;
    ContactRec rec = inside ? contactSortA.slot(0u)[idx] : (ContactRec)0;
    uint d = inside ? collideContactDigit(rec, 2u) : 256u;
    cdigits2[lane] = d;
    for (uint k = lane; k < 2048u; k += 256u) cwarp2[k] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint lanes = WaveGetLaneCount();
    uint warp = lane / lanes;
    if (inside) {
        uint prev;
        InterlockedAdd(cwarp2[warp * 256u + d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    if (!inside) return;
    uint rank = 0u;
    uint warpBase = warp * lanes;
    for (uint j = warpBase; j < lane; j++) if (cdigits2[j] == d) rank++;
    for (uint w = 0u; w < warp; w++) rank += cwarp2[w * 256u + d];
    uint to = radixCounts.slot(0u)[block * 256u + d] + rank;
    contactSortB.slot(0u)[to] = rec;
}

system collide_contact_hist3
    after collide_contact_scatter2
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups (min(collideState[StContactCount], CollisionMaxContacts) + 255u) / 256u of 256
{
    groupshared uint cbins3[256];
    uint lane = _gid.x, block = _wg.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    cbins3[lane] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint idx = block * 256u + lane;
    if (idx < rows) {
        uint d = collideContactDigit(contactSortB.slot(0u)[idx], 3u);
        uint prev;
        InterlockedAdd(cbins3[d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    radixCounts.slot(0u)[block * 256u + lane] = cbins3[lane];
}

system collide_contact_scan3
    after collide_contact_hist3
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups 1 of 256
{
    groupshared uint csums3[256];
    uint d = _gid.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    uint blocks = (rows + 255u) / 256u;
    uint total = 0u;
    for (uint b = 0u; b < blocks; b++) total += radixCounts.slot(0u)[b * 256u + d];
    csums3[d] = total;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1u; step < 256u; step <<= 1u) {
        uint add = d >= step ? csums3[d - step] : 0u;
        GroupMemoryBarrierWithGroupSync();
        csums3[d] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint base = csums3[d] - total;
    for (uint b = 0u; b < blocks; b++) {
        uint c = radixCounts.slot(0u)[b * 256u + d];
        radixCounts.slot(0u)[b * 256u + d] = base;
        base += c;
    }
}

system collide_contact_scatter3
    after collide_contact_scan3
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups (min(collideState[StContactCount], CollisionMaxContacts) + 255u) / 256u of 256
{
    groupshared uint cdigits3[256];
    groupshared uint cwarp3[2048];
    uint lane = _gid.x, block = _wg.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    uint idx = block * 256u + lane;
    bool inside = idx < rows;
    ContactRec rec = inside ? contactSortB.slot(0u)[idx] : (ContactRec)0;
    uint d = inside ? collideContactDigit(rec, 3u) : 256u;
    cdigits3[lane] = d;
    for (uint k = lane; k < 2048u; k += 256u) cwarp3[k] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint lanes = WaveGetLaneCount();
    uint warp = lane / lanes;
    if (inside) {
        uint prev;
        InterlockedAdd(cwarp3[warp * 256u + d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    if (!inside) return;
    uint rank = 0u;
    uint warpBase = warp * lanes;
    for (uint j = warpBase; j < lane; j++) if (cdigits3[j] == d) rank++;
    for (uint w = 0u; w < warp; w++) rank += cwarp3[w * 256u + d];
    uint to = radixCounts.slot(0u)[block * 256u + d] + rank;
    contactSortA.slot(0u)[to] = rec;
}

system collide_contact_hist4
    after collide_contact_scatter3
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups (min(collideState[StContactCount], CollisionMaxContacts) + 255u) / 256u of 256
{
    groupshared uint cbins4[256];
    uint lane = _gid.x, block = _wg.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    cbins4[lane] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint idx = block * 256u + lane;
    if (idx < rows) {
        uint d = collideContactDigit(contactSortA.slot(0u)[idx], 4u);
        uint prev;
        InterlockedAdd(cbins4[d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    radixCounts.slot(0u)[block * 256u + lane] = cbins4[lane];
}

system collide_contact_scan4
    after collide_contact_hist4
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups 1 of 256
{
    groupshared uint csums4[256];
    uint d = _gid.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    uint blocks = (rows + 255u) / 256u;
    uint total = 0u;
    for (uint b = 0u; b < blocks; b++) total += radixCounts.slot(0u)[b * 256u + d];
    csums4[d] = total;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1u; step < 256u; step <<= 1u) {
        uint add = d >= step ? csums4[d - step] : 0u;
        GroupMemoryBarrierWithGroupSync();
        csums4[d] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint base = csums4[d] - total;
    for (uint b = 0u; b < blocks; b++) {
        uint c = radixCounts.slot(0u)[b * 256u + d];
        radixCounts.slot(0u)[b * 256u + d] = base;
        base += c;
    }
}

system collide_contact_scatter4
    after collide_contact_scan4
    when collideState[StRun] != 0u && collideState[StContactCount] > 0u
    groups (min(collideState[StContactCount], CollisionMaxContacts) + 255u) / 256u of 256
{
    groupshared uint cdigits4[256];
    groupshared uint cwarp4[2048];
    uint lane = _gid.x, block = _wg.x;
    uint rows = min(collideState.slot(0u)[StContactCount], CollisionMaxContacts);
    uint idx = block * 256u + lane;
    bool inside = idx < rows;
    ContactRec rec = inside ? contactSortA.slot(0u)[idx] : (ContactRec)0;
    uint d = inside ? collideContactDigit(rec, 4u) : 256u;
    cdigits4[lane] = d;
    for (uint k = lane; k < 2048u; k += 256u) cwarp4[k] = 0u;
    GroupMemoryBarrierWithGroupSync();
    uint lanes = WaveGetLaneCount();
    uint warp = lane / lanes;
    if (inside) {
        uint prev;
        InterlockedAdd(cwarp4[warp * 256u + d], 1u, prev);
    }
    GroupMemoryBarrierWithGroupSync();
    if (!inside) return;
    uint rank = 0u;
    uint warpBase = warp * lanes;
    for (uint j = warpBase; j < lane; j++) if (cdigits4[j] == d) rank++;
    for (uint w = 0u; w < warp; w++) rank += cwarp4[w * 256u + d];
    uint to = radixCounts.slot(0u)[block * 256u + d] + rank;
    contactSortB.slot(0u)[to] = rec;
}

// ── Events: compare this frame's contacts with the previous frame's ──────────
system collide_emit_prepare
    after collide_contact_scatter4
    once
{
    uint* st = collideState.slot(0u);
    bool changed = st[StChanged] != 0u;
    uint cur = min(st[StContactCount], CollisionMaxContacts);
    uint prev = min(st[StContactPrevCount], CollisionMaxContacts);
    st[StEmitCount] = changed ? cur : prev;
    st[StEndCount] = changed ? prev : 0u;
}

system collide_emit_pairs
    after collide_emit_prepare
    each i < collideState[StEmitCount]
{
    bool changed = collideState.slot(0u)[StChanged] != 0u;
    if (changed) {
        ContactRec c = contactSortB.slot(0u)[i];
        if (collidePrevHas(c)) {
            emit CollisionStayed(a: c.a, b: c.b, normal: c.normal, depth: c.depth);
        } else {
            emit CollisionStarted(a: c.a, b: c.b, normal: c.normal, depth: c.depth);
        }
    } else {
        ContactRec c = contactPrev.slot(0u)[i];
        emit CollisionStayed(a: c.a, b: c.b, normal: c.normal, depth: c.depth);
    }
}

system collide_emit_ended
    after collide_emit_prepare
    each i < collideState[StEndCount]
{
    ContactRec c = contactPrev.slot(0u)[i];
    if (!collideCurHas(c)) {
        emit CollisionEnded(a: c.a, b: c.b, normal: float3(0.0, 0.0, 0.0), depth: 0.0);
    }
}

system collide_copy_contacts
    after collide_emit_pairs, collide_emit_ended
    when collideState[StChanged] != 0u
    each i < min(collideState[StContactCount], CollisionMaxContacts)
{
    contactPrev.slot(0u)[i] = contactSortB.slot(0u)[i];
}

system collide_commit
    after collide_copy_contacts
    when collideState[StChanged] != 0u
    once
{
    uint* st = collideState.slot(0u);
    st[StContactPrevCount] = min(st[StContactCount], CollisionMaxContacts);
    st[StColPrevCount] = st[StColliderCount];
    st[StColPrevHashA] = st[StHashA];
    st[StColPrevHashB] = st[StHashB];
}
