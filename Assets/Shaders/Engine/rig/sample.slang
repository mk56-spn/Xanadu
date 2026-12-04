// Each instance's local pose, worked out here from its pose program before `pose` walks it: a pose the host gives
// (the animator's, edited by hand, or a fade frozen part way), or clips sampled at their times over the rig at rest,
// crossfaded, laid over or added on as AnimatorRuntime blends them (RigSampler, RigBlend). Clips' transform channels
// and keys are kept on the GPU while the clip lives; what a clip keys besides transforms (art, layer, visibility,
// opacity) decides what draws, so the host samples those itself.
import xanadu;

/// A clip's transform channel: what it moves (`part` 0 for a bone, 1 for a part; `index` which) and which of the
/// six values (`property`: x, y, rotation, scale x, scale y, depth), and its `keys` from `firstKey`.
struct PoseChannel
{
    uint part, index, property, firstKey;
    uint keys, pad0, pad1, pad2;
};

/// A key: its time and value and how the stretch after it eases (`ease`: 0 held, 1 linear, 2 by its slopes, else
/// 3 + family * 4 + direction, EaseCurves), with its slopes out and in (value per second).
struct PoseKey
{
    float time, value;
    uint ease;
    float slopeOut, slopeIn;
    float pad0, pad1, pad2;
};

/// A clip's transform channels.
struct PoseClip
{
    uint firstChannel, channels, pad0, pad1;
};

/// One step of an instance's pose program: a pose comes in `from` the host (`givenJoints` and `givenParts` from
/// `givenJoint` and `givenPart`), the rig at rest, none (no offsets) or the pose so far, with clip `clip` at `time`
/// written over it; then it `mix`es into the pose: replaces it, blends towards it by `weight`, or is added on by
/// `weight`. A part's `poseChoices` from `firstChoice` can say otherwise (POSE_TAKE and the rest).
struct PoseOp
{
    uint from, mix, clip, firstChoice;
    float time, weight;
    uint givenJoint, givenPart;
};

static const uint FROM_GIVEN = 0, FROM_REST = 1, FROM_NONE = 2, FROM_POSE = 3;
static const uint MIX_REPLACE = 0, MIX_BLEND = 1, MIX_ADD = 2;
/// Per part: mix as the step says, take the incoming place, or keep the pose's; ORed with POSE_RESTS, a part that
/// comes in at its rest even from none (one that starts hidden, which a layer shows where it puts it).
static const uint POSE_MIX = 0, POSE_TAKE = 1, POSE_KEEP = 2, POSE_RESTS = 4;
static const uint NO_CLIP = 0xFFFFFFFF;

[Host] List<PoseChannel> poseChannels;
[Host] List<PoseKey> poseKeys;
[Host] List<PoseClip> poseClips;
[Host] List<PoseOp> poseOps;
[Host] List<uint> poseChoices;
/// Poses the host gives, a step's from its `givenJoint` and `givenPart`.
[Host] List<RigJoint> givenJoints;
[Host] List<RigJoint> givenParts;
/// The rig at rest, per joint and part of every instance, like `joints` and `partPoses`.
[Host] List<RigJoint> restJoints;
[Host] List<RigJoint> restPartPoses;
/// The clip a blend brings in, per joint and part, while it is worked out.
List<RigJoint> incomingJoints;
List<RigJoint> incomingParts;

static const float BACK = 1.70158;

/// EaseCurves.In: the ease-in form of family `family` (sine, quad, cubic, quart, expo, circ, back, elastic, bounce).
float easeIn(uint family, float t)
{
    switch (family)
    {
    case 0: return 1.0 - cos(t * PI / 2.0);
    case 1: return t * t;
    case 2: return t * t * t;
    case 3: return t * t * t * t;
    case 4: return t <= 0.0 ? 0.0 : pow(2.0, 10.0 * t - 10.0);
    case 5: return 1.0 - sqrt(max(0.0, 1.0 - t * t));
    case 6: return t * t * ((BACK + 1.0) * t - BACK);
    case 7: return t <= 0.0 ? 0.0 : t >= 1.0 ? 1.0 : -pow(2.0, 10.0 * t - 10.0) * sin((t * 10.0 - 10.75) * (2.0 * PI / 3.0));
    case 8: return 1.0 - bounceOut(1.0 - t);
    default: return t;
    }
}

float bounceOut(float t)
{
    const float n = 7.5625, d = 2.75;
    if (t < 1.0 / d)
        return n * t * t;
    if (t < 2.0 / d)
    {
        t -= 1.5 / d;
        return n * t * t + 0.75;
    }
    if (t < 2.5 / d)
    {
        t -= 2.25 / d;
        return n * t * t + 0.9375;
    }
    t -= 2.625 / d;
    return n * t * t + 0.984375;
}

/// EaseCurves.Evaluate: family `family` eased in (0), out (1) or both (2).
float eased(uint family, uint direction, float t)
{
    t = saturate(t);
    return direction == 0 ? easeIn(family, t)
        : direction == 1 ? 1.0 - easeIn(family, 1.0 - t)
        : t < 0.5 ? easeIn(family, t * 2.0) / 2.0 : 1.0 - easeIn(family, (1.0 - t) * 2.0) / 2.0;
}

/// KeyChannel.Sample: a channel's value at `time`.
float sampleChannel(PoseChannel c, float time)
{
    if (c.keys == 0)
        return 0.0;
    PoseKey first = poseKeys[c.firstKey];
    if (c.keys == 1 || time <= first.time)
        return first.value;
    for (uint k = 1; k < c.keys; k++)
    {
        PoseKey next = poseKeys[c.firstKey + k];
        if (time > next.time)
            continue;
        PoseKey previous = poseKeys[c.firstKey + k - 1];
        float span = next.time - previous.time;
        if (span <= 0.0)
            return next.value;
        float t = (time - previous.time) / span;
        if (previous.ease == 0)
            return t >= 1.0 ? next.value : previous.value;
        if (previous.ease == 1)
            return lerp(previous.value, next.value, t);
        if (previous.ease == 2)
        {
            // EaseCurves.Hermite.
            float t2 = t * t, t3 = t2 * t;
            return (2.0 * t3 - 3.0 * t2 + 1.0) * previous.value + (t3 - 2.0 * t2 + t) * previous.slopeOut * span
                + (-2.0 * t3 + 3.0 * t2) * next.value + (t3 - t2) * next.slopeIn * span;
        }
        uint shape = previous.ease - 3;
        return lerp(previous.value, next.value, eased(shape >> 2, shape & 3, t));
    }
    return poseKeys[c.firstKey + c.keys - 1].value;
}

void setValue(inout RigJoint j, uint property, float value)
{
    switch (property)
    {
    case 0: j.x = value; break;
    case 1: j.y = value; break;
    case 2: j.rotation = value; break;
    case 3: j.scaleX = value; break;
    case 4: j.scaleY = value; break;
    default: j.depth = value; break;
    }
}

/// Clip `clip` at `time` written over the pose in `incomingJoints` and `incomingParts`.
void applyClip(RigInstance inst, uint clip, float time)
{
    if (clip == NO_CLIP)
        return;
    PoseClip c = poseClips[clip];
    for (uint k = 0; k < c.channels; k++)
    {
        PoseChannel channel = poseChannels[c.firstChannel + k];
        float value = sampleChannel(channel, time);
        if (channel.part == 0)
            setValue(incomingJoints[inst.firstJoint + channel.index], channel.property, value);
        else
            setValue(incomingParts[inst.firstPart + channel.index], channel.property, value);
    }
}

/// The shorter way round from one angle to another (Mathf.AngleDifference).
float angleTo(float from, float to)
{
    float d = fmod(to - from, 2.0 * PI);
    return fmod(2.0 * d, 2.0 * PI) - d;
}

/// RigBlend.Blend.
RigJoint blended(RigJoint a, RigJoint b, float w)
{
    RigJoint j = { lerp(a.x, b.x, w), lerp(a.y, b.y, w), a.rotation + angleTo(a.rotation, b.rotation) * w,
                   lerp(a.scaleX, b.scaleX, w), lerp(a.scaleY, b.scaleY, w), lerp(a.depth, b.depth, w) };
    return j;
}

/// RigBlend.Add.
RigJoint added(RigJoint a, RigJoint b, float w)
{
    RigJoint j = { a.x + b.x * w, a.y + b.y * w, a.rotation + b.rotation * w,
                   a.scaleX * lerp(1.0, b.scaleX, w), a.scaleY * lerp(1.0, b.scaleY, w), a.depth + b.depth * w };
    return j;
}

/// Runs instance `inst`'s pose program into `joints` and `partPoses`.
void samplePose(RigInstance inst)
{
    RigJoint none = { 0.0, 0.0, 0.0, 1.0, 1.0, 0.0 };
    for (uint o = 0; o < inst.ops; o++)
    {
        PoseOp op = poseOps[inst.firstOp + o];
        float w = saturate(op.weight);
        for (uint b = 0; b < inst.boneCount; b++)
        {
            uint at = inst.firstJoint + b;
            incomingJoints[at] = op.from == FROM_GIVEN ? givenJoints[op.givenJoint + b] : op.from == FROM_POSE ? joints[at]
                : op.from == FROM_NONE ? none : restJoints[at];
        }
        for (uint p = 0; p < inst.partCount; p++)
        {
            uint at = inst.firstPart + p;
            bool rests = op.from == FROM_NONE && (poseChoices[op.firstChoice + p] & POSE_RESTS) != 0;
            incomingParts[at] = op.from == FROM_GIVEN ? givenParts[op.givenPart + p] : op.from == FROM_POSE ? partPoses[at]
                : op.from == FROM_NONE && !rests ? none : restPartPoses[at];
        }
        applyClip(inst, op.clip, op.time);

        for (uint b = 0; b < inst.boneCount; b++)
        {
            uint at = inst.firstJoint + b;
            RigJoint incoming = incomingJoints[at];
            joints[at] = op.mix == MIX_REPLACE ? incoming
                : op.mix == MIX_ADD ? added(joints[at], incoming, w) : blended(joints[at], incoming, w);
        }
        for (uint p = 0; p < inst.partCount; p++)
        {
            uint at = inst.firstPart + p;
            RigJoint incoming = incomingParts[at];
            uint choice = op.mix == MIX_REPLACE ? POSE_TAKE : poseChoices[op.firstChoice + p] & 3;
            partPoses[at] = choice == POSE_TAKE ? incoming : choice == POSE_KEEP ? partPoses[at]
                : op.mix == MIX_ADD ? added(partPoses[at], incoming, w) : blended(partPoses[at], incoming, w);
        }
    }
}
