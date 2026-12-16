module misc.mannequin.rig;
use misc.mannequin.data;
import xanadu.space;

// 27-bone hierarchical 3D character rig + GPU 4-bone linear blend skinning.
// Engine space: +x right (character's left), -y up, -z front (facing viewer).

public const uint BoneRoot = 0u;
public const uint BonePelvis = 1u;
public const uint BoneSpine = 2u;
public const uint BoneChest = 3u;
public const uint BoneNeck = 4u;
public const uint BoneHead = 5u;
public const uint BoneShoulderL = 6u;
public const uint BoneUpperArmL = 7u;
public const uint BoneForearmL = 8u;
public const uint BoneHandL = 9u;
public const uint BoneShoulderR = 10u;
public const uint BoneUpperArmR = 11u;
public const uint BoneForearmR = 12u;
public const uint BoneHandR = 13u;
public const uint BoneThighL = 14u;
public const uint BoneShinL = 15u;
public const uint BoneFootL = 16u;
public const uint BoneThighR = 17u;
public const uint BoneShinR = 18u;
public const uint BoneFootR = 19u;
public const uint BoneSkirtF = 20u;
public const uint BoneSkirtB = 21u;
public const uint BoneSkirtL = 22u;
public const uint BoneSkirtR = 23u;
public const uint BoneHairBack = 24u;
public const uint BoneHairL = 25u;
public const uint BoneHairR = 26u;

/// Active pose preset for testing silhouette and joint deformation.
[Options("Idle|A-Pose|Fighter|Walk|High Kick|Turnaround")]
[Default(0)] uniform uint poseMode;

/// Freeze/play animation speed (1 = live, 0 = still).
[Default(1.0)] uniform float animSpeed;

BoneMat matIdentity()
{
    BoneMat m;
    m.r0 = float4(1.0, 0.0, 0.0, 0.0);
    m.r1 = float4(0.0, 1.0, 0.0, 0.0);
    m.r2 = float4(0.0, 0.0, 1.0, 0.0);
    return m;
}

BoneMat matFromRotPos(float3x3 R, float3 t)
{
    BoneMat m;
    m.r0 = float4(R[0].x, R[0].y, R[0].z, t.x);
    m.r1 = float4(R[1].x, R[1].y, R[1].z, t.y);
    m.r2 = float4(R[2].x, R[2].y, R[2].z, t.z);
    return m;
}

BoneMat matMul(BoneMat a, BoneMat b)
{
    BoneMat o;
    o.r0 = float4(
        a.r0.x * b.r0.x + a.r0.y * b.r1.x + a.r0.z * b.r2.x,
        a.r0.x * b.r0.y + a.r0.y * b.r1.y + a.r0.z * b.r2.y,
        a.r0.x * b.r0.z + a.r0.y * b.r1.z + a.r0.z * b.r2.z,
        a.r0.x * b.r0.w + a.r0.y * b.r1.w + a.r0.z * b.r2.w + a.r0.w
    );
    o.r1 = float4(
        a.r1.x * b.r0.x + a.r1.y * b.r1.x + a.r1.z * b.r2.x,
        a.r1.x * b.r0.y + a.r1.y * b.r1.y + a.r1.z * b.r2.y,
        a.r1.x * b.r0.z + a.r1.y * b.r1.z + a.r1.z * b.r2.z,
        a.r1.x * b.r0.w + a.r1.y * b.r1.w + a.r1.z * b.r2.w + a.r1.w
    );
    o.r2 = float4(
        a.r2.x * b.r0.x + a.r2.y * b.r1.x + a.r2.z * b.r2.x,
        a.r2.x * b.r0.y + a.r2.y * b.r1.y + a.r2.z * b.r2.y,
        a.r2.x * b.r0.z + a.r2.y * b.r1.z + a.r2.z * b.r2.z,
        a.r2.x * b.r0.w + a.r2.y * b.r1.w + a.r2.z * b.r2.w + a.r2.w
    );
    return o;
}

float3 matPoint(BoneMat m, float3 p)
{
    return float3(
        dot(m.r0.xyz, p) + m.r0.w,
        dot(m.r1.xyz, p) + m.r1.w,
        dot(m.r2.xyz, p) + m.r2.w
    );
}

float3 matDir(BoneMat m, float3 v)
{
    return float3(
        dot(m.r0.xyz, v),
        dot(m.r1.xyz, v),
        dot(m.r2.xyz, v)
    );
}

/// Local Euler rotation (radians: x pitch, y yaw, z roll) for bone `b` in the current poseMode.
/// Engine axes: +x = char left, -y = up, -z = front.
///   +x pitch: tilts top forward (-z) & legs backward (+z) -> so -x pitch swings leg forward (-z)!
///   +y yaw: turns character right; -y yaw turns character left.
///   +z roll: tilts top right (-x -> +x? wait: rotate3 z: x' = c*x - s*y, y' = s*x + c*y; for y<0 up, +z tilts +x!).
float3 poseAngles(uint b, float t)
{
    // Mode 1: Clean A-Pose rest bind pose (zero rotations)
    if (poseMode == 1u)
        return float3(0.0, 0.0, 0.0);

    // Mode 5: Slow turntable in poised idle stance
    float breath = sin(t * 2.1);
    float sway = sin(t * 1.05);

    if (poseMode == 0u || poseMode == 5u) {
        // Poised Bayonetta / BlazBlue contrapposto idle stance!
        float rootYaw = poseMode == 5u ? t * 0.65 : 0.12;
        if (b == BoneRoot) return float3(0.0, rootYaw, 0.0);
        if (b == BonePelvis) return float3(0.02, -0.16, 0.06);
        if (b == BoneSpine) return float3(-0.04, 0.09, -0.05);
        if (b == BoneChest) return float3(-0.03 + breath * 0.015, 0.10, -0.03);
        if (b == BoneNeck) return float3(0.03, -0.05, 0.02);
        if (b == BoneHead) return float3(0.04 - breath * 0.01, -0.14, -0.04);

        // Natural relaxed arms closer to body (note: rest arm is +19 deg out; +z rotates L arm INWARD toward hip!)
        if (b == BoneShoulderL) return float3(0.0, 0.0, 0.03);
        if (b == BoneUpperArmL) return float3(0.06, 0.10, 0.12 + sway * 0.02);
        if (b == BoneForearmL) return float3(-0.28, 0.0, -0.06);
        if (b == BoneHandL) return float3(0.0, 0.0, 0.10);

        if (b == BoneShoulderR) return float3(0.0, 0.0, -0.03);
        if (b == BoneUpperArmR) return float3(-0.08, -0.12, -0.16 - sway * 0.02);
        if (b == BoneForearmR) return float3(-0.34, 0.12, 0.08);
        if (b == BoneHandR) return float3(0.04, 0.0, -0.08);

        // Weight on right leg, left leg gracefully stepped slightly forward
        if (b == BoneThighL) return float3(-0.14, -0.12, -0.04);
        if (b == BoneShinL) return float3(0.16, 0.0, 0.02);
        if (b == BoneFootL) return float3(-0.02, -0.10, 0.0);

        if (b == BoneThighR) return float3(0.05, 0.10, 0.04);
        if (b == BoneShinR) return float3(0.03, 0.0, -0.03);
        if (b == BoneFootR) return float3(-0.08, 0.08, 0.0);

        // Subtle skirt & hair follow-through
        if (b == BoneSkirtF) return float3(-0.08 + breath * 0.02, 0.0, 0.0);
        if (b == BoneSkirtB) return float3(0.06 - breath * 0.02, 0.0, 0.0);
        if (b == BoneSkirtL) return float3(0.0, 0.0, -0.05);
        if (b == BoneSkirtR) return float3(0.0, 0.0, 0.04);
        if (b == BoneHairBack) return float3(0.06 + sway * 0.04, sway * 0.03, 0.0);
        if (b == BoneHairL) return float3(0.02, 0.0, -0.03 + sway * 0.02);
        if (b == BoneHairR) return float3(0.02, 0.0, 0.03 + sway * 0.02);
        return float3(0.0, 0.0, 0.0);
    }

    if (poseMode == 2u) {
        // Dynamic BlazBlue / Bayonetta Fighter Stance!
        float bob = sin(t * 3.6);
        if (b == BoneRoot) return float3(0.0, 0.56, 0.0);
        if (b == BonePelvis) return float3(0.08, -0.26, 0.05);
        if (b == BoneSpine) return float3(0.06, 0.14, -0.04);
        if (b == BoneChest) return float3(0.04 + bob * 0.02, 0.28, -0.03);
        if (b == BoneNeck) return float3(-0.04, -0.22, 0.03);
        if (b == BoneHead) return float3(-0.04, -0.32, -0.06);

        // Lead left arm: sleek raised guard angled gracefully across body
        if (b == BoneShoulderL) return float3(0.0, 0.0, -0.08);
        if (b == BoneUpperArmL) return float3(-0.52, 0.25, -0.42);
        if (b == BoneForearmL) return float3(-0.92, -0.35, 0.58);
        if (b == BoneHandL) return float3(-0.18, 0.0, -0.18);

        // Rear right arm: poised low-back sweeping counter-balance!
        if (b == BoneShoulderR) return float3(0.0, 0.0, 0.06);
        if (b == BoneUpperArmR) return float3(0.42, -0.30, 0.44);
        if (b == BoneForearmR) return float3(-0.38, 0.15, -0.12);
        if (b == BoneHandR) return float3(0.10, 0.0, 0.16);

        // Wide athletic fighter lunge
        if (b == BoneThighL) return float3(-0.46, -0.18, -0.18);
        if (b == BoneShinL) return float3(0.56, 0.0, 0.06);
        if (b == BoneFootL) return float3(-0.12, 0.0, 0.04);

        if (b == BoneThighR) return float3(0.32, 0.22, 0.20);
        if (b == BoneShinR) return float3(0.34, 0.0, -0.06);
        if (b == BoneFootR) return float3(-0.32, 0.12, 0.0);

        if (b == BoneHairBack) return float3(0.24 + bob * 0.05, 0.0, 0.08);
        if (b == BoneHairL) return float3(0.08, 0.0, -0.06);
        if (b == BoneHairR) return float3(0.08, 0.0, 0.06);
        return float3(0.0, 0.0, 0.0);
    }

    if (poseMode == 3u) {
        // Confident runway/fighter walk cycle
        float w = t * 4.2;
        float sw = sin(w);
        float cw = cos(w);
        if (b == BonePelvis) return float3(0.04, sw * 0.14, cw * 0.05);
        if (b == BoneSpine) return float3(-0.02, -sw * 0.10, -cw * 0.04);
        if (b == BoneChest) return float3(-0.02, -sw * 0.12, -cw * 0.02);
        if (b == BoneHead) return float3(0.02, sw * 0.06, 0.0);

        if (b == BoneUpperArmL) return float3(sw * 0.38, 0.0, 0.10);
        if (b == BoneForearmL) return float3(-0.24 - max(0.0, -sw) * 0.35, 0.0, 0.0);
        if (b == BoneUpperArmR) return float3(-sw * 0.38, 0.0, -0.10);
        if (b == BoneForearmR) return float3(-0.24 - max(0.0, sw) * 0.35, 0.0, 0.0);

        if (b == BoneThighL) return float3(-sw * 0.45 - 0.05, 0.0, -0.03);
        if (b == BoneShinL) return float3(max(0.0, cw) * 0.72 + 0.05, 0.0, 0.0);
        if (b == BoneFootL) return float3(-max(0.0, cw) * 0.25 + sw * 0.12, 0.0, 0.0);

        if (b == BoneThighR) return float3(sw * 0.45 - 0.05, 0.0, 0.03);
        if (b == BoneShinR) return float3(max(0.0, -cw) * 0.72 + 0.05, 0.0, 0.0);
        if (b == BoneFootR) return float3(-max(0.0, -cw) * 0.25 - sw * 0.12, 0.0, 0.0);

        if (b == BoneHairBack) return float3(0.14 + abs(cw) * 0.10, sw * 0.08, 0.0);
        return float3(0.0, 0.0, 0.0);
    }

    // Mode 4: Iconic Bayonetta High Kick pose angled in crisp 3/4 silhouette!
    if (b == BoneRoot) return float3(0.0, 0.88, 0.0);
    if (b == BonePelvis) return float3(0.16, -0.28, 0.32);
    if (b == BoneSpine) return float3(-0.14, 0.14, -0.20);
    if (b == BoneChest) return float3(-0.10, 0.22, -0.16);
    if (b == BoneNeck) return float3(0.04, -0.24, 0.06);
    if (b == BoneHead) return float3(0.04, -0.34, 0.04);

    if (b == BoneUpperArmL) return float3(-0.30, 0.20, -0.92);
    if (b == BoneForearmL) return float3(-0.42, 0.0, 0.18);
    if (b == BoneUpperArmR) return float3(0.28, -0.25, 0.82);
    if (b == BoneForearmR) return float3(-0.48, 0.0, -0.14);

    // Left leg extended high in clean fighter silhouette!
    if (b == BoneThighL) return float3(-1.58, -0.16, -0.28);
    if (b == BoneShinL) return float3(0.06, 0.0, 0.0);
    if (b == BoneFootL) return float3(0.45, 0.0, 0.0);

    // Right standing leg planted firm
    if (b == BoneThighR) return float3(-0.14, 0.20, -0.30);
    if (b == BoneShinR) return float3(0.12, 0.0, 0.0);
    if (b == BoneFootR) return float3(-0.04, 0.0, 0.0);

    if (b == BoneHairBack) return float3(0.34, 0.0, 0.18);
    return float3(0.0, 0.0, 0.0);
}

/// Automatic procedural skirt clearance so legs never poke through the dress in any pose!
float3 resolvedPoseAngles(uint b, float t)
{
    float3 a = poseAngles(b, t);
    if (poseMode == 1u) return a;
    if (b == BoneSkirtF || b == BoneSkirtB || b == BoneSkirtL || b == BoneSkirtR) {
        float3 tL = poseAngles(BoneThighL, t);
        float3 tR = poseAngles(BoneThighR, t);
        if (b == BoneSkirtF) {
            // Negative thigh.x swings leg forward; flare skirt forward past the further-forward thigh!
            float fwd = min(tL.x, tR.x);
            a.x = min(a.x, fwd * 1.05 - 0.12);
            // Subtle side roll if one leg kicks much higher than the other
            a.z += clamp((tL.x - tR.x) * 0.18, -0.35, 0.35);
        } else if (b == BoneSkirtB) {
            float bwd = max(tL.x, tR.x);
            a.x = max(a.x, bwd * 0.95 + 0.08);
        } else if (b == BoneSkirtL) {
            a.z = min(a.z, min(tL.z * 1.25, -abs(tL.x) * 0.56) - 0.08);
            a.x = min(a.x, tL.x * 0.78);
        } else if (b == BoneSkirtR) {
            a.z = max(a.z, max(tR.z * 1.25, abs(tR.x) * 0.56) + 0.08);
            a.x = min(a.x, tR.x * 0.78);
        }
    }
    return a;
}

/// Root offset (drop hips slightly in fighter lunge / walk bob so feet stay grounded!).
float3 posePelvisOffset(float t)
{
    if (poseMode == 1u) return float3(0.0, 0.0, 0.0);
    if (poseMode == 2u) return float3(0.0, 0.105 + sin(t * 3.6) * 0.015, 0.0);
    if (poseMode == 3u) return float3(0.0, 0.045 + abs(sin(t * 4.2)) * 0.025, 0.0);
    if (poseMode == 4u) return float3(0.0, 0.035, 0.0);
    return float3(0.0, 0.014, 0.0);
}

/// Evaluates all 27 bones in hierarchy order, writing skinning matrices + world joint positions.
system mannequin_rig
    once
{
    list BoneMat skin[MaxMannequinBones];
    list BoneMat world[MaxMannequinBones];
    list float4 jointHead[MaxMannequinBones];
    list float4 jointTail[MaxMannequinBones];

    uint boneCount = min(mannequinMeta[0].z, MaxMannequinBones);
    float t = time * animSpeed;
    float3 pelvOff = posePelvisOffset(t);

    for (uint b = 0u; b < boneCount; b++) {
        RigBoneRest br = mannequinBones[b];
        float3x3 R = rotation3(resolvedPoseAngles(b, t));
        float3 localOff = br.head;
        if (br.parent >= 0) {
            RigBoneRest pr = mannequinBones[uint(br.parent)];
            localOff = br.head - pr.head;
        }
        if (b == BonePelvis)
            localOff += pelvOff;

        BoneMat localM = matFromRotPos(R, localOff);
        BoneMat worldM = br.parent >= 0 ? matMul(world[uint(br.parent)], localM) : localM;
        world[b] = worldM;

        // Skin matrix = worldM * inv(restTranslation(br.head))
        BoneMat invRest = matIdentity();
        invRest.r0.w = -br.head.x;
        invRest.r1.w = -br.head.y;
        invRest.r2.w = -br.head.z;
        skin[b] = matMul(worldM, invRest);

        jointHead[b] = float4(matPoint(worldM, float3(0.0, 0.0, 0.0)), float(br.parent));
        jointTail[b] = float4(matPoint(worldM, br.tail - br.head), 1.0);
    }
}

/// GPU 4-bone linear blend skinning over every vertex of the mannequin.
system mannequin_skin
    after mannequin_rig
    each i < MaxMannequinVerts
{
    list SkinnedVert verts[MaxMannequinVerts];
    uint count = min(mannequinMeta[0].x, MaxMannequinVerts);
    if (i >= count) return;

    RigVert rv = mannequinVerts[i];
    float3 pRest = rv.posMat.xyz;
    float3 nRest = rv.normShade.xyz;

    float3 pOut = float3(0.0, 0.0, 0.0);
    float3 nOut = float3(0.0, 0.0, 0.0);

    if (rv.weights.x > 0.0) {
        BoneMat m = mannequin_rig.skin[rv.bones.x];
        pOut += matPoint(m, pRest) * rv.weights.x;
        nOut += matDir(m, nRest) * rv.weights.x;
    }
    if (rv.weights.y > 0.0) {
        BoneMat m = mannequin_rig.skin[rv.bones.y];
        pOut += matPoint(m, pRest) * rv.weights.y;
        nOut += matDir(m, nRest) * rv.weights.y;
    }
    if (rv.weights.z > 0.0) {
        BoneMat m = mannequin_rig.skin[rv.bones.z];
        pOut += matPoint(m, pRest) * rv.weights.z;
        nOut += matDir(m, nRest) * rv.weights.z;
    }
    if (rv.weights.w > 0.0) {
        BoneMat m = mannequin_rig.skin[rv.bones.w];
        pOut += matPoint(m, pRest) * rv.weights.w;
        nOut += matDir(m, nRest) * rv.weights.w;
    }

    SkinnedVert sv;
    sv.posMat = float4(pOut, rv.posMat.w);
    sv.normShade = float4(normalize(nOut), rv.normShade.w);
    sv.uvParam = rv.uvParam;
    verts[i] = sv;
}
