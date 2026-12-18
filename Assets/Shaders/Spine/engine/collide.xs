module engine.collide;

// Collision detection on the Spine (Docs/xslang/spine.md §9.4m). An entity takes part by wearing a Position and one
// shape component: Circle(radius) or Box2D(half) in 2D (z ignored, shapes live in the z = 0 plane), Sphere(radius) or
// Box3D(half) in 3D (an axis-aligned box, half extents). 2D shapes only meet 2D shapes and 3D only 3D. If an entity
// wears more than one shape, the first in the order Circle, Box2D, Sphere, Box3D is the one used. An optional
// CollisionLayer(layer, mask) filters pairs: two colliders collide when (a.layer & b.mask) != 0 and
// (b.layer & a.mask) != 0; without the component a collider has layer 1 and mask 0xFFFFFFFF.
//
// Each frame, before the stack's own consumers run:
// - Gather: one query a shape writes its colliders end to end (dispatch order), and folds a fingerprint (count, two
//   summed record hashes) and the largest half extent with wave reductions. Same fingerprint as last frame: the broad
//   and narrow phases are skipped and last frame's contacts raise CollisionStayed again.
// - Broad phase: a uniform grid (cell = twice the largest half extent) counting-sorted into a cell table (the next
//   power of two at or above the colliders, 256 to 2^17). A table slot keeps 16 x 16 (2D) or 8 x 8 x 4 (3D)
//   neighbouring cells together and hashes the tiles, so colliders sorted by slot sit near their neighbours in memory.
//   Each collider probes half of its 3 x 3 (2D) or 3 x 3 x 3 (3D) cells and tests AABBs, so every pair is a
//   candidate once.
// - Narrow phase: each candidate is tested exactly and becomes a contact (normal, depth). Contacts are sorted by
//   (a.id, b.id) with a five-pass 8-bit radix sort (entity ids are below 2^20) and compared with last frame's.
//
// Events, each stream in ascending (a.id, b.id) order: CollisionStarted for a pair new this frame, CollisionStayed for
// a pair that was in contact last frame too, CollisionEnded for a pair in contact last frame and no longer (normal
// and depth zero). a is always the lower id; normal is the unit vector from a to b, depth the penetration depth.
// Pairs are matched by handle (id and revision), so a despawn ends its contacts with the old handles, and a recycled
// id starts fresh. A stream holds 16384 rows a frame; more raises the world's events cap error when it is consumed.
// Past CollisionMaxColliders, CollisionMaxCandidates or CollisionMaxContacts the rest is dropped, an IDE build's
// assert trips and collisionOverflowed() turns true.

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

/// Whether the latest collision step overflowed a capacity (colliders, candidates or contacts). Call from a system.
public bool collisionOverflowed() {
    return collideState.slot(0u)[StOverflowSeen] != 0u;
}

// ── Internal state, records and buffers ─────────────────────────────────────
// Words 0 .. StResetWords - 1 are cleared as each frame starts; the rest carry over.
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
const uint StShapeCount0 = 12u;
const uint StTableSize = 16u;
const uint StResetWords = 17u;
const uint StColPrevCount = 20u;
const uint StColPrevHashA = 21u;
const uint StColPrevHashB = 22u;
const uint StContactPrevCount = 23u;
const uint StOverflowSeen = 24u;
const uint CollisionGridTable = 131072u;
const uint CollisionGridBlocks = 512u;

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
// A collider is three rows: (id, revision, layer, mask), (centre, radius) and (half extents, kind as bits). As gathered
// (dispatch order), with its cell (xyz) and table slot (w) and its rank among the colliders in that slot:
pool Buffer gatherIds[1] { type: uint4, rows: CollisionMaxColliders };
pool Buffer gatherCenter[1] { type: float4, rows: CollisionMaxColliders };
pool Buffer gatherHalf[1] { type: float4, rows: CollisionMaxColliders };
pool Buffer gatherCell[1] { type: int4, rows: CollisionMaxColliders };
pool Buffer gatherRank[1] { type: uint, rows: CollisionMaxColliders };
// Colliders sorted by table slot: what the pair and narrow phases read.
pool Buffer colliderIds[1] { type: uint4, rows: CollisionMaxColliders };
pool Buffer colliderCenter[1] { type: float4, rows: CollisionMaxColliders };
pool Buffer colliderHalf[1] { type: float4, rows: CollisionMaxColliders };
pool Buffer colliderCells[1] { type: int4, rows: CollisionMaxColliders };
// The cell table: colliders a slot, each slot's first sorted row within its 256-slot block, each block's first row.
pool Buffer gridCount[1] { type: uint, rows: CollisionGridTable };
pool Buffer gridStart[1] { type: uint, rows: CollisionGridTable };
pool Buffer gridBlocks[1] { type: uint, rows: CollisionGridBlocks };
pool Buffer candidatePairs[1] { type: uint2, rows: CollisionMaxCandidates };
pool Buffer contactSortA[1] { type: ContactRec, rows: CollisionMaxContacts };
pool Buffer contactSortB[1] { type: ContactRec, rows: CollisionMaxContacts };
pool Buffer contactPrev[1] { type: ContactRec, rows: CollisionMaxContacts };
pool Buffer radixCounts[1] { type: uint, rows: CollisionMaxContacts };

// ── Helpers ─────────────────────────────────────────────────────────────────
ColliderRec collideLoad(uint i) {
    ColliderRec c;
    uint4 ids = colliderIds.slot(0u)[i];
    float4 ce = colliderCenter.slot(0u)[i];
    float4 hf = colliderHalf.slot(0u)[i];
    c.e.id = ids.x;
    c.e.gen = ids.y;
    c.layer = ids.z;
    c.mask = ids.w;
    c.center = ce.xyz;
    c.radius = ce.w;
    c.half = hf.xyz;
    c.kind = asuint(hf.w);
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

uint collideCellHash(int3 c) {
    uint h = asuint(c.x) * 73856093u ^ asuint(c.y) * 19349663u ^ asuint(c.z) * 83492791u;
    h ^= h >> 16u;
    h *= 0x7feb352du;
    h ^= h >> 15u;
    h *= 0x846ca68bu;
    h ^= h >> 16u;
    return h;
}

// A cell's table slot: its place in its tile (16 x 16 cells in 2D, 8 x 8 x 4 in 3D) in the low 8 bits, the tile's hash
// above. Neighbouring cells land in neighbouring slots; cells sharing a slot are told apart by their coordinates.
uint collideSlot(int3 cc, bool dim3, uint tableMask) {
    uint local;
    uint tile;
    if (!dim3) {
        local = uint(cc.x & 15) | (uint(cc.y & 15) << 4u);
        tile = collideCellHash(int3(cc.x >> 4, cc.y >> 4, 0));
    } else {
        local = uint(cc.x & 7) | (uint(cc.y & 7) << 3u) | (uint(cc.z & 3) << 6u);
        tile = collideCellHash(int3(cc.x >> 3, cc.y >> 3, cc.z >> 2)) ^ 0x5BD1E995u;
    }
    return ((tile << 8u) | local) & tableMask;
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


// One query's collider: written at its shape's base (the colliders of the shapes gathered before it) plus its
// dispatch row, and folded into the frame's count, fingerprint and largest half extent one wave at a time.
void collideGather(Entity e, uint kind, float3 center, float3 half, float radius, uint shape, uint tid) {
    ColliderRec c;
    c.e = e;
    c.kind = kind;
    c.layer = 1u;
    c.mask = 0xFFFFFFFFu;
    if (has<CollisionLayer>(e)) {
        CollisionLayer f = get<CollisionLayer>(e);
        c.layer = f.layer;
        c.mask = f.mask;
    }
    c.center = center;
    c.half = half;
    c.radius = radius;
    uint* st = collideState.slot(0u);
    uint hashA = WaveActiveSum(collideRecHashA(c));
    uint hashB = WaveActiveSum(collideRecHashB(c));
    uint maxHalf = WaveActiveMax(asuint(max(max(half.x, half.y), half.z)));
    uint rows = WaveActiveMax(tid + 1u);
    if (WaveIsFirstLane()) {
        InterlockedMax(st[StShapeCount0 + shape], rows);
        InterlockedAdd(st[StHashA], hashA);
        InterlockedAdd(st[StHashB], hashB);
        InterlockedMax(st[StMaxHalf], maxHalf);
    }
    uint base = 0u;
    for (uint s = 0u; s < shape; s++) base += st[StShapeCount0 + s];
    uint slot = base + tid;
    if (slot >= CollisionMaxColliders) return;
    gatherIds.slot(0u)[slot] = uint4(e.id, e.gen, c.layer, c.mask);
    gatherCenter.slot(0u)[slot] = float4(center, radius);
    gatherHalf.slot(0u)[slot] = float4(half, asfloat(kind));
}

// Sorted collider s against the colliders in half of its neighbouring cells (and the later ones in its own cell):
// every pair whose AABBs touch and whose layers accept each other becomes a candidate once.
void collideGridPairs(uint s) {
    uint* st = collideState.slot(0u);
    ColliderRec a = collideLoad(s);
    int4 ac = colliderCells.slot(0u)[s];
    bool dim3 = a.kind >= 2u;
    uint tableMask = st[StTableSize] - 1u;
    uint cells = dim3 ? 14u : 5u;
    for (uint k = 0u; k < cells; k++) {
        int3 off = collideCellOffset(k, dim3);
        int3 cc = int3(ac.x + off.x, ac.y + off.y, ac.z + off.z);
        uint slot = collideSlot(cc, dim3, tableMask);
        uint begin = gridStart.slot(0u)[slot] + gridBlocks.slot(0u)[slot >> 8u];
        uint end = begin + gridCount.slot(0u)[slot];
        if (k == 0u) begin = s + 1u;
        for (uint j = begin; j < end; j++) {
            int4 jc = colliderCells.slot(0u)[j];
            if (jc.x != cc.x || jc.y != cc.y || jc.z != cc.z) continue;
            ColliderRec b = collideLoad(j);
            if ((a.kind < 2u) != (b.kind < 2u) || (a.layer & b.mask) == 0u || (b.layer & a.mask) == 0u) continue;
            float3 d = abs(a.center - b.center);
            if (d.x > a.half.x + b.half.x || d.y > a.half.y + b.half.y || d.z > a.half.z + b.half.z) continue;
            uint idx;
            InterlockedAdd(st[StCandidateCount], 1u, idx);
            if (idx < CollisionMaxCandidates) candidatePairs.slot(0u)[idx] = uint2(s, j);
            else st[StOverflow] = 1u;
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

// ── Frame start, gather and fingerprint ─────────────────────────────────────
system collide_begin once
{
    uint* st = collideState.slot(0u);
    for (uint i = 0u; i < StResetWords; i++) st[i] = 0u;
}

system collide_gather_circle
    after collide_begin
    each entity e (in Position p, in Circle c)
{
    float r = max(c.radius, 0.0);
    collideGather(e, KindCircle, float3(p.at.x, p.at.y, 0.0), float3(r, r, 0.0), r, 0u, _tid.x);
}

system collide_gather_box2d
    after collide_gather_circle
    each entity e (in Position p, in Box2D b)
    without Circle
{
    float2 h = abs(b.half);
    collideGather(e, KindBox2D, float3(p.at.x, p.at.y, 0.0), float3(h.x, h.y, 0.0), 0.0, 1u, _tid.x);
}

system collide_gather_sphere
    after collide_gather_box2d
    each entity e (in Position p, in Sphere s)
    without Circle, Box2D
{
    float r = max(s.radius, 0.0);
    collideGather(e, KindSphere, p.at, float3(r, r, r), r, 2u, _tid.x);
}

system collide_gather_box3d
    after collide_gather_sphere
    each entity e (in Position p, in Box3D b)
    without Circle, Box2D, Sphere
{
    float3 h = abs(b.half);
    collideGather(e, KindBox3D, p.at, h, 0.0, 3u, _tid.x);
}

// The fingerprint against last frame's: run the broad and narrow phases only when something changed.
system collide_decide
    after collide_gather_box3d
    once
{
    uint* st = collideState.slot(0u);
    uint total = 0u;
    for (uint s = 0u; s < 4u; s++) total += st[StShapeCount0 + s];
    uint n = min(total, CollisionMaxColliders);
    if (total > CollisionMaxColliders) st[StOverflow] = 1u;
    st[StColliderCount] = n;
    bool changed = n != st[StColPrevCount] || st[StHashA] != st[StColPrevHashA]
        || st[StHashB] != st[StColPrevHashB] || st[StOverflow] != 0u;
    st[StChanged] = changed ? 1u : 0u;
    st[StRun] = changed && n >= 2u ? 1u : 0u;
    float maxHalf = asfloat(st[StMaxHalf]);
    st[StCellSize] = asuint(max(maxHalf * 2.0 * 1.0005 + 0.0001, 0.0001));
    uint table = 256u;
    while (table < n && table < CollisionGridTable) table <<= 1u;
    st[StTableSize] = table;
}

// ── Broad phase: a uniform grid counting-sorted into the cell table ──────────
system collide_grid_clear
    after collide_decide
    when collideState[StRun] != 0u
    groups collideState[StTableSize] / 256u of 256
{
    gridCount.slot(0u)[_tid.x] = 0u;
}

system collide_grid_count
    after collide_grid_clear
    when collideState[StRun] != 0u
    groups (collideState[StColliderCount] + 255u) / 256u of 256
{
    uint t = _tid.x;
    uint* st = collideState.slot(0u);
    if (t >= st[StColliderCount]) return;
    float3 c = gatherCenter.slot(0u)[t].xyz;
    bool dim3 = asuint(gatherHalf.slot(0u)[t].w) >= 2u;
    float cell = asfloat(st[StCellSize]);
    int3 cc = int3(floor(c / cell));
    uint slot = collideSlot(cc, dim3, st[StTableSize] - 1u);
    uint rank;
    InterlockedAdd(gridCount.slot(0u)[slot], 1u, rank);
    gatherCell.slot(0u)[t] = int4(cc, int(slot));
    gatherRank.slot(0u)[t] = rank;
}

// Each 256-slot block's exclusive prefix of the counts, and the block's total.
system collide_grid_scan
    after collide_grid_count
    when collideState[StRun] != 0u
    groups collideState[StTableSize] / 256u of 256
{
    groupshared uint gridWaves[256];
    uint g = _gid.x;
    uint t = _tid.x;
    uint v = gridCount.slot(0u)[t];
    uint lanes = WaveGetLaneCount();
    uint wave = g / lanes;
    uint before = WavePrefixSum(v);
    uint sum = WaveActiveSum(v);
    if (WaveIsFirstLane()) gridWaves[wave] = sum;
    GroupMemoryBarrierWithGroupSync();
    if (g == 0u) {
        uint run = 0u;
        for (uint w = 0u; w < 256u / lanes; w++) {
            uint c = gridWaves[w];
            gridWaves[w] = run;
            run += c;
        }
        gridBlocks.slot(0u)[_wg.x] = run;
    }
    GroupMemoryBarrierWithGroupSync();
    gridStart.slot(0u)[t] = gridWaves[wave] + before;
}

// The blocks' totals (at most 512, up to four a thread) turned into each block's first sorted row.
system collide_grid_blocks
    after collide_grid_scan
    when collideState[StRun] != 0u
    groups 1 of 256
{
    groupshared uint blockSums[256];
    uint g = _gid.x;
    uint blocks = collideState.slot(0u)[StTableSize] / 256u;
    uint v[4];
    uint local = 0u;
    for (uint i = 0u; i < 4u; i++) {
        uint b = g * 4u + i;
        v[i] = b < blocks ? gridBlocks.slot(0u)[b] : 0u;
        local += v[i];
    }
    blockSums[g] = local;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1u; step < 256u; step <<= 1u) {
        uint add = g >= step ? blockSums[g - step] : 0u;
        GroupMemoryBarrierWithGroupSync();
        blockSums[g] += add;
        GroupMemoryBarrierWithGroupSync();
    }
    uint base = blockSums[g] - local;
    for (uint i = 0u; i < 4u; i++) {
        uint b = g * 4u + i;
        if (b < blocks) gridBlocks.slot(0u)[b] = base;
        base += v[i];
    }
}

system collide_grid_scatter
    after collide_grid_blocks
    when collideState[StRun] != 0u
    groups (collideState[StColliderCount] + 255u) / 256u of 256
{
    uint t = _tid.x;
    if (t >= collideState.slot(0u)[StColliderCount]) return;
    int4 cell = gatherCell.slot(0u)[t];
    uint slot = uint(cell.w);
    uint to = gridStart.slot(0u)[slot] + gridBlocks.slot(0u)[slot >> 8u] + gatherRank.slot(0u)[t];
    colliderIds.slot(0u)[to] = gatherIds.slot(0u)[t];
    colliderCenter.slot(0u)[to] = gatherCenter.slot(0u)[t];
    colliderHalf.slot(0u)[to] = gatherHalf.slot(0u)[t];
    colliderCells.slot(0u)[to] = cell;
}

system collide_pairs
    after collide_grid_scatter
    when collideState[StRun] != 0u
    groups (collideState[StColliderCount] + 63u) / 64u of 64
{
    uint t = _tid.x;
    if (t >= collideState.slot(0u)[StColliderCount]) return;
    collideGridPairs(t);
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
    st[StOverflowSeen] = st[StOverflow];
    assert(st[StOverflow] == 0u);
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
