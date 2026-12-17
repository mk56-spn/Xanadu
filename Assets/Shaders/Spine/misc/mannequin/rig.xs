module misc.mannequin.rig;
use misc.mannequin.data;
use misc.mannequin.platformer;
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

        // Natural relaxed arms poised gracefully clear of the flared skirt so split fingers read cleanly
        if (b == BoneShoulderL) return float3(0.0, 0.0, 0.02);
        if (b == BoneUpperArmL) return float3(0.06, 0.10, 0.06 + sway * 0.02);
        if (b == BoneForearmL) return float3(-0.28, 0.0, -0.07);
        if (b == BoneHandL) return float3(0.0, 0.0, -0.05);

        if (b == BoneShoulderR) return float3(0.0, 0.0, -0.02);
        if (b == BoneUpperArmR) return float3(-0.08, -0.12, -0.09 - sway * 0.02);
        if (b == BoneForearmR) return float3(-0.34, 0.12, 0.08);
        if (b == BoneHandR) return float3(0.04, 0.0, 0.05);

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

/// Blended 2D platformer animation state machine:
///   Idle <-> Run/Sprint <-> Jump Rise / Double-Jump Tuck / Fall <-> Land Squash <-> Crouch <-> Fighter Kick!
float3 platformerPoseAngles(uint b, PlatformerState ps, float t)
{
    float vx = ps.posVel.z;
    float vy = ps.posVel.w;
    float speed = abs(vx);
    float runCycle = ps.anim.z;
    float runBlend = ps.anim.w;
    float landT = ps.timers.z;
    float atkT = ps.timers.w;
    bool grounded = ps.state.x > 0.5;
    float jumpsLeft = ps.state.y;
    float crouch = ps.state.z;

    if (b == BoneRoot)
        return float3(0.0, ps.anim.y, 0.0);

    float breath = sin(t * 2.2);
    float sway = sin(t * 1.15);
    float sw = sin(runCycle);
    float cw = cos(runCycle);
    float sprintAmt = saturate((speed - 4.4) / 2.2);

    // 1. Poised idle stance (facing 3/4 side-scroller direction)
    float3 idle = float3(0.0, 0.0, 0.0);
    if (b == BonePelvis)    idle = float3(0.02, -0.10, 0.02);
    if (b == BoneSpine)     idle = float3(-0.02, 0.06, -0.02);
    if (b == BoneChest)     idle = float3(-0.02 + breath * 0.015, 0.06, -0.01);
    if (b == BoneNeck)      idle = float3(0.02, -0.04, 0.01);
    if (b == BoneHead)      idle = float3(0.03 - breath * 0.01, -0.08, -0.02);
    if (b == BoneUpperArmL) idle = float3(0.08, 0.08, 0.05 + sway * 0.02);
    if (b == BoneForearmL)  idle = float3(-0.34, 0.0, -0.05);
    if (b == BoneHandL)     idle = float3(0.0, 0.0, -0.04);
    if (b == BoneUpperArmR) idle = float3(-0.10, -0.08, -0.07 - sway * 0.02);
    if (b == BoneForearmR)  idle = float3(-0.38, 0.08, 0.05);
    if (b == BoneHandR)     idle = float3(0.04, 0.0, 0.04);
    if (b == BoneThighL)    idle = float3(-0.12, -0.06, -0.03);
    if (b == BoneShinL)     idle = float3(0.14, 0.0, 0.01);
    if (b == BoneFootL)     idle = float3(-0.02, 0.0, 0.0);
    if (b == BoneThighR)    idle = float3(0.06, 0.06, 0.03);
    if (b == BoneShinR)     idle = float3(0.04, 0.0, -0.01);
    if (b == BoneFootR)     idle = float3(-0.06, 0.0, 0.0);

    // 2. Athletic Run / Sprint cycle
    float3 run = float3(0.0, 0.0, 0.0);
    float lean = 0.14 + sprintAmt * 0.12;
    float stride = 0.68 + sprintAmt * 0.18;
    float armSwing = 0.72 + sprintAmt * 0.22;
    if (b == BonePelvis)    run = float3(lean * 0.45, sw * 0.18, cw * 0.05);
    if (b == BoneSpine)     run = float3(lean * 0.40, -sw * 0.14, -cw * 0.04);
    if (b == BoneChest)     run = float3(lean * 0.30, -sw * 0.18, -cw * 0.03);
    if (b == BoneNeck)      run = float3(-lean * 0.45, sw * 0.06, 0.0);
    if (b == BoneHead)      run = float3(-lean * 0.55, sw * 0.08, 0.0);
    if (b == BoneUpperArmL) run = float3(sw * armSwing + 0.08, 0.0, 0.08);
    if (b == BoneForearmL)  run = float3(-0.78 - max(0.0, -sw) * 0.55, 0.0, -0.06);
    if (b == BoneUpperArmR) run = float3(-sw * armSwing + 0.08, 0.0, -0.08);
    if (b == BoneForearmR)  run = float3(-0.78 - max(0.0, sw) * 0.55, 0.0, 0.06);
    if (b == BoneThighL)    run = float3(-sw * stride - 0.10, 0.0, -0.02);
    if (b == BoneShinL)     run = float3(max(0.0, cw) * 1.15 + max(0.0, sw) * 0.35 + 0.08, 0.0, 0.0);
    if (b == BoneFootL)     run = float3(-max(0.0, cw) * 0.32 + sw * 0.18, 0.0, 0.0);
    if (b == BoneThighR)    run = float3(sw * stride - 0.10, 0.0, 0.02);
    if (b == BoneShinR)     run = float3(max(0.0, -cw) * 1.15 + max(0.0, -sw) * 0.35 + 0.08, 0.0, 0.0);
    if (b == BoneFootR)     run = float3(-max(0.0, -cw) * 0.32 - sw * 0.18, 0.0, 0.0);

    float3 a = lerp(idle, run, runBlend);

    // 3. Crouch pose (grounded low athletic tuck)
    if (crouch > 0.01) {
        float3 cr = float3(0.0, 0.0, 0.0);
        if (b == BonePelvis)    cr = float3(0.24, -0.10, 0.0);
        if (b == BoneSpine)     cr = float3(0.22, 0.06, 0.0);
        if (b == BoneChest)     cr = float3(0.16, 0.08, 0.0);
        if (b == BoneNeck)      cr = float3(-0.22, 0.0, 0.0);
        if (b == BoneHead)      cr = float3(-0.32, -0.06, 0.0);
        if (b == BoneUpperArmL) cr = float3(-0.30, 0.15, -0.18);
        if (b == BoneForearmL)  cr = float3(-0.85, 0.0, 0.12);
        if (b == BoneUpperArmR) cr = float3(0.24, -0.10, 0.14);
        if (b == BoneForearmR)  cr = float3(-0.62, 0.0, -0.10);
        if (b == BoneThighL)    cr = float3(-1.18, -0.10, -0.08);
        if (b == BoneShinL)     cr = float3(1.88, 0.0, 0.04);
        if (b == BoneFootL)     cr = float3(-0.62, 0.0, 0.0);
        if (b == BoneThighR)    cr = float3(-0.98, 0.10, 0.08);
        if (b == BoneShinR)     cr = float3(1.66, 0.0, -0.04);
        if (b == BoneFootR)     cr = float3(-0.56, 0.0, 0.0);
        a = lerp(a, cr, crouch);
    }

    // 4. Landing squash recovery
    if (grounded && landT > 0.0) {
        float sq = sin(saturate(landT / 0.18) * 3.14159265);
        if (b == BonePelvis)    a += float3(0.16, 0.0, 0.0) * sq;
        if (b == BoneSpine)     a += float3(0.14, 0.0, 0.0) * sq;
        if (b == BoneHead)      a += float3(-0.22, 0.0, 0.0) * sq;
        if (b == BoneUpperArmL) a += float3(0.20, 0.0, -0.28) * sq;
        if (b == BoneUpperArmR) a += float3(0.20, 0.0, 0.28) * sq;
        if (b == BoneThighL)    a += float3(-0.52, 0.0, -0.04) * sq;
        if (b == BoneShinL)     a += float3(0.95, 0.0, 0.0) * sq;
        if (b == BoneFootL)     a += float3(-0.35, 0.0, 0.0) * sq;
        if (b == BoneThighR)    a += float3(-0.46, 0.0, 0.04) * sq;
        if (b == BoneShinR)     a += float3(0.86, 0.0, 0.0) * sq;
        if (b == BoneFootR)     a += float3(-0.32, 0.0, 0.0) * sq;
    }

    // 5. Airborne Jump Rise / Double-Jump Tuck / Fall
    if (!grounded) {
        float fallT = smoothstep(-2.4, 3.2, vy); // 0 = rising, 1 = falling
        bool dblJump = jumpsLeft < 0.5 && vy < 0.8;

        // Rising launch pose: lead knee tucked high, trailing leg extended, arms swept gracefully
        float3 rise = float3(0.0, 0.0, 0.0);
        if (b == BonePelvis)    rise = float3(-0.08, -0.14, 0.0);
        if (b == BoneSpine)     rise = float3(-0.08, 0.08, 0.0);
        if (b == BoneChest)     rise = float3(-0.06, 0.10, 0.0);
        if (b == BoneHead)      rise = float3(0.10, -0.06, 0.0);
        if (b == BoneUpperArmL) rise = float3(-0.58, 0.12, -0.35);
        if (b == BoneForearmL)  rise = float3(-0.62, 0.0, 0.10);
        if (b == BoneUpperArmR) rise = float3(0.42, -0.10, 0.30);
        if (b == BoneForearmR)  rise = float3(-0.48, 0.0, -0.08);
        if (b == BoneThighL)    rise = float3(dblJump ? -1.32 : -0.96, -0.08, -0.06);
        if (b == BoneShinL)     rise = float3(dblJump ? 1.78 : 1.32, 0.0, 0.0);
        if (b == BoneFootL)     rise = float3(0.32, 0.0, 0.0);
        if (b == BoneThighR)    rise = float3(dblJump ? -0.58 : 0.24, 0.06, 0.05);
        if (b == BoneShinR)     rise = float3(dblJump ? 1.25 : 0.42, 0.0, 0.0);
        if (b == BoneFootR)     rise = float3(0.45, 0.0, 0.0);

        // Falling pose: expressive arms out for balance, legs poised to catch the platform
        float3 fall = float3(0.0, 0.0, 0.0);
        if (b == BonePelvis)    fall = float3(0.08, -0.08, 0.0);
        if (b == BoneSpine)     fall = float3(0.06, 0.06, 0.0);
        if (b == BoneChest)     fall = float3(0.04, 0.06, 0.0);
        if (b == BoneHead)      fall = float3(0.14, -0.05, 0.0);
        if (b == BoneUpperArmL) fall = float3(-0.22, 0.10, -0.68);
        if (b == BoneForearmL)  fall = float3(-0.36, 0.0, 0.12);
        if (b == BoneUpperArmR) fall = float3(-0.14, -0.10, 0.62);
        if (b == BoneForearmR)  fall = float3(-0.42, 0.0, -0.10);
        if (b == BoneThighL)    fall = float3(-0.42, -0.06, -0.06);
        if (b == BoneShinL)     fall = float3(0.72, 0.0, 0.0);
        if (b == BoneFootL)     fall = float3(0.22, 0.0, 0.0);
        if (b == BoneThighR)    fall = float3(-0.14, 0.06, 0.06);
        if (b == BoneShinR)     fall = float3(0.46, 0.0, 0.0);
        if (b == BoneFootR)     fall = float3(0.32, 0.0, 0.0);

        a = lerp(rise, fall, fallT);
    }

    // 6. Snappy Fighter High-Kick Flourish (J/K/Z/X — works grounded or mid-air!)
    if (atkT > 0.0) {
        float phase = 1.0 - saturate(atkT / 0.36);
        float kEnv = sin(smoothstep(0.0, 0.35, phase) * 1.5707963) * (1.0 - smoothstep(0.55, 1.0, phase));
        float3 kick = a;
        if (b == BonePelvis)    kick = float3(0.12, -0.26, 0.24);
        if (b == BoneSpine)     kick = float3(-0.14, 0.16, -0.16);
        if (b == BoneChest)     kick = float3(-0.12, 0.22, -0.12);
        if (b == BoneHead)      kick = float3(0.06, -0.22, 0.04);
        if (b == BoneUpperArmL) kick = float3(-0.34, 0.18, -0.78);
        if (b == BoneForearmL)  kick = float3(-0.56, 0.0, 0.16);
        if (b == BoneUpperArmR) kick = float3(0.32, -0.22, 0.72);
        if (b == BoneForearmR)  kick = float3(-0.52, 0.0, -0.14);
        if (b == BoneThighL)    kick = float3(-1.52, -0.14, -0.22);
        if (b == BoneShinL)     kick = float3(0.08, 0.0, 0.0);
        if (b == BoneFootL)     kick = float3(0.48, 0.0, 0.0);
        a = lerp(a, kick, kEnv);
    }

    // 7. Secondary Hair & Skirt Physics driven by live horizontal & vertical velocity!
    float windBack = clamp(speed * 0.095, 0.0, 0.52);
    float windUp   = clamp(vy * 0.075, -0.22, 0.62);
    if (b == BoneHairBack) return float3(0.08 + windBack + windUp + breath * 0.02, sway * 0.03, 0.0);
    if (b == BoneHairL)    return float3(0.04 + windBack * 0.65 + windUp * 0.55, 0.0, -0.04 - windUp * 0.28);
    if (b == BoneHairR)    return float3(0.04 + windBack * 0.65 + windUp * 0.55, 0.0,  0.04 + windUp * 0.28);
    if (b == BoneSkirtF)   return float3(-0.08 - max(0.0, windUp) * 0.45, 0.0, 0.0);
    if (b == BoneSkirtB)   return float3(0.08 + windBack * 0.75 + max(0.0, windUp) * 0.55, 0.0, 0.0);
    if (b == BoneSkirtL)   return float3(0.0, 0.0, -0.06 - max(0.0, windUp) * 0.42);
    if (b == BoneSkirtR)   return float3(0.0, 0.0,  0.06 + max(0.0, windUp) * 0.42);

    return a;
}

/// Evaluates raw pose angles for either Platformer or Studio Showcase mode.
float3 activePoseAngles(uint b, PlatformerState ps, float t)
{
    return sceneMode == 0u ? platformerPoseAngles(b, ps, t) : poseAngles(b, t);
}

/// Automatic procedural skirt clearance so legs never poke through the dress in any pose!
float3 resolvedPoseAngles(uint b, PlatformerState ps, float t)
{
    float3 a = activePoseAngles(b, ps, t);
    if (sceneMode != 0u && poseMode == 1u) return a;
    if (b == BoneSkirtF || b == BoneSkirtB || b == BoneSkirtL || b == BoneSkirtR) {
        float3 tL = activePoseAngles(BoneThighL, ps, t);
        float3 tR = activePoseAngles(BoneThighR, ps, t);
        if (b == BoneSkirtF) {
            float fwd = min(tL.x, tR.x);
            a.x = min(a.x, fwd * 1.05 - 0.12);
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

/// Leg length scale (0.85 = 15% shorter legs) and resulting vertical hip drop so feet stay planted on y = 0.
public const float LegLengthScale = 0.85;
public const float LegHeightDrop  = (1.040 - 0.086) * (1.0 - LegLengthScale); // 0.1431 m

/// Pelvis vertical offset for Platformer mode (run bounce, crouch drop, land squash).
float3 platformerPelvisOffset(PlatformerState ps)
{
    bool grounded = ps.state.x > 0.5;
    float runBlend = ps.anim.w;
    float runBounce = grounded ? (0.042 + abs(sin(ps.anim.z)) * 0.032) * runBlend : 0.0;
    float crouchDrop = ps.state.z * 0.28;
    float landSq = grounded && ps.timers.z > 0.0 ? sin(saturate(ps.timers.z / 0.18) * 3.14159265) * 0.11 : 0.0;
    float idleDrop = grounded ? 0.012 : 0.0;
    return float3(0.0, (idleDrop + runBounce + crouchDrop + landSq) * LegLengthScale, 0.0);
}

/// Root offset (drop hips slightly in fighter lunge / walk bob so feet stay grounded!).
float3 posePelvisOffset(float t)
{
    if (poseMode == 1u) return float3(0.0, 0.0, 0.0);
    if (poseMode == 2u) return float3(0.0, (0.105 + sin(t * 3.6) * 0.015) * LegLengthScale, 0.0);
    if (poseMode == 3u) return float3(0.0, (0.045 + abs(sin(t * 4.2)) * 0.025) * LegLengthScale, 0.0);
    if (poseMode == 4u) return float3(0.0, 0.035 * LegLengthScale, 0.0);
    return float3(0.0, 0.014 * LegLengthScale, 0.0);
}

/// Evaluates all 27 bones in hierarchy order, writing skinning matrices + world joint positions.
system mannequin_rig
    after platformer_sim
    once
{
    list BoneMat skin[MaxMannequinBones];
    list BoneMat world[MaxMannequinBones];
    list float4 jointHead[MaxMannequinBones];
    list float4 jointTail[MaxMannequinBones];

    uint boneCount = min(mannequinMeta[0].z, MaxMannequinBones);
    float t = time * animSpeed;
    PlatformerState ps = platformer_sim.state[0];
    float3 pelvOff = sceneMode == 0u ? platformerPelvisOffset(ps) : posePelvisOffset(t);
    float3 rootPos = sceneMode == 0u ? float3(ps.posVel.x, ps.posVel.y, 0.0) : float3(0.0, 0.0, 0.0);

    for (uint b = 0u; b < boneCount; b++) {
        RigBoneRest br = mannequinBones[b];
        float3x3 R = rotation3(resolvedPoseAngles(b, ps, t));
        float3 localOff = br.head;
        if (br.parent >= 0) {
            RigBoneRest pr = mannequinBones[uint(br.parent)];
            localOff = br.head - pr.head;
        }
        if (b == BoneRoot)
            localOff += rootPos;
        if (b == BonePelvis)
            localOff += pelvOff + float3(0.0, LegHeightDrop, 0.0);
        // Shorten thigh->shin and shin->foot joint spans along Y so knees, ankles, and feet stay seamless & grounded!
        if (b == BoneShinL || b == BoneShinR || b == BoneFootL || b == BoneFootR)
            localOff.y *= LegLengthScale;

        BoneMat localM = matFromRotPos(R, localOff);
        BoneMat worldM = br.parent >= 0 ? matMul(world[uint(br.parent)], localM) : localM;
        world[b] = worldM;

        // Skin matrix = worldM * scaleY(yScale) * inv(restTranslation(br.head))
        bool isLegSeg = (b == BoneThighL || b == BoneThighR || b == BoneShinL || b == BoneShinR);
        float yScale = isLegSeg ? LegLengthScale : 1.0;
        BoneMat invRest = matIdentity();
        invRest.r0.w = -br.head.x;
        invRest.r1.y = yScale;
        invRest.r1.w = -br.head.y * yScale;
        invRest.r2.w = -br.head.z;
        skin[b] = matMul(worldM, invRest);

        float3 tailOff = br.tail - br.head;
        tailOff.y *= yScale;
        jointHead[b] = float4(matPoint(worldM, float3(0.0, 0.0, 0.0)), float(br.parent));
        jointTail[b] = float4(matPoint(worldM, tailOff), 1.0);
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
