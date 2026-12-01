using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Position = Xanadu.Core.Position;

namespace Xanadu.Logic.Playfields;

/// <summary>
/// The rework's player (PlayRules): a blue body, 1 wide by 2.5 tall. It doesn't exist until the
/// level's entrance note: until then it waits, unseen, in the entrance where that note was placed, and on its
/// time it pops out and runs right at <see cref="PlayRules.CruiseSpeed"/> under <see cref="PlayRules.Gravity"/>.
/// The fixed floor holds it up, and the top and both sides are walls.
/// </summary>
public sealed class CurvePlayerSystem : QuerySystem<Player, Position, PlayfieldView, Playfield, Playhead>
{
    /// <summary>Whether a saw or a spike touched the body during this frame's dash sweep.</summary>
    private bool _cut;

    private Hazards? _hazards;
    private BodyBlocks? _blocks;

    private Hazards HazardsIn(EntityStore store) => _hazards ??= new Hazards(store);

    private BodyBlocks BlocksIn(EntityStore store) => _blocks ??= new BodyBlocks(store);

    private BodyPads? _pads;

    /// <summary>The pads the body meets; made on first use, once the system has its command buffer.</summary>
    private BodyPads Pads => _pads ??= new BodyPads(CommandBuffer);

    /// <summary>A jump back this far in the song (a restart or a seek) puts the body at its start again, ms.</summary>
    private const long RestartJumpMs = 500;

    protected override void OnUpdate()
    {
        // One play entity at most, and the body is added to it on its first frame.
        foreach (Entity entity in Query.ToEntityList())
        {
            if (!entity.TryGetComponent(out PlayfieldMode mode) || mode.Kind != PlayfieldKind.Play)
                continue;

            Playfield playfield = entity.GetComponent<Playfield>();
            CurveBody body = entity.TryGetComponent(out CurveBody found) ? found : default;
            Playhead playhead = entity.GetComponent<Playhead>();
            long audioMs = playhead.TimeMs;
            bool restarted = !body.Placed || audioMs < body.SongMs - RestartJumpMs;
            if (restarted)
            {
                // Hit notes are taken away, so the entrance is read as the run starts, not every frame.
                body = Start(entity.Store, playfield) with { SongMs = audioMs };
            }

            // The body runs on the playhead's smooth clock, as the notes are drawn.
            double clock = playhead.ShownMs;
            double was = body.SongMs;
            float delta = (float)Math.Max(0d, clock - body.SongMs) / 1000f;

            if (body.ReleaseMs is var release && !double.IsNaN(release) && body.SongMs < release && clock >= release)
            {
                // Launched on the release itself, not on this frame's start.
                Release(entity, body);
                Launch(ref body, release);
                delta = (float)(clock - release) / 1000f;
            }

            if (!double.IsNaN(body.ReleaseMs) && clock < body.ReleaseMs)
                body = Waiting(body);
            else if (body.OnOrb)
                Ride(ref body, playfield, clock);
            else if (body.Dashing)
            {
                // Instant: straight to where it ends. A pad it reaches ends it below, in BodyPads.Touch.
                if (Sweep(ref body, entity.Store, playfield, clock))
                    EndDash(ref body, entity, clock);
            }
            else
            {
                // In an updraft's column the draft holds the body up; elsewhere gravity has it.
                if (DraftHolding(entity.Store, body.Position) is { } draft)
                    body.Velocity.Y = Drafts.Lift(draft, body.Position.Y, body.Velocity.Y, delta);
                else
                    body.Velocity.Y += PlayRules.Gravity * delta;
                Vector2 before = body.Position;
                body.Position += body.Velocity * delta;
                BodyWalls.Contain(ref body, playfield);
                BlocksIn(entity.Store).Contain(ref body, before);
                body.Position = Teleports.Through(entity.Store, before, body.Position, clock);
            }
            if (restarted)
                Pads.Clear();
            bool released = double.IsNaN(body.ReleaseMs) || clock >= body.ReleaseMs;
            if (released && !body.OnOrb)
            {
                Pads.FireTimed(entity, ref body, playfield, was, clock);
                Pads.Touch(entity, ref body, clock);
            }

            List<Vector2>? trace = entity.HasComponent<BodyTrace>() ? entity.GetComponent<BodyTrace>().Points : null;
            if (restarted)
                trace?.Clear();
            // A saw or a spike kills: touched this frame, or anywhere along a dash's sweep.
            if ((_cut | (released && HazardsIn(entity.Store).Touch(body.Position))) && entity.HasComponent<PlaySession>())
                entity.GetComponent<PlaySession>().Died = true;
            _cut = false;
            body.SongMs = clock;
            body.Alpha = PlayRules.BodyAlpha(clock, body.ReleaseMs);
            if (trace is not null)
                Trace(trace, body.Position);
            entity.AddComponent(body);
            entity.GetComponent<Position>().Value = entity.GetComponent<PlayfieldView>().PlayfieldToScreen(body.Position);
        }
    }

    /// <summary>
    /// Hanging from an orb: placed on it by song time. At its tail the body
    /// leaves with the orb's motion there and flies on for the rest of the frame.
    /// </summary>
    private static void Ride(ref CurveBody body, Playfield playfield, double clock)
    {
        Note orb = body.Ride;
        if (clock < orb.EndMs)
        {
            body.Position = Orbs.At(orb, clock) + Orbs.Stand;
            body.Velocity = Orbs.Velocity(orb, clock);
            return;
        }

        body.OnOrb = false;
        body.Position = Orbs.At(orb, orb.EndMs) + Orbs.Stand;
        body.Velocity = Orbs.Velocity(orb, orb.EndMs);
        float after = (float)(clock - orb.EndMs) / 1000f;
        body.Velocity.Y += PlayRules.Gravity * after;
        body.Position += body.Velocity * after;
        BodyWalls.Contain(ref body, playfield);
    }

    /// <summary>
    /// The entrance's onset, at its release: a fall runs right under gravity; a
    /// dash goes its way until a wall; an orb exit puts the body on the orb
    /// starting at the rift, ridden to its tail with nothing left to judge.
    /// </summary>
    private static void Launch(ref CurveBody body, double release)
    {
        Note entrance = body.Entrance;
        body.Position = body.EntranceAt;
        body.SongMs = release;
        switch (entrance.Exit)
        {
            case EntranceExit.Dash when PlayRules.DashDirection(entrance.Target) is var way && way != Vector2.Zero:
                body.Dash = way;
                body.DashFrom = body.Position;
                body.DashStartMs = release;
                body.RunSide = way.X != 0f ? MathF.Sign(way.X) : body.RunSide;
                body.Velocity = way;
                break;
            case EntranceExit.Orb when entrance.EndMs > entrance.TimeMs:
                body.OnOrb = true;
                body.HoldOpen = false;
                body.Ride = Orbs.OfEntrance(entrance);
                body.Velocity = Orbs.Velocity(body.Ride, release);
                break;
            default:
                body.Velocity = PlayRules.SpawnVelocity;
                break;
        }
    }

    /// <summary>How far a dash's sweep steps at a time, playfield units: finer than any item.</summary>
    private const float SweepStep = 4f;

    /// <summary>
    /// Runs a dash out at once: the body goes its way until a wall stops it, it
    /// enters a dash ender (stopped on the ender's centre) or it comes onto a pad
    /// (left dashing, for the pad to end). A teleporter's entry on the way puts
    /// it at the exit, sweeping on from there. True when the dash is over here.
    /// Enders the body starts in are passed out of, not stopped in.
    /// </summary>
    private bool Sweep(ref CurveBody body, EntityStore store, Playfield playfield, double clock)
    {
        Vector2 way = body.Dash;
        Vector2 from = body.Position;
        body.Velocity = way;
        int steps = (int)((playfield.Width + playfield.Height) / SweepStep) + 2;
        bool over = false;
        for (int i = 0; i < steps && !over; i++)
        {
            Vector2 step = body.Position;
            body.Position = Teleports.Through(store, body.Position, body.Position + way * SweepStep, clock);
            if (BlocksIn(store).Contain(ref body, step))
                over = true;
            _cut |= HazardsIn(store).Touch(body.Position);
            foreach (var (stops, _) in store.Query<DashStop>().Chunks)
            {
                foreach (DashStop stop in stops.Span)
                {
                    if (!over && stop.LiveAt(clock) && DashStops.Holds(stop, body.Position) && !DashStops.Holds(stop, from))
                    {
                        body.Position = DashStops.StopAt(stop, body.Position, way);
                        over = true;
                    }
                }
            }

            if (over || BodyWalls.Contain(ref body, playfield))
            {
                over = true;
                break;
            }

            if (Pads.Reaches(store, body.Position, clock))
                break;
        }

        body.DashTo = body.Position;
        return over;
    }

    /// <summary>The updraft whose column the body is in, the nearest emitter's when columns overlap; null in none.</summary>
    private static Draft? DraftHolding(EntityStore store, Vector2 body)
    {
        Draft? holding = null;
        float best = float.MaxValue;
        foreach (var (drafts, _) in store.Query<Draft>().Chunks)
        {
            foreach (Draft draft in drafts.Span)
            {
                float gap = MathF.Abs(body.X - draft.Position.X);
                if (Drafts.Holds(draft, body) && gap < best)
                {
                    best = gap;
                    holding = draft;
                }
            }
        }

        return holding;
    }

    /// <summary>The body bursts out of the entrance: a hard kick (the flare and sparks are drawn by the entrance).</summary>
    private static void Release(Entity entity, in CurveBody body) => PlayCameraSystem.Kick(entity, 2f);

    /// <summary>
    /// The body at the start of a run: in the level's entrance (its earliest
    /// entrance note), waiting to be released on its time; without one, out
    /// from the start in the middle of the field. Set to head right either way.
    /// </summary>
    private static CurveBody Start(EntityStore store, Playfield playfield)
    {
        Note? entrance = null;
        foreach (var (notes, _) in store.Query<Note>().Chunks)
        {
            foreach (Note note in notes.Span)
            {
                if (note.IsEntrance && (entrance is not { } earliest || note.TimeMs < earliest.TimeMs))
                    entrance = note;
            }
        }

        Vector2 at = entrance?.Position ?? PlayRules.EntrancePosition(playfield);
        return new CurveBody
        {
            Position = at,
            Velocity = PlayRules.SpawnVelocity,
            Target = at,
            Placed = true,
            EntranceAt = at,
            Entrance = entrance ?? default,
            ReleaseMs = entrance?.TimeMs ?? double.NaN,
        };
    }

    /// <summary>Still in the entrance: put back there, keeping what the run started with.</summary>
    private static CurveBody Waiting(in CurveBody body) => new()
    {
        Position = body.EntranceAt,
        Velocity = PlayRules.SpawnVelocity,
        Target = body.EntranceAt,
        Placed = true,
        EntranceAt = body.EntranceAt,
        Entrance = body.Entrance,
        ReleaseMs = body.ReleaseMs,
        SongMs = body.SongMs,
    };

    /// <summary>Lays the body's centre on the preview trace when it has moved far enough.</summary>
    private static void Trace(List<Vector2> points, Vector2 at)
    {
        if (points.Count == 0 || Vector2.Distance(points[^1], at) >= BodyTrace.Spacing)
            points.Add(at);
    }

    /// <summary>
    /// A dash is over: the body runs on its way (<see cref="CurveBody.RunSide"/>) at cruise speed, and gravity
    /// takes it from wherever the wall stopped it.
    /// </summary>
    private void EndDash(ref CurveBody body, Entity entity, double clock)
    {
        body.ImpactWay = body.Dash;
        body.ImpactMs = clock;
        body.Dash = Vector2.Zero;
        body.Velocity = new Vector2(body.RunSide * PlayRules.CruiseSpeed, 0f);

        // The wall takes the hit: sparks thrown back off it, and a kick.
        PlayfieldView view = entity.GetComponent<PlayfieldView>();
        Vector2 contact = body.Position + body.ImpactWay * (PlayRules.BodySize / 2f);
        int burst = CommandBuffer.CreateEntity();
        CommandBuffer.AddComponent(burst, new ParticleBurst(
            view.PlayfieldToScreen(contact),
            GameParticles.Hit,
            PlayfieldColors.NeutralColor,
            PlayRules.BodySize * view.Scale * 0.4f,
            heading: -body.ImpactWay));
        PlayCameraSystem.Kick(entity, 1.2f);
    }
}
