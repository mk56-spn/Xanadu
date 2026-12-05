// Chains (RigChain): strands that hang from a bone and swing, simulated here. Every chain's points live in
// `chainState` from frame to frame; each frame `swing` moves the anchor to its bone, takes the fixed steps the host's
// clock spent (RigFixedClock) and draws the chain between its last two steps, as RigChainSimulation did on the CPU.
// A chain drawn as a sheet then lays a smooth curve through its points (`sheetRows`) for its art to bend along.
import xanadu;

/// One chain drawn this frame. Its points are `points` of `chainState` from `firstPoint`, its anchor `offset` in
/// bone `bone`'s space (in instance `instance`; -1 for none), its collider a circle `radius` round `colliderOffset`
/// in `colliderBone` (radius 0 for none). `steps` fixed steps of `step` seconds are taken this frame, after settling
/// from rest when `settle` is set; `blend` is how far past the last step the frame is. A sheet's rows are
/// `sheetRows` from `firstRow`; its art spans `artAt` + `artSize`, a piece's is `artSize` centred on its origin.
struct RigChainRun
{
    uint firstPoint;
    uint points;
    uint instance;
    int bone;
    float2 offset;
    float2 gravity;
    float damping;
    float length;
    float radius;
    int colliderBone;
    float2 colliderOffset;
    uint steps;
    uint settle;
    float blend;
    float step;
    float width;
    uint sheet;
    uint firstRow;
    float pad;
    float2 artAt;
    float2 artSize;
};

/// A chain point: where it is now and was a step before (Verlet), where it was at the last step but one (to draw
/// between), and where it is drawn this frame.
struct RigChainPoint
{
    float2 now;
    float2 before;
    float2 remembered;
    float2 drawn;
};

/// One row across a sheet: its two edges, and how far down the curve it sits, 0 at the root to 1 at the tip.
struct RigSheetRow
{
    float2 left;
    float2 right;
    float v;
    float pad0, pad1, pad2;
};

inbox RigChainRun chainRuns;
list RigChainPoint chainState[];
list RigSheetRow sheetRows[];

[Default(0)] uniform int chainCount;

/// Steps a chain takes before it is first seen, so it starts at rest and not mid-fall (RigFixedClock.SettleSteps).
const uint SETTLE_STEPS = 180;
const uint CONSTRAINT_ITERATIONS = 16;
/// Points the sheet's curve takes between two of the chain's (RigChainArt.SheetSteps).
const uint SHEET_STEPS = 4;
/// How much longer than its segment each piece is, and the share of the width left at the tip (RigChainArt).
const float OVERLAP = 1.5;
const float TIP_WIDTH = 0.45;

float2 boneSpot(RigChainRun r, int bone, float2 offset)
{
    return bone >= 0 ? boneWorld[instances[r.instance].firstJoint + bone].apply(offset) : float2(0.0);
}

/// Points inside the collider go out to its edge, losing the speed that took them in (RigVerletChain).
void pushOut(RigChainRun r, float2 centre)
{
    if (r.radius <= 0.0)
        return;
    for (uint i = 1; i < r.points; i++)
    {
        RigChainPoint p = chainState[r.firstPoint + i];
        float2 offset = p.now - centre;
        float distance = length(offset);
        if (distance >= r.radius)
            continue;
        float2 outward = distance > 1e-4 ? offset / distance : float2(0.0, -1.0);
        float2 velocity = p.now - p.before;
        float inward = dot(velocity, outward);
        if (inward < 0.0)
            velocity -= outward * inward;
        p.now = centre + outward * r.radius;
        p.before = p.now - velocity;
        chainState[r.firstPoint + i] = p;
    }
}

/// One fixed step: every free point keeps its speed and falls, then every link is pulled back to its length from
/// both ends, the anchor held.
void stepChain(RigChainRun r, float2 anchor, float2 centre)
{
    float dt2 = r.step * r.step;
    for (uint i = 1; i < r.points; i++)
    {
        RigChainPoint p = chainState[r.firstPoint + i];
        float2 velocity = (p.now - p.before) * r.damping;
        p.before = p.now;
        p.now += velocity + r.gravity * dt2;
        chainState[r.firstPoint + i] = p;
    }
    chainState[r.firstPoint].now = anchor;
    for (uint it = 0; it < CONSTRAINT_ITERATIONS; it++)
    {
        for (uint i = 1; i < r.points; i++)
        {
            float2 a = chainState[r.firstPoint + i - 1].now, b = chainState[r.firstPoint + i].now;
            float2 direction = b - a;
            float size = length(direction);
            if (size <= 1e-4)
                continue;
            float2 correction = direction * ((size - r.length) / size);
            if (i == 1)
            {
                chainState[r.firstPoint + i].now = b - correction;
                continue;
            }
            chainState[r.firstPoint + i].now = b - correction * 0.5;
            chainState[r.firstPoint + i - 1].now = a + correction * 0.5;
        }
        chainState[r.firstPoint].now = anchor;
        pushOut(r, centre);
    }
}

/// Where the collider's edge meets a link's reach from the point before, the crossing nearer `near`; straight out
/// of the collider when they don't meet.
float2 onEdge(float2 centre, float radius, float2 previous, float size, float2 near)
{
    float2 between = previous - centre;
    float d = length(between);
    if (d < 1e-5 || d > radius + size || d < abs(radius - size))
    {
        float2 outward = near - centre;
        return centre + (dot(outward, outward) > 1e-10 ? normalize(outward) : float2(0.0, -1.0)) * radius;
    }
    float a = (radius * radius - size * size + d * d) / (2.0 * d);
    float h = sqrt(max(radius * radius - a * a, 0.0));
    float2 axis = between / d;
    float2 foot = centre + axis * a, across = float2(-axis.y, axis.x) * h;
    float2 first = foot + across, second = foot - across;
    return dot(first - near, first - near) <= dot(second - near, second - near) ? first : second;
}

/// The sheet's curve at row `k`: Catmull-Rom through the drawn points, SHEET_STEPS rows a link.
float2 curveAt(RigChainRun r, uint k)
{
    uint link = min(k / SHEET_STEPS, r.points - 2);
    float t = float(k - link * SHEET_STEPS) / float(SHEET_STEPS);
    float2 p0 = chainState[r.firstPoint + (link > 0 ? link - 1 : 0)].drawn;
    float2 p1 = chainState[r.firstPoint + link].drawn, p2 = chainState[r.firstPoint + link + 1].drawn;
    float2 p3 = chainState[r.firstPoint + min(link + 2, r.points - 1)].drawn;
    float t2 = t * t, t3 = t2 * t;
    return 0.5 * (2.0 * p1 + (p2 - p0) * t + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2 + (3.0 * p1 - p0 - 3.0 * p2 + p3) * t3);
}

uint sheetRowCount(RigChainRun r) { return (r.points - 1) * SHEET_STEPS + 1; }

/// Lays the sheet's rows along the curve, evenly by distance down it (RigChainArt.Sheet).
void layRows(RigChainRun r)
{
    uint rows = sheetRowCount(r);
    float total = 0.0;
    for (uint k = 1; k < rows; k++)
        total += distance(curveAt(r, k), curveAt(r, k - 1));
    total = max(total, 1e-4);
    float along = 0.0;
    for (uint k = 0; k < rows; k++)
    {
        float2 here = curveAt(r, k);
        if (k > 0)
            along += distance(here, curveAt(r, k - 1));
        float2 tangent = curveAt(r, min(k + 1, rows - 1)) - curveAt(r, k > 0 ? k - 1 : 0);
        tangent = dot(tangent, tangent) > 1e-8 ? normalize(tangent) : float2(0.0, 1.0);
        float2 across = float2(tangent.y, -tangent.x) * (r.width / 2.0);
        RigSheetRow row = { here - across, here + across, along / total, 0, 0, 0 };
        sheetRows[r.firstRow + k] = row;
    }
}

/// One chain a thread: anchored to its bone, stepped, then drawn between its last two steps.
system swing each c < chainCount reads chainRuns, instances, boneWorld writes chainState, sheetRows
{
    RigChainRun r = chainRuns[c];
    float2 anchor = boneSpot(r, r.bone, r.offset);
    float2 centre = r.radius > 0.0 && r.colliderBone >= 0 ? boneSpot(r, r.colliderBone, r.colliderOffset) : anchor;

    if (r.settle != 0)
    {
        // Laid out the way gravity and lean pull it, where it would settle, then settled.
        float2 axis = dot(r.gravity, r.gravity) > 1e-4 ? normalize(r.gravity) : float2(0.0, 1.0);
        for (uint i = 0; i < r.points; i++)
        {
            float2 at = anchor + axis * (r.length * float(i));
            RigChainPoint p = { at, at, at, at };
            chainState[r.firstPoint + i] = p;
        }
        for (uint s = 0; s < SETTLE_STEPS; s++)
            stepChain(r, anchor, centre);
        for (uint i = 0; i < r.points; i++)
            chainState[r.firstPoint + i].remembered = chainState[r.firstPoint + i].now;
    }
    for (uint s = 0; s < r.steps; s++)
    {
        for (uint i = 0; i < r.points; i++)
            chainState[r.firstPoint + i].remembered = chainState[r.firstPoint + i].now;
        stepChain(r, anchor, centre);
    }

    // Between the last two steps, carried by however far the anchor moved since, so the root sits on its bone;
    // then every link its length from the root out and every point out of the collider.
    RigChainPoint root = chainState[r.firstPoint];
    float2 carry = anchor - lerp(root.remembered, root.now, r.blend);
    float2 previous = float2(0.0);
    for (uint i = 0; i < r.points; i++)
    {
        RigChainPoint p = chainState[r.firstPoint + i];
        float2 drawn = lerp(p.remembered, p.now, r.blend) + carry;
        if (i > 0)
        {
            float2 link = drawn - previous;
            if (dot(link, link) > 1e-10)
                drawn = previous + normalize(link) * r.length;
            if (r.radius > 0.0 && distance(drawn, centre) < r.radius)
                drawn = onEdge(centre, r.radius, previous, r.length, drawn);
        }
        chainState[r.firstPoint + i].drawn = drawn;
        previous = drawn;
    }
    if (r.sheet != 0)
        layRows(r);
}

/// Where a corner of a chain's art lands in rig space: on its segment's piece, or on the sheet.
float2 onChain(RigChainRun r, uint segment, float2 point)
{
    if (r.sheet == 0)
    {
        // The art, centred on its origin with its long side down Y, stretched onto the segment (RigChainArt.Segment).
        float2 from = chainState[r.firstPoint + segment].drawn, to = chainState[r.firstPoint + segment + 1].drawn;
        float2 along = to - from;
        float size = length(along);
        float2 direction = size > 1e-4 ? along / size : float2(0.0, 1.0);
        uint segments = r.points - 1;
        float width = r.width * lerp(1.0, TIP_WIDTH, (float(segment) + 0.5) / float(max(segments, 1u)));
        float2 across = float2(direction.y, -direction.x) * (width / max(1.0, r.artSize.x));
        float2 down = direction * (size * OVERLAP / max(1.0, r.artSize.y));
        return (from + to) / 2.0 + across * point.x + down * point.y;
    }

    // Across the sheet (0 to 1) and down it from root to tip (RigChainArt.OnSheet).
    float2 uv = (point - r.artAt) / max(r.artSize, float2(1.0));
    float v = saturate(uv.y);
    uint rows = sheetRowCount(r);
    // The first row whose next sits at or past v, or the last but one.
    uint lo = 0, hi = rows - 2;
    while (lo < hi)
    {
        uint mid = (lo + hi) / 2;
        if (sheetRows[r.firstRow + mid + 1].v < v)
            lo = mid + 1;
        else
            hi = mid;
    }
    RigSheetRow a = sheetRows[r.firstRow + lo], b = sheetRows[r.firstRow + lo + 1];
    float t = b.v > a.v ? saturate((v - a.v) / (b.v - a.v)) : 0.0;
    return lerp(lerp(a.left, b.left, t), lerp(a.right, b.right, t), saturate(uv.x));
}

/// A corner of a chain's guide: `p` on a unit square along segment `s.segment` (a line `size` wide), or on a unit
/// circle round point `s.segment` (a dot `size` across).
float2 guide(RigChainRun r, RigSpan s, float2 p, float size)
{
    float2 from = chainState[r.firstPoint + s.segment].drawn;
    if (s.look == LOOK_DOT)
        return from + p * size;
    float2 to = chainState[r.firstPoint + min(s.segment + 1, r.points - 1)].drawn;
    float2 along = to - from;
    float2 direction = dot(along, along) > 1e-10 ? normalize(along) : float2(0.0, 1.0);
    return (from + to) / 2.0 + float2(direction.y, -direction.x) * size * p.x + along * p.y;
}
