using System.Collections.Generic;
using Xanadu.Logic.Animator.Starter;
using Xanadu.Model.Animation;

namespace Xanadu.Logic.Animator;

/// <summary>
/// The rig the animator starts on when there is no file yet: a stylised
/// swordswoman in a crimson long coat, drawn in hard cel shading with a dark
/// line, built as a 2.5D turntable so she turns all the way round. Her bones
/// use the canonical names (<see cref="RigCanonicalBones"/>), so the body-angle
/// dials, framed mode and pose tools all work on her. Clips: <c>turn</c>, a
/// full turnaround, <c>idle</c>, a three-quarter stance breathing, and the
/// game's moves (<see cref="StarterMoves"/>): she is the player's puppet.
/// </summary>
public static class AnimatorDefaultPackage
{
    private const float ArmSplay = 0.13f;
    private const float HipHeight = -158f;
    private const float IdleTurn = 0.62f;

    public static RigPackage Create()
    {
        var package = new RigPackage();
        AddSkeleton(package);

        var turntable = new StarterTurntable(package);
        StarterCoat.Add(turntable);
        StarterLimbs.Add(turntable);
        StarterBody.Add(turntable);
        StarterHead.Add(turntable);
        turntable.Build(0f);

        List<TurnBoneTrack> turning = TurnTracks();
        package.Clips.Add(turntable.Bake("turn", 4.8f, 72, loop: true, time => time / 4.8f * MathF.Tau, turning));

        // A fighter's stance: feet apart, weight sunk, elbows loose, breathing.
        var idle = turning.FindAll(track => track.Property != RigChannelProperty.Rotation);
        idle.AddRange(
        [
            new(RigCanonicalBones.Hips, RigChannelProperty.TranslationY, (_, time) => HipHeight + 4f + 1.6f * Breath(time)),
            new(RigCanonicalBones.Torso, RigChannelProperty.Rotation, (_, time) => -0.03f - 0.012f * Breath(time)),
            new(RigCanonicalBones.Head, RigChannelProperty.Rotation, (_, time) => 0.05f + 0.02f * Breath(time)),
            new(RigCanonicalBones.ShoulderL, RigChannelProperty.Rotation, (_, time) => 0.22f + 0.03f * Breath(time)),
            new(RigCanonicalBones.ArmL, RigChannelProperty.Rotation, (_, _) => -0.45f),
            new(RigCanonicalBones.ShoulderR, RigChannelProperty.Rotation, (_, time) => -0.16f - 0.03f * Breath(time)),
            new(RigCanonicalBones.ArmR, RigChannelProperty.Rotation, (_, _) => 0.3f),
            new(RigCanonicalBones.HipL, RigChannelProperty.Rotation, (_, _) => 0.16f),
            new(RigCanonicalBones.LegL, RigChannelProperty.Rotation, (_, _) => -0.12f),
            new(RigCanonicalBones.FootL, RigChannelProperty.Rotation, (_, _) => -0.04f),
            new(RigCanonicalBones.HipR, RigChannelProperty.Rotation, (_, _) => -0.12f),
            new(RigCanonicalBones.LegR, RigChannelProperty.Rotation, (_, _) => 0.05f),
            new(RigCanonicalBones.FootR, RigChannelProperty.Rotation, (_, _) => 0.07f),
        ]);
        package.Clips.Add(turntable.Bake("idle", 2.4f, 12, loop: true, _ => IdleTurn, idle));
        StarterMoves.Add(turntable, package, turning);
        return package;
    }

    /// <summary>The idle's breath: 0 to 1 and back over its 2.4 seconds.</summary>
    private static float Breath(float time) => 0.5f - 0.5f * MathF.Cos(time / 2.4f * MathF.Tau);

    /// <summary>Shoulders and hips swing round the body's axis as it turns, the arms' splay foreshortening with them.</summary>
    private static List<TurnBoneTrack> TurnTracks()
    {
        float Splay(float theta) => MathF.Atan2(MathF.Sin(ArmSplay) * MathF.Cos(theta), MathF.Cos(ArmSplay));
        return
        [
            new(RigCanonicalBones.ShoulderL, RigChannelProperty.TranslationX, (theta, _) => -StarterLimbs.ShoulderSpan * MathF.Cos(theta)),
            new(RigCanonicalBones.ShoulderR, RigChannelProperty.TranslationX, (theta, _) => StarterLimbs.ShoulderSpan * MathF.Cos(theta)),
            new(RigCanonicalBones.ShoulderL, RigChannelProperty.Rotation, (theta, _) => Splay(theta)),
            new(RigCanonicalBones.ShoulderR, RigChannelProperty.Rotation, (theta, _) => -Splay(theta)),
            new(RigCanonicalBones.HipL, RigChannelProperty.TranslationX, (theta, _) => -StarterLimbs.HipSpan * MathF.Cos(theta)),
            new(RigCanonicalBones.HipR, RigChannelProperty.TranslationX, (theta, _) => StarterLimbs.HipSpan * MathF.Cos(theta)),
        ];
    }

    private static void AddSkeleton(RigPackage package)
    {
        int hips = AddBone(package, RigCanonicalBones.Hips, -1, new Vector2(0f, HipHeight), move: true);
        int torso = AddBone(package, RigCanonicalBones.Torso, hips, new Vector2(0f, -8f));
        AddBone(package, RigCanonicalBones.Head, torso, new Vector2(0f, -112f), tip: new Vector2(0f, -60f));
        foreach (int side in (ReadOnlySpan<int>)[-1, 1])
        {
            bool left = side < 0;
            int shoulder = AddBone(package, left ? RigCanonicalBones.ShoulderL : RigCanonicalBones.ShoulderR, torso,
                new Vector2(side * StarterLimbs.ShoulderSpan, -100f), move: true, rotation: -side * ArmSplay);
            int arm = AddBone(package, left ? RigCanonicalBones.ArmL : RigCanonicalBones.ArmR, shoulder, new Vector2(0f, 52f), bend: -side);
            AddBone(package, left ? RigCanonicalBones.HandL : RigCanonicalBones.HandR, arm, new Vector2(0f, 50f), tip: new Vector2(0f, 16f));

            int hip = AddBone(package, left ? RigCanonicalBones.HipL : RigCanonicalBones.HipR, hips,
                new Vector2(side * StarterLimbs.HipSpan, 6f), move: true);
            int leg = AddBone(package, left ? RigCanonicalBones.LegL : RigCanonicalBones.LegR, hip, new Vector2(0f, 75f), bend: -side);
            AddBone(package, left ? RigCanonicalBones.FootL : RigCanonicalBones.FootR, leg, new Vector2(0f, 75f), tip: new Vector2(side * -16f, 0f));
        }
    }

    private static int AddBone(RigPackage package, string id, int parent, Vector2 offset,
        bool move = false, int bend = 0, Vector2 tip = default, float rotation = 0f)
    {
        package.Skeleton.Bones.Add(new RigBone
        {
            Id = id,
            Parent = parent,
            Rest = new Transform2D(rotation, offset),
            AllowTranslation = move,
            Bend = bend,
            Tip = tip,
        });
        return package.Skeleton.Bones.Count - 1;
    }
}
