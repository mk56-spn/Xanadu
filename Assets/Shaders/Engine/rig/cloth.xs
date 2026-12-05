// Cloth (RigCloth): a grid of points hanging from bones, simulated here. Each cloth's points live in `clothState`
// from frame to frame; every frame `flutter` (a workgroup a cloth) takes the fixed steps the host's clock spent and
// draws the cloth between its last two steps. Its threads share the points out; links and triangles come in colours
// that share no point (RigClothShape), so a colour is solved all at once, a barrier between colours. Pinned points ride their bones; free points
// fall and are held to their neighbours by links (down at full length, across and diagonally only against bunching,
// every second point against folding by the stiffness); triangles may not fold through; the two side edges meet the
// leg capsules (remembering which side of each leg they were on) and every row's edges enclose the legs it crosses;
// tethered points stay within reach of their spot on a bone.
import xanadu;

/// One cloth drawn this frame: its points (`clothState` from `firstPoint`, a grid `columns` by `rows`, row by row from
/// the top), its rest points and links and triangles (kept while its shape holds), and this frame's pins, tethers and
/// leg capsules. `firstSide` is where its side memory sits, cleared when `clearSides` is set.
struct ClothRun
{
    uint firstPoint, columns, rows, instance;
    uint firstRest, firstLink, links, firstTriangle;
    uint triangles, firstPin, pins, firstTether;
    uint tethers, firstCapsule, capsules, firstSide;
    uint steps, settle, clearSides, firstColour;
    float2 gravity;
    float damping, bend;
    float blend, step;
    /// How many colours its links and triangles come in: `clothColours` from `firstColour` holds where each link
    /// colour starts and one past the last, then the same for the triangles.
    uint linkColours, triangleColours;
};

/// A point at rest (rig space) and whether it is pinned.
struct ClothRest
{
    float2 at;
    uint pinned;
    uint pad;
};

/// A rest distance between two points and how hard it is held: negative for a bend link, scaled by the stiffness.
/// A slack link only pulls back once stretched past FLARE times its rest.
struct ClothLink
{
    uint a, b;
    float rest, strength;
    uint slack, pad0, pad1, pad2;
};

/// A triangle of the grid, and the least area it may shrink to.
struct ClothTriangle
{
    uint a, b, c;
    float least;
};

/// A point held to a spot on a bone: pinned there, or tethered within `radius` of it.
struct ClothHold
{
    uint point;
    int bone;
    float2 offset;
    float radius;
    float pad0, pad1, pad2;
};

/// A leg: bone `bone` from its joint to its first child's, `radius` thick.
struct ClothCapsule
{
    int bone;
    float radius;
    float pad0, pad1;
};

struct ClothPoint
{
    float2 now;
    float2 previous;
    float2 before;
    float2 drawn;
};

inbox ClothRun clothRuns;
inbox ClothRest clothRests;
inbox ClothLink clothLinks;
inbox ClothTriangle clothTriangles;
inbox ClothHold clothPins;
inbox ClothHold clothTethers;
inbox ClothCapsule clothCapsules;
inbox uint clothColours;
outbox ClothPoint clothState[];
/// Per edge point and capsule: -1 or 1 for the side of the leg it was last clear on, 0 if never.
list int clothSides[];

[Default(0)] uniform int clothCount;

const uint CLOTH_ITERATIONS = 16;
/// The threads one cloth's workgroup shares its points out over.
const uint CLOTH_THREADS = 64;
const uint CLOTH_SETTLE_STEPS = 180;
/// How far a link across may stretch before it pulls back, and the share of a leg's speed along it a touching point
/// loses per pass (RigClothSimulation).
const float FLARE = 1.8;
const float FRICTION = 0.2;

float2 clothBone(ClothRun r, int bone, float2 offset)
{
    return boneWorld[instances[r.instance].firstJoint + bone].apply(offset);
}

bool pinnedAt(ClothRun r, uint i) { return clothRests[r.firstRest + i].pinned != 0; }

float2 nowAt(ClothRun r, uint i) { return clothState[r.firstPoint + i].now; }

void setNow(ClothRun r, uint i, float2 p) { clothState[r.firstPoint + i].now = p; }

void capsuleOf(ClothRun r, uint k, out float2 from, out float2 to, out float radius)
{
    ClothCapsule cap = clothCapsules[r.firstCapsule + k];
    uint first = instances[r.instance].firstJoint;
    from = boneWorld[first + cap.bone].at;
    int child = bones[first + cap.bone].child;
    to = child >= 0 ? boneWorld[first + child].at : from;
    radius = cap.radius;
}

uint edgeCount(ClothRun r) { return r.rows * 2; }
uint edgeAt(ClothRun r, uint e) { return (e / 2) * r.columns + (e % 2 == 0 ? 0 : r.columns - 1); }
uint oppositeOf(ClothRun r, uint e) { return (e / 2) * r.columns + (e % 2 == 0 ? r.columns - 1 : 0); }

float cross2(float2 a, float2 b) { return a.x * b.y - a.y * b.x; }

/// Puts the point on the leg's surface, drops the speed heading in, and brakes the speed along the leg.
void resolve(ClothRun r, uint i, float2 target, float2 outward)
{
    ClothPoint p = clothState[r.firstPoint + i];
    float2 velocity = p.now - p.previous;
    float inward = dot(velocity, outward);
    if (inward < 0.0)
        velocity -= outward * inward;
    float2 normal = outward * dot(velocity, outward);
    velocity = normal + (velocity - normal) * (1.0 - FRICTION);
    p.now = target;
    p.previous = target - velocity;
    clothState[r.firstPoint + i] = p;
}

/// Where the line from `from` along `axis` runs inside the capsule; false when it misses.
bool crossing(float2 from, float2 axis, float2 capFrom, float2 capTo, float radius, out float least, out float most)
{
    least = 3.0e38;
    most = -3.0e38;
    for (uint k = 0; k < 2; k++)
    {
        float2 offset = from - (k == 0 ? capFrom : capTo);
        float b = dot(offset, axis);
        float c = dot(offset, offset) - radius * radius;
        float disc = b * b - c;
        if (disc < 0.0)
            continue;
        float root = sqrt(disc);
        least = min(least, -b - root);
        most = max(most, -b + root);
    }
    float2 along = capTo - capFrom;
    float size = length(along);
    if (size > 1e-4)
    {
        float2 core = along / size, normal = float2(-core.y, core.x), offset = from - capFrom;
        float lo = -3.0e38, hi = 3.0e38;
        bool inside = true;
        float starts[2] = { dot(offset, core), dot(offset, normal) };
        float rates[2] = { dot(axis, core), dot(axis, normal) };
        float mins[2] = { 0.0, -radius };
        float maxs[2] = { size, radius };
        for (uint k = 0; k < 2 && inside; k++)
        {
            if (abs(rates[k]) < 1e-6)
            {
                inside = starts[k] >= mins[k] && starts[k] <= maxs[k];
                continue;
            }
            float a = (mins[k] - starts[k]) / rates[k], b = (maxs[k] - starts[k]) / rates[k];
            lo = max(lo, min(a, b));
            hi = min(hi, max(a, b));
            inside = lo <= hi;
        }
        if (inside)
        {
            least = min(least, lo);
            most = max(most, hi);
        }
    }
    return least <= most;
}

/// Row `row`'s two edge points enclose each leg the row's line crosses: on the simulated points, or on the drawn ones.
void contain(ClothRun r, uint row, bool simulated)
{
    uint e = row * 2;
    {
        uint left = edgeAt(r, e), right = edgeAt(r, e + 1);
        ClothPoint pl = clothState[r.firstPoint + left], pr = clothState[r.firstPoint + right];
        float2 from = simulated ? pl.now : pl.drawn;
        float2 across = (simulated ? pr.now : pr.drawn) - from;
        float width = length(across);
        if (width <= 1e-4)
            return;
        float2 axis = across / width;
        float least = 3.0e38, most = -3.0e38;
        for (uint k = 0; k < r.capsules; k++)
        {
            float2 cf, ct;
            float radius, lo, hi;
            capsuleOf(r, k, cf, ct, radius);
            if (!crossing(from, axis, cf, ct, radius, lo, hi))
                continue;
            least = min(least, lo);
            most = max(most, hi);
        }
        if (least == 3.0e38)
            return;
        if (least < 0.0 && !pinnedAt(r, left))
        {
            if (simulated)
                resolve(r, left, from + axis * least, -axis);
            else
                clothState[r.firstPoint + left].drawn = from + axis * least;
        }
        if (most > width && !pinnedAt(r, right))
        {
            if (simulated)
                resolve(r, right, from + axis * most, axis);
            else
                clothState[r.firstPoint + right].drawn = from + axis * most;
        }
    }
}

float2 outwardOf(ClothRun r, float2 offset, uint i, uint opposite)
{
    float distance = length(offset);
    if (distance > 1e-4)
        return offset / distance;
    float2 away = nowAt(r, i) - nowAt(r, opposite);
    return dot(away, away) > 1e-4 ? normalize(away) : float2(-1.0, 0.0);
}

/// One edge point against one leg: kept on the side of it it was last clear on, so a kick lifts the hem rather than
/// going through the side.
void collideEdge(ClothRun r, float2 capFrom, float2 capTo, float radius, uint key, uint i, uint opposite)
{
    float2 point = nowAt(r, i);
    float2 along = capTo - capFrom;
    float size = length(along);
    if (size > 1e-4)
    {
        float2 axis = along / size, normal = float2(-axis.y, axis.x);
        float t = dot(point - capFrom, axis), side = dot(point - capFrom, normal);
        if (t >= 0.0 && t <= size)
        {
            int now = side < 0.0 ? -1 : 1;
            bool clear = abs(side) >= radius;
            int remembered = clothSides[r.firstSide + key];
            if (remembered == 0)
            {
                if (clear)
                    remembered = now;
                else
                {
                    float away = dot(point - nowAt(r, opposite), normal);
                    remembered = abs(away) > 1e-4 ? (away < 0.0 ? -1 : 1) : now;
                }
                clothSides[r.firstSide + key] = remembered;
            }
            if (clear && (now == remembered || abs(side) > size))
            {
                clothSides[r.firstSide + key] = now;
                return;
            }
            float2 outward = normal * float(remembered);
            resolve(r, i, capFrom + axis * t + outward * radius, outward);
            return;
        }
        // Past either end the leg is a round cap, and the edge may slip round it, so the side is learnt afresh.
        float2 end = t < 0.0 ? capFrom : capTo;
        if (distance(point, end) >= radius)
        {
            clothSides[r.firstSide + key] = side < 0.0 ? -1 : 1;
            return;
        }
        float2 outward = outwardOf(r, point - end, i, opposite);
        resolve(r, i, end + outward * radius, outward);
        return;
    }
    if (distance(point, capFrom) >= radius)
        return;
    float2 outward = outwardOf(r, point - capFrom, i, opposite);
    resolve(r, i, capFrom + outward * radius, outward);
}

void relax(ClothRun r, ClothLink link)
{
    bool fixedA = pinnedAt(r, link.a), fixedB = pinnedAt(r, link.b);
    if (fixedA && fixedB)
        return;
    float2 a = nowAt(r, link.a), b = nowAt(r, link.b);
    float2 along = b - a;
    float size = length(along);
    if (size <= 1e-4)
        return;
    if (link.slack != 0 && size >= link.rest && size <= link.rest * FLARE)
        return;
    float rest = link.slack != 0 && size > link.rest ? link.rest * FLARE : link.rest;
    float strength = link.strength < 0.0 ? -link.strength * r.bend : link.strength;
    float2 correction = along * ((size - rest) / size * strength);
    if (fixedA)
        setNow(r, link.b, b - correction);
    else if (fixedB)
        setNow(r, link.a, a + correction);
    else
    {
        setNow(r, link.a, a + correction * 0.5);
        setNow(r, link.b, b - correction * 0.5);
    }
}

/// Triangle `t` keeps its winding and at least its least area, its corners pushed apart the way that grows it fastest.
void unfold(ClothRun r, uint t)
{
    {
        ClothTriangle tri = clothTriangles[r.firstTriangle + t];
        float2 a = nowAt(r, tri.a), b = nowAt(r, tri.b), c = nowAt(r, tri.c);
        float shortfall = tri.least - 0.5 * cross2(b - a, c - a);
        if (shortfall <= 0.0)
            return;
        float2 ab = b - a, ac = c - a;
        float2 growB = float2(ac.y, -ac.x) * 0.5, growC = float2(-ab.y, ab.x) * 0.5;
        float2 growA = -(growB + growC);
        float wa = pinnedAt(r, tri.a) ? 0.0 : 1.0, wb = pinnedAt(r, tri.b) ? 0.0 : 1.0, wc = pinnedAt(r, tri.c) ? 0.0 : 1.0;
        float sum = wa * dot(growA, growA) + wb * dot(growB, growB) + wc * dot(growC, growC);
        if (sum <= 1e-8)
            return;
        float s = shortfall / sum;
        setNow(r, tri.a, a + growA * (wa * s));
        setNow(r, tri.b, b + growB * (wb * s));
        setNow(r, tri.c, c + growC * (wc * s));
    }
}

/// Tethered point `t` that strayed past its reach goes back to its edge, keeping the speed that runs along it.
void tether(ClothRun r, uint t)
{
    {
        ClothHold hold = clothTethers[r.firstTether + t];
        float2 anchor = clothBone(r, hold.bone, hold.offset);
        ClothPoint p = clothState[r.firstPoint + hold.point];
        float2 offset = p.now - anchor;
        float distance = length(offset);
        if (distance <= hold.radius)
            return;
        float2 outward = distance > 1e-4 ? offset / distance : float2(0.0, 1.0);
        float2 velocity = p.now - p.previous;
        float away = dot(velocity, outward);
        if (away > 0.0)
            velocity -= outward * away;
        p.now = anchor + outward * hold.radius;
        p.previous = p.now - velocity;
        clothState[r.firstPoint + hold.point] = p;
    }
}

void sync() { AllMemoryBarrierWithGroupSync(); }

/// One fixed step, shared out over the cloth's threads (`me` one of them): every point moved on, the pinned ones to
/// their bones; then each pass relaxes the links and unfolds the triangles a colour at a time, has each row's edges
/// enclose and meet the legs, and pulls the tethered points back.
void stepCloth(ClothRun r, uint me)
{
    float dt2 = r.step * r.step;
    uint count = r.columns * r.rows;
    for (uint i = me; i < count; i += CLOTH_THREADS)
    {
        if (pinnedAt(r, i))
            continue;
        ClothPoint p = clothState[r.firstPoint + i];
        float2 velocity = (p.now - p.previous) * r.damping;
        p.previous = p.now;
        p.now += velocity + r.gravity * dt2;
        clothState[r.firstPoint + i] = p;
    }
    for (uint k = me; k < r.pins; k += CLOTH_THREADS)
    {
        ClothHold pin = clothPins[r.firstPin + k];
        ClothPoint p = clothState[r.firstPoint + pin.point];
        p.previous = p.now;
        p.now = clothBone(r, pin.bone, pin.offset);
        clothState[r.firstPoint + pin.point] = p;
    }
    sync();
    uint triangleColoursAt = r.firstColour + r.linkColours + 1;
    for (uint it = 0; it < CLOTH_ITERATIONS; it++)
    {
        for (uint c = 0; c < r.linkColours; c++)
        {
            uint end = clothColours[r.firstColour + c + 1];
            for (uint l = clothColours[r.firstColour + c] + me; l < end; l += CLOTH_THREADS)
                relax(r, clothLinks[r.firstLink + l]);
            sync();
        }
        for (uint c = 0; c < r.triangleColours; c++)
        {
            uint end = clothColours[triangleColoursAt + c + 1];
            for (uint t = clothColours[triangleColoursAt + c] + me; t < end; t += CLOTH_THREADS)
                unfold(r, t);
            sync();
        }
        for (uint row = me; row < r.rows; row += CLOTH_THREADS)
        {
            contain(r, row, true);
            for (uint c = 0; c < r.capsules; c++)
            {
                float2 cf, ct;
                float radius;
                capsuleOf(r, c, cf, ct, radius);
                for (uint e = row * 2; e < row * 2 + 2; e++)
                {
                    uint i = edgeAt(r, e);
                    if (!pinnedAt(r, i))
                        collideEdge(r, cf, ct, radius, e * r.capsules + c, i, oppositeOf(r, e));
                }
            }
        }
        sync();
        for (uint t = me; t < r.tethers; t += CLOTH_THREADS)
            tether(r, t);
        sync();
    }
}

/// One cloth a workgroup: settled from rest when new, stepped, then drawn between its last two steps.
system flutter each i < clothCount * CLOTH_THREADS in groups of CLOTH_THREADS
    reads clothRuns, clothRests, clothLinks, clothTriangles, clothPins, clothTethers, clothCapsules, clothColours, instances, bones, boneWorld
    writes clothState, clothSides
{
    ClothRun r = clothRuns[i / CLOTH_THREADS];
    uint me = i % CLOTH_THREADS;
    uint count = r.columns * r.rows;
    if (r.clearSides != 0 || r.settle != 0)
    {
        for (uint k = me; k < edgeCount(r) * r.capsules; k += CLOTH_THREADS)
            clothSides[r.firstSide + k] = 0;
    }
    if (r.settle != 0)
    {
        for (uint i = me; i < count; i += CLOTH_THREADS)
        {
            float2 at = clothRests[r.firstRest + i].at;
            ClothPoint p = { at, at, at, at };
            clothState[r.firstPoint + i] = p;
        }
        sync();
        for (uint s = 0; s < CLOTH_SETTLE_STEPS; s++)
            stepCloth(r, me);
        for (uint i = me; i < count; i += CLOTH_THREADS)
            clothState[r.firstPoint + i].before = clothState[r.firstPoint + i].now;
    }
    sync();
    for (uint s = 0; s < r.steps; s++)
    {
        for (uint i = me; i < count; i += CLOTH_THREADS)
            clothState[r.firstPoint + i].before = clothState[r.firstPoint + i].now;
        stepCloth(r, me);
    }

    // Between the last two steps; pinned points exactly where their bones are now, and the legs kept inside.
    for (uint i = me; i < count; i += CLOTH_THREADS)
    {
        ClothPoint p = clothState[r.firstPoint + i];
        clothState[r.firstPoint + i].drawn = lerp(p.before, p.now, r.blend);
    }
    sync();
    for (uint k = me; k < r.pins; k += CLOTH_THREADS)
    {
        ClothHold pin = clothPins[r.firstPin + k];
        clothState[r.firstPoint + pin.point].drawn = clothBone(r, pin.bone, pin.offset);
    }
    sync();
    for (uint row = me; row < r.rows; row += CLOTH_THREADS)
        contain(r, row, false);
}

/// Where a corner of a cloth's art lands: its cell's four drawn corners, mixed by its place in the cell.
float2 onCloth(ClothRun r, uint cell, float2 inCell)
{
    float2 a = clothState[r.firstPoint + cell].drawn, b = clothState[r.firstPoint + cell + 1].drawn;
    float2 c = clothState[r.firstPoint + cell + r.columns].drawn, d = clothState[r.firstPoint + cell + r.columns + 1].drawn;
    float2 top = lerp(a, b, inCell.x), bottom = lerp(c, d, inCell.x);
    return lerp(top, bottom, inCell.y);
}

/// A corner of the cloth's guide: a line `size` wide from point `point` to the next across (LOOK_CLOTH_ACROSS) or
/// down (LOOK_CLOTH_DOWN), or a dot `size` across on it (LOOK_CLOTH_DOT); `p` on a unit square or circle.
float2 clothGuide(ClothRun r, uint look, uint point, float2 p, float size)
{
    float2 from = clothState[r.firstPoint + point].drawn;
    if (look == LOOK_CLOTH_DOT)
        return from + p * size;
    float2 to = clothState[r.firstPoint + point + (look == LOOK_CLOTH_ACROSS ? 1 : r.columns)].drawn;
    float2 along = to - from;
    float2 direction = dot(along, along) > 1e-10 ? normalize(along) : float2(0.0, 1.0);
    return (from + to) / 2.0 + float2(direction.y, -direction.x) * size * p.x + along * p.y;
}
