using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Logic.Animator;
using Xanadu.Model.Animation;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;

namespace Xanadu.Logic.Characters;

/// <summary>
/// Poses the player's puppet, the animator's character (<see cref="AnimatorDefaultPackage"/>,
/// or the animator's saved file of her), from what the body is doing: running on
/// the floor, standing when stopped (at a wall), in the air, just dashed (an orb
/// grab is a dash), or hanging from an orb. Clips run on the body's song clock,
/// so they hold still with the song.
/// </summary>
public sealed class PuppetSystem : QuerySystem<CurveBody, PlayfieldMode>
{
    /// <summary>How long the dash pose holds after a dash, ms.</summary>
    private const double DashPoseMs = 180;

    /// <summary>How tall the puppet stands against the body box: its head's tip at the box's top.</summary>
    private const float FitHeight = PlayRules.BodyHeight;

    private readonly Rig _rig = new();

    protected override void OnUpdate() => Query.EachEntity(new Pose(_rig, CommandBuffer, Query.Store));

    private static string ClipFor(in CurveBody body, in Playfield playfield)
    {
        if (body.OnOrb)
            return "hang";
        double sinceDash = body.SongMs - body.DashStartMs;
        if (body.Dashing || (sinceDash >= 0 && sinceDash < DashPoseMs))
            return "dash";
        bool grounded = body.Position.Y >= PlayRules.FloorY(playfield) - PlayRules.BodyHeight / 2f - 1f && body.Velocity.Y >= 0f;
        if (!grounded)
            return "air";
        // Up against a wall the wall has taken the sideways speed: stand, don't run on the spot.
        return MathF.Abs(body.Velocity.X) < 1f ? "stand" : "run";
    }

    /// <summary>The puppet's package, loaded on first use, its fit to the body box, and the runtime playing it.</summary>
    private sealed class Rig
    {
        private RigPackage? _package;
        public AnimatorRuntime? Runtime;
        public double LastMs = double.NaN;
        public float Fit = 1f;

        public RigPackage Package => _package ??= Load();

        private RigPackage Load()
        {
            RigPackage package = AnimatorFiles.Load(AnimatorPaths.DefaultPackage) ?? AnimatorDefaultPackage.Create();
            Fit = FitHeight / Height(package);
            return package;
        }

        /// <summary>How far the rest pose reaches above its root: the highest bone joint or tip.</summary>
        private static float Height(RigPackage package)
        {
            Transform2D[] world = RigRig.RestWorld(package);
            float top = 0f;
            for (int i = 0; i < world.Length; i++)
                top = MathF.Min(top, MathF.Min(world[i].Origin.Y, (world[i] * package.Skeleton.Bones[i].Tip).Y));
            return MathF.Max(-top, 1f);
        }
    }

    private readonly record struct Pose(Rig Rig, CommandBuffer Buffer, EntityStore Store) : IEachEntity<CurveBody, PlayfieldMode>
    {
        public void Execute(ref CurveBody body, ref PlayfieldMode mode, int id)
        {
            if (mode.Kind != PlayfieldKind.Play)
                return;

            Entity entity = Store.GetEntityById(id);
            RigPackage package = Rig.Package;
            AnimatorRuntime runtime = Rig.Runtime ??= new AnimatorRuntime(package) { StatesOnly = true };

            double now = body.SongMs;
            float delta = double.IsNaN(Rig.LastMs) || now < Rig.LastMs ? 0f : (float)((now - Rig.LastMs) / 1000d);
            Rig.LastMs = now;

            string clip = ClipFor(body, entity.GetComponent<Playfield>());
            runtime.Play(clip, clip == "dash" ? 0.04f : 0.12f);
            runtime.Update(delta);

            // Turns only on real sideways speed; standing still keeps the last facing.
            bool left = entity.Tags.Has<FacingLeft>();
            if (body.Velocity.X < -1f && !left)
                Buffer.AddTag<FacingLeft>(id);
            else if (body.Velocity.X > 1f && left)
                Buffer.RemoveTag<FacingLeft>(id);

            var puppet = new Puppet { Package = package, Play = runtime.Playing, Clip = clip, Scale = Rig.Fit };
            // Added once, through the buffer; from then on written in place.
            if (entity.HasComponent<Puppet>())
                entity.GetComponent<Puppet>() = puppet;
            else
                Buffer.AddComponent(id, puppet);
        }
    }
}
