// Bent parts (RigMesh): each point of a part's skin follows the bones it is weighted to, as they moved from rest
// (RigSkinDeform, on the GPU). The weights come from the rest pose (weigh.slang for a grid, the host for a stored skin)
// and are kept while it holds; the bend is worked out here every frame, per corner, from the bones `pose` placed.
import xanadu;

/// A skin point at rest, in rig space, and its weights: `count` of `influences` from `first`.
struct RigSkinPoint
{
    float2 rest;
    uint first;
    uint count;
};

/// One bone a skin point follows and how much: the part's own bone carries it as the part itself is posed
/// (`attachment` 1), so keys on the part still move it. A grid skin's weight is worked out here (`weighed` 1: read
/// from `skinShares`, weigh.slang); a stored skin's comes from the host.
struct RigInfluence
{
    uint bone;
    uint attachment;
    float weight;
    uint weighed;
};

[Host] List<RigSkinPoint> skinPoints;
[Host] List<RigInfluence> influences;
/// Each influence's weight where the GPU works it out (weigh.slang), at the influence's own place; read back to outline
/// a bent part.
[Reported] List<float> skinShares;
/// Each instance's bones and parts at rest, in rig space, at their joints' and parts' places.
[Host] List<RigPlace> restBones;
[Host] List<RigPlace> restParts;

/// The transform that undoes `p`.
RigPlace inverse(RigPlace p)
{
    float det = p.x.x * p.y.y - p.x.y * p.y.x;
    if (abs(det) < 1e-12)
        return { float2(1, 0), float2(0, 1), float2(0) };
    float2 x = float2(p.y.y, -p.x.y) / det, y = float2(-p.y.x, p.x.x) / det;
    RigPlace inv = { x, y, float2(0) };
    inv.at = -inv.turn(p.at);
    return inv;
}

/// Whether a transform only turns and shifts: an unscaled, unmirrored rotation.
bool isTurn(RigPlace t)
{
    return abs(length(t.x) - 1.0) < 1e-3 && abs(length(t.y) - 1.0) < 1e-3 && abs(dot(t.x, t.y)) < 1e-3 &&
        t.x.x * t.y.y - t.x.y * t.y.x > 0.0;
}

/// Where skin point `point` of part `part` lands in rig space, bent into the pose. The moves are mixed as turns
/// (dual quaternions about the axis out of the screen), so a point shared by thigh and shin swings round the knee;
/// a point that also follows a move that isn't a plain turn (a mirrored bone, scaled art) is mixed point by point.
float2 bent(RigInstance inst, uint part, uint point)
{
    RigSkinPoint p = skinPoints[point];
    float2 linear = float2(0), squashed = float2(0);
    float rc = 0, rs = 0, dx = 0, dy = 0, firstC = 0, firstS = 0;
    bool first = true, rigid = true;
    for (uint k = 0; k < p.count; k++)
    {
        RigInfluence f = influences[p.first + k];
        float w = f.weighed != 0 ? skinShares[p.first + k] : f.weight;
        // A bone the point doesn't follow neither picks the turns' side nor makes the move a plain one.
        if (w <= 0.0)
            continue;
        RigPlace restBone = restBones[inst.firstJoint + f.bone];
        RigPlace squash = restBone.then(foreshorten(inst.firstJoint, int(f.bone))).then(inverse(restBone));
        RigPlace move = f.attachment != 0
            ? partWorld[inst.firstPart + part].then(inverse(restParts[inst.firstPart + part]))
            : boneWorld[inst.firstJoint + f.bone].then(foreshorten(inst.firstJoint, int(f.bone))).then(inverse(restBone));
        RigPlace turn = move.then(inverse(squash));
        rigid = rigid && isTurn(turn);
        linear += move.apply(p.rest) * w;
        squashed += squash.apply(p.rest) * w;

        float s, c;
        sincos(atan2(turn.x.y, turn.x.x) / 2.0, s, c);
        if (first)
        {
            firstC = c;
            firstS = s;
            first = false;
        }
        else if (c * firstC + s * firstS < 0.0)
            w = -w;
        rc += w * c;
        rs += w * s;
        dx += w * 0.5 * (c * turn.at.x + s * turn.at.y);
        dy += w * 0.5 * (c * turn.at.y - s * turn.at.x);
    }
    if (!rigid)
        return linear;

    float size = sqrt(rc * rc + rs * rs);
    if (size < 1e-6)
        return squashed;
    rc /= size;
    rs /= size;
    dx /= size;
    dy /= size;
    float2 shift = float2(2.0 * (rc * dx - rs * dy), 2.0 * (rc * dy + rs * dx));
    float angle = 2.0 * atan2(rs, rc);
    float sa, ca;
    sincos(angle, sa, ca);
    return float2(ca * squashed.x - sa * squashed.y, sa * squashed.x + ca * squashed.y) + shift;
}
