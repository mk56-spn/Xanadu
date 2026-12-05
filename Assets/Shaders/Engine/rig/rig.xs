// The rig on the GPU (Docs/render-graph.md, "Engine stacks on the graph"): a character's bones and parts, posed
// here rather than on the CPU. One material per drawer (XifRigGpu); every rig it draws in a frame is an instance.
//
// Each instance's pose program (sample.xs) works out each joint's local pose (`joints`) and each part's local
// place (`partPoses`); `pose` then walks the skeleton into rig space and carries every part onto its bone,
// foreshortened by depth as RigRig does. The draw (draw.xs) places each part's triangles by its part's place.
import xanadu;

/// A bone in the skeleton: its parent and its first child, -1 for none, and where it ends in its own space when it has
/// no child (RigBone.Tip). Parents come before their children.
struct RigBone
{
    int parent;
    int child;
    float2 tip;
};

/// One joint's (or part's) local pose, as RigTransform keeps it: where it sits on its parent, its turn, its scale,
/// and how far its joint stands out of the screen.
struct RigJoint
{
    float x, y;
    float rotation;
    float scaleX, scaleY;
    float depth;
};

/// A part of the rig: the bone it rides (-1 for none) and the part it hangs from when it names no bone (-1 for none).
struct RigPart
{
    int bone;
    int parent;
};

/// A 2D affine: x and y axes, then where the origin lands (Transform2D's columns).
struct RigPlace
{
    float2 x;
    float2 y;
    float2 at;

    float2 apply(float2 p) { return at + x * p.x + y * p.y; }
    float2 turn(float2 v) { return x * v.x + y * v.y; }

    /// This, then `inner`: inner's points placed by inner, then by this.
    RigPlace then(RigPlace inner) { return { turn(inner.x), turn(inner.y), apply(inner.at) }; }

    /// `p` taken back into the space this places; the origin when it squashes everything flat.
    float2 undo(float2 p)
    {
        float det = x.x * y.y - x.y * y.x;
        if (abs(det) < 1e-12)
            return float2(0.0);
        float2 d = p - at;
        return float2(d.x * y.y - d.y * y.x, x.x * d.y - x.y * d.x) / det;
    }
};

/// One rig drawn this frame: where its bones (and joints) and its parts start in the per-instance lists and how many
/// it has, its placement from rig space to the item, and the tint over all of it (modulate, then a mix towards
/// `flash` by `flash.a`). Bone and part indices inside an instance count from its first.
struct RigInstance
{
    uint firstJoint;
    uint firstPart;
    uint boneCount;
    uint partCount;
    float2 placeX;
    float2 placeY;
    float2 placeAt;
    /// Its pose program: `ops` steps of `poseOps` from `firstOp` (sample.xs).
    uint firstOp;
    uint ops;
    float4 modulate;
    float4 flash;
    /// The bones its facing is read from (`xif_facing`, shade.xs): the left and right shoulders or arms, -1 for none.
    int facingLeft;
    int facingRight;
    uint pad0, pad1;
};

inbox RigBone bones;
inbox RigPart parts;
/// Every instance's local pose: worked out by its pose program.
list RigJoint joints[];
list RigJoint partPoses[];
inbox RigInstance instances;
/// Every instance's bones and parts in rig space, at their joints' and parts' places: filled by `pose`.
list RigPlace boneWorld[];
list RigPlace partWorld[];

[Default(0)] uniform int instanceCount;

/// The least share of its length a segment keeps, however steeply it points into the screen (RigRig.MinProjection).
const float MIN_PROJECTION = 0.05;

RigPlace localOf(RigJoint j)
{
    float s, c;
    sincos(j.rotation, s, c);
    return { float2(c, s) * j.scaleX, float2(-s, c) * j.scaleY, float2(j.x, j.y) };
}

/// How much of a segment `length` long shows when its ends sit at depths `from` and `to` (RigRig.Projection).
float projection(float length, float from, float to)
{
    float gap = to - from;
    if (gap == 0.0 || length < 1e-4)
        return 1.0;
    return max(sqrt(max(length * length - gap * gap, 0.0)) / length, MIN_PROJECTION);
}

/// The squash a bone's own art gets from depth, along its segment to its first child (RigRig.Foreshorten).
RigPlace foreshorten(uint firstJoint, int bone)
{
    RigPlace none = { float2(1, 0), float2(0, 1), float2(0) };
    if (bone < 0)
        return none;
    int child = bones[firstJoint + bone].child;
    if (child < 0)
        return none;
    RigJoint b = joints[firstJoint + bone], k = joints[firstJoint + child];
    float2 along = float2(k.x, k.y);
    float share = projection(length(along), b.depth, k.depth);
    if (share >= 1.0)
        return none;
    float2 axis = normalize(along);
    float squash = share - 1.0;
    return { float2(1.0 + squash * axis.x * axis.x, squash * axis.x * axis.y),
             float2(squash * axis.x * axis.y, 1.0 + squash * axis.y * axis.y), float2(0) };
}

/// One instance a thread: its pose program run, its skeleton walked root first, then its parts carried onto their bones.
system pose each i < instanceCount
    reads instances, bones, parts, poseChannels, poseKeys, poseClips, poseOps, poseChoices, givenJoints, givenParts,
        restJoints, restPartPoses, incomingJoints, incomingParts
    writes joints, partPoses, boneWorld, partWorld
{
    RigInstance inst = instances[i];
    samplePose(inst);
    uint worldBase = inst.firstJoint;
    for (uint b = 0; b < inst.boneCount; b++)
    {
        RigJoint j = joints[inst.firstJoint + b];
        RigPlace local = localOf(j);
        int parent = bones[inst.firstJoint + b].parent;
        if (parent >= 0)
        {
            // The segment from the parent's joint to this one, seen from the front.
            local.at *= projection(length(local.at), joints[inst.firstJoint + parent].depth, j.depth);
            local = boneWorld[worldBase + parent].then(local);
        }
        boneWorld[worldBase + b] = local;
    }

    for (uint p = 0; p < inst.partCount; p++)
    {
        RigPart part = parts[inst.firstPart + p];
        RigPlace local = localOf(partPoses[inst.firstPart + p]);
        RigPlace world = local;
        if (part.bone >= 0)
            world = boneWorld[worldBase + part.bone].then(foreshorten(inst.firstJoint, part.bone)).then(local);
        else if (part.parent >= 0)
            world = partWorld[inst.firstPart + part.parent].then(local);
        partWorld[inst.firstPart + p] = world;
    }
}
