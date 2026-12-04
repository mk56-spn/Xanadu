using System.Collections.Generic;
using Xanadu.Model.Animation;

namespace Xanadu.Logic.Animator.Starter;

/// <summary>
/// The clips the game plays the starter character by: <c>stand</c>, <c>run</c>,
/// <c>air</c>, <c>dash</c> and <c>hang</c> (from an orb). All are baked at one
/// three-quarter turn facing screen right (<see cref="GameTurn"/>); the game
/// mirrors the whole rig to face left. A stance on the ground plants its
/// lowest foot on the floor, so bent knees lower the hips by themselves.
/// </summary>
internal static class StarterMoves
{
    /// <summary>The turn every game clip is baked at: three-quarter, leaning to profile, facing right.</summary>
    private const float GameTurn = 0.95f;

    /// <summary>Hip joint below the hips bone, and thigh and shin lengths (<see cref="AnimatorDefaultPackage"/>'s skeleton).</summary>
    private const float HipDrop = 6f, Thigh = 75f, Shin = 75f;

    /// <summary>Where the ankle sits above the floor when the legs hang straight from the rest hips.</summary>
    private const float AnkleLift = 2f;

    public static void Add(StarterTurntable turntable, RigPackage package, List<TurnBoneTrack> turning)
    {
        List<TurnBoneTrack> slide = turning.FindAll(track => track.Property != RigChannelProperty.Rotation);
        package.Clips.Add(Bake(turntable, slide, "stand", 2.4f, 12, Stand));
        package.Clips.Add(Bake(turntable, slide, "run", 0.52f, 16, Run));
        package.Clips.Add(Bake(turntable, slide, "air", 0.9f, 9, Air));
        package.Clips.Add(Bake(turntable, slide, "dash", 0.24f, 4, Dash));
        package.Clips.Add(Bake(turntable, slide, "hang", 1.4f, 14, Hang));
    }

    /// <summary>Weight on the back foot, hands loose and low, breathing.</summary>
    private static Stance Stand(float time)
    {
        float b = Wave(time, 2.4f);
        return new Stance
        {
            Torso = 0.04f + 0.012f * b, Head = -0.04f - 0.015f * b,
            ShoulderL = 0.1f + 0.03f * b, ArmL = -0.4f,
            ShoulderR = 0.22f + 0.03f * b, ArmR = -0.3f,
            HipL = -0.16f, LegL = 0.14f + 0.04f * b, FootL = 0.02f,
            HipR = 0.14f, LegR = 0.1f + 0.04f * b, FootR = -0.04f,
        };
    }

    /// <summary>A sprint: leaning in, knees driving high, elbows bent and pumping against the legs.</summary>
    private static Stance Run(float time)
    {
        float p = time / 0.52f * MathF.Tau;
        (float s, float c) = MathF.SinCos(p);
        return new Stance
        {
            Torso = 0.2f + 0.03f * MathF.Cos(2f * p), Head = -0.16f - 0.02f * MathF.Cos(2f * p),
            ShoulderL = 0.75f * s, ArmL = -1.25f - 0.2f * MathF.Max(0f, -s),
            ShoulderR = -0.75f * s, ArmR = -1.25f - 0.2f * MathF.Max(0f, s),
            HipL = -0.6f * s - 0.12f, LegL = Knee(c), FootL = -0.25f * MathF.Max(0f, c),
            HipR = 0.6f * s - 0.12f, LegR = Knee(-c), FootR = -0.25f * MathF.Max(0f, -c),
        };

        // The knee folds as the leg swings through, and straightens to push off.
        static float Knee(float swing) => 0.22f + 1.2f * MathF.Max(0f, swing);
    }

    /// <summary>A tucked jump: the near knee up, the far leg trailing, arms out for balance.</summary>
    private static Stance Air(float time)
    {
        float w = Wave(time, 0.9f);
        return new Stance
        {
            Torso = 0.08f, Head = -0.1f,
            ShoulderL = -0.95f - 0.08f * w, ArmL = -0.55f,
            ShoulderR = 1.05f + 0.08f * w, ArmR = -0.5f,
            HipL = -1.0f - 0.05f * w, LegL = 1.45f, FootL = -0.2f,
            HipR = 0.3f + 0.05f * w, LegR = 0.95f, FootR = -0.3f,
            Hips = -170f, Planted = false,
        };
    }

    /// <summary>A lunge: body flat out ahead, arms swept back, legs trailing.</summary>
    private static Stance Dash(float time)
    {
        float w = Wave(time, 0.24f);
        return new Stance
        {
            Torso = 0.55f, Head = -0.4f,
            ShoulderL = 1.35f + 0.05f * w, ArmL = -0.15f,
            ShoulderR = 1.55f + 0.05f * w, ArmR = -0.1f,
            HipL = -0.4f, LegL = 0.95f, FootL = -0.3f,
            HipR = 0.65f, LegR = 0.55f, FootR = -0.35f,
            Hips = -150f, Planted = false,
        };
    }

    /// <summary>Hanging from both hands overhead, legs dangling and swinging a little.</summary>
    private static Stance Hang(float time)
    {
        float s = MathF.Sin(time / 1.4f * MathF.Tau);
        return new Stance
        {
            Torso = -0.04f + 0.04f * s, Head = 0.12f,
            ShoulderL = -(MathF.PI - 0.22f) - 0.04f * s, ArmL = 0.06f,
            ShoulderR = -(MathF.PI - 0.06f) - 0.04f * s, ArmR = 0.04f,
            HipL = -0.2f + 0.1f * s, LegL = 0.3f, FootL = 0.35f,
            HipR = 0.08f + 0.1f * s, LegR = 0.45f, FootR = 0.4f,
            Hips = -158f, Planted = false,
        };
    }

    /// <summary>0 to 1 and back over <paramref name="period"/> seconds.</summary>
    private static float Wave(float time, float period) => 0.5f - 0.5f * MathF.Cos(time / period * MathF.Tau);

    private static RigClip Bake(StarterTurntable turntable, List<TurnBoneTrack> slide, string id, float duration, int samples, Func<float, Stance> pose)
    {
        var tracks = new List<TurnBoneTrack>(slide)
        {
            new(RigCanonicalBones.Hips, RigChannelProperty.TranslationY, (_, time) => pose(time).HipsY),
        };
        foreach ((string bone, Func<Stance, float> angle) in Joints)
            tracks.Add(new TurnBoneTrack(bone, RigChannelProperty.Rotation, (_, time) => angle(pose(time))));
        return turntable.Bake(id, duration, samples, loop: true, _ => GameTurn, tracks);
    }

    private static readonly (string Bone, Func<Stance, float> Angle)[] Joints =
    [
        (RigCanonicalBones.Torso, s => s.Torso),
        (RigCanonicalBones.Head, s => s.Head),
        (RigCanonicalBones.ShoulderL, s => s.ShoulderL),
        (RigCanonicalBones.ArmL, s => s.ArmL),
        (RigCanonicalBones.ShoulderR, s => s.ShoulderR),
        (RigCanonicalBones.ArmR, s => s.ArmR),
        (RigCanonicalBones.HipL, s => s.HipL),
        (RigCanonicalBones.LegL, s => s.LegL),
        (RigCanonicalBones.FootL, s => s.FootL),
        (RigCanonicalBones.HipR, s => s.HipR),
        (RigCanonicalBones.LegR, s => s.LegR),
        (RigCanonicalBones.FootR, s => s.FootR),
    ];

    /// <summary>
    /// One pose: each joint's angle (positive turns a limb's far end back, to
    /// screen left, as the character faces right) and where the hips sit.
    /// </summary>
    private readonly record struct Stance()
    {
        public float Torso { get; init; }
        public float Head { get; init; }
        public float ShoulderL { get; init; }
        public float ArmL { get; init; }
        public float ShoulderR { get; init; }
        public float ArmR { get; init; }
        public float HipL { get; init; }
        public float LegL { get; init; }
        public float FootL { get; init; }
        public float HipR { get; init; }
        public float LegR { get; init; }
        public float FootR { get; init; }

        /// <summary>Hips height when not planted.</summary>
        public float Hips { get; init; }

        /// <summary>On the ground: the hips sit so the lowest ankle touches the floor.</summary>
        public bool Planted { get; init; } = true;

        public float HipsY => Planted ? -(HipDrop + MathF.Max(Reach(HipL, LegL), Reach(HipR, LegR)) + AnkleLift) : Hips;

        private static float Reach(float thigh, float knee) => Thigh * MathF.Cos(thigh) + Shin * MathF.Cos(thigh + knee);
    }
}
