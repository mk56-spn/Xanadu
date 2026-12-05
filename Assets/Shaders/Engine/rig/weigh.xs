// Bent parts' weights (RigMesh with no stored skin): each point of a part's grid shares itself out over the bones that
// bend it, from how far it lies from each at rest. Distances run through the art, over the grid's covered cells from
// where a bone runs through it, so a point on one leg is far from the other leg's bones however near it sits across
// the gap; a bone that does not run through the art reaches it from its nearest point. A point on no covered cell, or
// on an island no bone reaches, takes the plain distances across the canvas.
//
// `weigh` (a workgroup a skin) works a skin's weights out into `skinShares` whenever the host's stamp for it changes:
// once when it is new, then when the rest pose, its bones or its blend move. Every other frame it finds its stamp and
// stops. The draw reads the weights there (skin.xs); the host reads them back only to outline a bent part.
import xanadu;

/// A grid skin to weigh: its points (`skinPoints` from `firstPoint`, `columns` by `rows`, row by row), which of its
/// cells the art covers (`skinCells` from `firstCell`), and its influences (`influences` from `firstInfluence`,
/// `bones` a point, the part's own bone first), weighed at instance `instance`'s rest. `stamp` names the rest it is
/// weighed for, kept in `skinStamps[slot]` once done.
struct SkinWeigh
{
    uint firstPoint, columns, rows, firstCell;
    uint firstInfluence, bones, instance, stamp;
    float blend;
    uint slot, pad0, pad1;
};

inbox SkinWeigh skinWeighs;
inbox uint skinCells;
/// The stamp each skin was last weighed for: 0, never.
list uint skinStamps[];

[Default(0)] uniform int weighCount;

const uint WEIGH_THREADS = 256;
/// The most points a grid has: RigMesh.MaxDetail + 1 each way.
const uint WEIGH_POINTS = 1089;
/// How much a point's distance to the side of a bone counts against its distance along it (RigSkinBones.SideShare).
const float SIDE_SHARE = 0.25;
/// Weights under this share of a point are dropped (RigSkinWeights.Least).
const float LEAST_SHARE = 0.01;
/// Out of reach.
const float FAR = 1e30;

groupshared float2 sWeighAt[WEIGH_POINTS];
groupshared float sWeighDistance[WEIGH_POINTS];
groupshared uint sWeighCovered[WEIGH_POINTS];
groupshared uint sWeighSeeded, sWeighClosest, sWeighClosestAt, sWeighChanged;

float weighCross(float2 a, float2 b) { return a.x * b.y - a.y * b.x; }

/// Where bone `bone` runs at rest: from its joint to its first child's or, with none, to its tip (RigSkinBones.Segment).
void weighSegment(uint first, int bone, out float2 from, out float2 to)
{
    RigPlace at = restBones[first + bone];
    int child = bones[first + bone].child;
    from = at.at;
    to = child >= 0 ? restBones[first + child].at : at.apply(bones[first + bone].tip);
}

/// How far `p` lies past either end of a bone, plus a little of how far to its side.
float weighPlain(uint first, int bone, float2 p)
{
    float2 from, to;
    weighSegment(first, bone, from, to);
    float2 along = to - from;
    float span = length(along);
    if (span < 1e-4)
        return distance(from, p);
    float2 axis = along / span;
    float t = dot(p - from, axis);
    float past = t < 0.0 ? -t : t > span ? t - span : 0.0;
    float side = abs(weighCross(p - from, axis)) * SIDE_SHARE;
    return sqrt(past * past + side * side);
}

/// The way a limb runs through the joint where `child` meets `parent`: the parent's way in when the child carries on
/// its line (its first child), the child's own way out when it branches off; zero when it has no length.
float2 weighInward(uint first, int parent, int child)
{
    float2 way;
    if (bones[first + parent].child == child)
        way = restBones[first + child].at - restBones[first + parent].at;
    else
    {
        float2 from, to;
        weighSegment(first, child, from, to);
        way = to - restBones[first + child].at;
    }
    return dot(way, way) < 1e-6 ? float2(0.0) : normalize(way);
}

/// Whether the skin follows bone `bone`.
bool weighFollows(SkinWeigh w, int bone)
{
    for (uint k = 0; k < w.bones; k++)
    {
        if (int(influences[w.firstInfluence + k].bone) == bone)
            return true;
    }
    return false;
}

/// How far `p` is from a bone in the terms a limb bends by (RigSkinBones.Distance): the plain distance, plus how far it
/// lies on the parent's side of the bone's joint, plus how far out it lies along a child that branches off.
float weighDistance(SkinWeigh w, uint first, int bone, float2 p)
{
    float d = weighPlain(first, bone, p);
    int parent = bones[first + bone].parent;
    if (parent >= 0 && weighFollows(w, parent))
    {
        float2 inward = weighInward(first, parent, bone);
        if (any(inward != 0.0))
            d += max(0.0, dot(restBones[first + bone].at - p, inward));
    }
    float most = 0.0;
    for (uint k = 0; k < w.bones; k++)
    {
        int child = int(influences[w.firstInfluence + k].bone);
        if (bones[first + child].parent != bone)
            continue;
        float2 joint, end;
        weighSegment(first, child, joint, end);
        float2 inward = weighInward(first, bone, child);
        float2 along = end - joint;
        if (all(inward == 0.0) || dot(along, along) < 1e-6)
            continue;
        float2 offset = p - joint;
        most = max(most, dot(offset, normalize(along)) - abs(dot(offset, inward)));
    }
    return d + most;
}

/// Whether point `p` sits on a covered cell.
bool weighOnArt(SkinWeigh w, uint p)
{
    int row = int(p / w.columns), column = int(p % w.columns);
    for (int r = row - 1; r <= row; r++)
    {
        for (int c = column - 1; c <= column; c++)
        {
            if (r >= 0 && c >= 0 && r < int(w.rows) - 1 && c < int(w.columns) - 1 &&
                sWeighCovered[r * (int(w.columns) - 1) + c] != 0)
                return true;
        }
    }
    return false;
}

/// A step's cost along a bone's `axis`: the part across it counts for little.
float weighStep(float2 step, float2 axis)
{
    if (all(axis == 0.0))
        return length(step);
    float forward = dot(step, axis), side = weighCross(step, axis) * SIDE_SHARE;
    return sqrt(forward * forward + side * side);
}

/// The shortest way to point `p` through a neighbour: any point it shares a covered cell with.
float weighRelax(SkinWeigh w, uint p, float2 axis)
{
    float best = sWeighDistance[p];
    int row = int(p / w.columns), column = int(p % w.columns);
    for (int r = row - 1; r <= row; r++)
    {
        for (int c = column - 1; c <= column; c++)
        {
            if (r < 0 || c < 0 || r >= int(w.rows) - 1 || c >= int(w.columns) - 1 ||
                sWeighCovered[r * (int(w.columns) - 1) + c] == 0)
                continue;
            for (uint k = 0; k < 4; k++)
            {
                uint q = uint(r + int(k >> 1)) * w.columns + uint(c) + (k & 1);
                float reached = sWeighDistance[q];
                if (q != p && reached < FAR)
                    best = min(best, reached + weighStep(sWeighAt[p] - sWeighAt[q], axis));
            }
        }
    }
    return best;
}

void weighSync() { AllMemoryBarrierWithGroupSync(); }

/// Every point's distance from bone slot `b` through the art, into its share's slot. It starts from the points along
/// the bone within about a cell of it (or, with none, the nearest), then relaxes over the covered cells until settled.
void weighThrough(SkinWeigh w, uint first, uint b, uint count, float cell, uint me)
{
    int bone = int(influences[w.firstInfluence + b].bone);
    float2 from, to;
    weighSegment(first, bone, from, to);
    float2 along = to - from;
    float span = length(along);
    float2 axis = span < 1e-4 ? float2(0.0) : along / span;
    if (me == 0)
    {
        sWeighSeeded = 0;
        sWeighClosest = asuint(FAR);
        sWeighClosestAt = 0xffffffffu;
    }
    weighSync();
    for (uint p = me; p < count; p += WEIGH_THREADS)
    {
        sWeighDistance[p] = FAR;
        if (!weighOnArt(w, p))
            continue;
        float direct = weighDistance(w, first, bone, sWeighAt[p]);
        InterlockedMin(sWeighClosest, asuint(direct));
        float2 offset = sWeighAt[p] - from;
        float t = all(axis == 0.0) ? 0.0 : dot(offset, axis);
        float beside = all(axis == 0.0) ? length(offset) : abs(weighCross(offset, axis));
        if (t >= -cell && t <= span + cell && beside <= cell * 1.5)
        {
            sWeighDistance[p] = direct;
            sWeighSeeded = 1;
        }
    }
    weighSync();
    // A bone that runs past the art, such as the hips over a leg, reaches it where it comes nearest: the first such point.
    if (sWeighSeeded == 0)
    {
        for (uint p = me; p < count; p += WEIGH_THREADS)
        {
            if (weighOnArt(w, p) && asuint(weighDistance(w, first, bone, sWeighAt[p])) == sWeighClosest)
                InterlockedMin(sWeighClosestAt, p);
        }
        weighSync();
        if (me == 0 && sWeighClosestAt != 0xffffffffu)
            sWeighDistance[sWeighClosestAt] = asfloat(sWeighClosest);
    }
    for (uint round = 0; round < count; round++)
    {
        if (me == 0)
            sWeighChanged = 0;
        weighSync();
        for (uint p = me; p < count; p += WEIGH_THREADS)
        {
            if (!weighOnArt(w, p))
                continue;
            float best = weighRelax(w, p, axis);
            if (best < sWeighDistance[p])
            {
                sWeighDistance[p] = best;
                sWeighChanged = 1;
            }
        }
        weighSync();
        bool more = sWeighChanged != 0;
        weighSync();
        if (!more)
            break;
    }
    for (uint p = me; p < count; p += WEIGH_THREADS)
        skinShares[w.firstInfluence + p * w.bones + b] = sWeighDistance[p];
    weighSync();
}

/// A bone's share before it is evened out: the nearest gets 1, the ones about as near, within the blend width, share in.
float weighShare(float d, float nearest, float width)
{
    if (d >= FAR)
        return 0.0;
    float over = (d - nearest) / width;
    return 1.0 / (1.0 + over * over * over * over);
}

/// Point `p`'s distance from bone slot `b`: through the art when it was reached that way, else across the canvas.
float weighDistanceOf(SkinWeigh w, uint first, uint p, uint b, bool through)
{
    return through ? skinShares[w.firstInfluence + p * w.bones + b]
                   : weighDistance(w, first, int(influences[w.firstInfluence + b].bone), sWeighAt[p]);
}

/// One grid skin a workgroup, when its stamp says its rest moved.
system weigh each i < weighCount * WEIGH_THREADS in groups of WEIGH_THREADS
    reads skinWeighs, skinCells, instances, skinPoints, influences, bones, restBones
    writes skinStamps, skinShares
{
    SkinWeigh w = skinWeighs[i / WEIGH_THREADS];
    if (skinStamps[w.slot] == w.stamp)
        return;
    uint me = i % WEIGH_THREADS;
    uint first = instances[w.instance].firstJoint;
    uint count = min(w.columns * w.rows, WEIGH_POINTS);
    uint cells = (w.columns - 1) * (w.rows - 1);
    for (uint p = me; p < count; p += WEIGH_THREADS)
        sWeighAt[p] = skinPoints[w.firstPoint + p].rest;
    for (uint k = me; k < cells && k < WEIGH_POINTS; k += WEIGH_THREADS)
        sWeighCovered[k] = skinCells[w.firstCell + k];
    weighSync();

    float cell = max(distance(sWeighAt[1], sWeighAt[0]), distance(sWeighAt[w.columns], sWeighAt[0]));
    for (uint b = 0; b < w.bones; b++)
        weighThrough(w, first, b, count, cell, me);

    float width = max(0.5, w.blend);
    for (uint p = me; p < count; p += WEIGH_THREADS)
    {
        bool reached = false;
        for (uint b = 0; b < w.bones; b++)
            reached = reached || skinShares[w.firstInfluence + p * w.bones + b] < FAR;
        bool through = reached && weighOnArt(w, p);
        float nearest = FAR;
        for (uint b = 0; b < w.bones; b++)
            nearest = min(nearest, weighDistanceOf(w, first, p, b, through));
        float total = 0.0;
        for (uint b = 0; b < w.bones; b++)
            total += weighShare(weighDistanceOf(w, first, p, b, through), nearest, width);
        float kept = 0.0;
        for (uint b = 0; b < w.bones; b++)
        {
            float share = weighShare(weighDistanceOf(w, first, p, b, through), nearest, width) / total;
            kept += share < LEAST_SHARE ? 0.0 : share;
        }
        // Each slot is read before it is written, so the distances left in the later ones still hold.
        for (uint b = 0; b < w.bones; b++)
        {
            float share = weighShare(weighDistanceOf(w, first, p, b, through), nearest, width) / total;
            skinShares[w.firstInfluence + p * w.bones + b] = share < LEAST_SHARE ? 0.0 : share / kept;
        }
    }
    weighSync();
    if (me == 0)
        skinStamps[w.slot] = w.stamp;
}
