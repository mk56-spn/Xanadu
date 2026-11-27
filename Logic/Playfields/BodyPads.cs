using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;

namespace Xanadu.Logic.Playfields;

/// <summary>
/// The pads the body meets (<see cref="CurvePlayerSystem"/>'s): untimed ones fire
/// as it comes onto them, timed ones on their time where they reach it, and an
/// untimed one ends a dash's sweep. Remembers which it is already on, so each
/// fires once per touch. Sparks go through the system's <paramref name="buffer"/>.
/// </summary>
public sealed class BodyPads(CommandBuffer buffer)
{
    /// <summary>Whether the body has just come onto an untimed pad it wasn't on, which then ends the dash.</summary>
    public bool Reaches(EntityStore store, Vector2 at, double clock)
    {
        foreach (Entity padEntity in store.Query<Pad>().Entities)
        {
            Pad pad = padEntity.GetComponent<Pad>();
            if (!pad.IsTimed && pad.LiveAt(clock) && !_touching.Contains(padEntity.Id) && Pads.Touches(pad, at))
                return true;
        }

        return false;
    }

    /// <summary>The pads the body touched last frame: a pad fires as the body comes onto it, not again until it has left.</summary>
    private readonly HashSet<int> _touching = [];
    private readonly HashSet<int> _touchingNow = [];

    /// <summary>
    /// Fires every pad the body has just come onto: its upward speed is set
    /// (never added), and a dash that reached it ends there, carrying on
    /// sideways at cruise speed its run's way. A ride on an orb passes pads by.
    /// </summary>
    public void Touch(Entity entity, ref CurveBody body, double clock)
    {
        _touchingNow.Clear();
        foreach (Entity padEntity in entity.Store.Query<Pad>().Entities)
        {
            ref Pad pad = ref padEntity.GetComponent<Pad>();
            if (pad.IsTimed || !pad.LiveAt(clock) || !Pads.Touches(pad, body.Position))
                continue;

            _touchingNow.Add(padEntity.Id);
            if (_touching.Contains(padEntity.Id))
                continue;

            if (body.Dashing)
            {
                body.Dash = Vector2.Zero;
                body.Velocity.X = body.RunSide * PlayRules.CruiseSpeed;
            }

            body.Velocity.Y = -pad.Speed;
            pad.FiredMs = clock;
            Burst(entity, pad);
        }

        _touching.Clear();
        _touching.UnionWith(_touchingNow);
    }

    /// <summary>
    /// Fires every timed pad whose time came this frame and that reaches the
    /// body: the body stands on it at that moment exactly, launches at its
    /// speed (a dash ends there), and flies on for the rest of the frame.
    /// </summary>
    public void FireTimed(Entity entity, ref CurveBody body, Playfield playfield, double was, double clock)
    {
        foreach (Entity padEntity in entity.Store.Query<Pad>().Entities)
        {
            ref Pad pad = ref padEntity.GetComponent<Pad>();
            if (!pad.IsTimed || !pad.LiveAt(pad.TimeMs) || pad.TimeMs <= was || pad.TimeMs > clock || !Pads.Reaches(pad, body.Position))
                continue;

            if (body.Dashing)
            {
                body.Dash = Vector2.Zero;
                body.Velocity.X = body.RunSide * PlayRules.CruiseSpeed;
            }

            body.Position = Pads.StandingOn(pad);
            body.Velocity.Y = -pad.Speed;
            float after = (float)(clock - pad.TimeMs) / 1000f;
            body.Velocity.Y += PlayRules.Gravity * after;
            body.Position += body.Velocity * after;
            BodyWalls.Contain(ref body, playfield);
            pad.FiredMs = pad.TimeMs;
            Burst(entity, pad);
        }
    }

    /// <summary>A pad's sparks thrown up off it, and a kick.</summary>
    private void Burst(Entity entity, in Pad pad)
    {
        PlayfieldView view = entity.GetComponent<PlayfieldView>();
        int burst = buffer.CreateEntity();
        buffer.AddComponent(burst, new ParticleBurst(
            view.PlayfieldToScreen(pad.Position),
            GameParticles.Hit,
            PlayfieldColors.PadColor,
            Pads.Size * view.Scale * new Vector2(0.8f, 0.2f),
            heading: new Vector2(0f, -1f)));
        PlayCameraSystem.Kick(entity, 1.2f);
    }

    /// <summary>A restart: the body is on no pad.</summary>
    public void Clear() => _touching.Clear();
}
