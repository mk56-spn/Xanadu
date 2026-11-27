using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Model.Scoring;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Logic.Playfields;

/// <summary>
/// Judges a held tap's tail, as an orb's (<see cref="PlayHoldTails"/>): letting
/// the poke's key go inside the tail's window judges it by the offset, earlier
/// misses it, and held past the window it is judged Fair. While open the spear
/// stays at full reach and moves with the body; once judged it pulls back
/// where it is.
/// </summary>
public sealed class PlayPokeTails(PlayNoteContext context, IKeyboardState keyboard)
{
    private readonly ArchetypeQuery<Thrust> _thrusts = context.Entities.Query<Thrust>();
    private readonly List<int> _open = [];

    public void Update(Entity playfield)
    {
        _open.Clear();
        _thrusts.EachEntity(new OpenHolds(_open));
        if (_open.Count == 0)
            return;

        ref Playhead playhead = ref playfield.GetComponent<Playhead>();
        long window = (long)ScoreRules.JudgementDeviation(Judgement.Miss);
        foreach (int id in _open)
        {
            ref Thrust thrust = ref context.Entities.GetEntityById(id).GetComponent<Thrust>();
            Key key = context.Keybinds.Get(thrust.Key);
            bool held = keyboard.IsPressed(key);
            // A release is judged when the key came up, not when this frame read it.
            long at = held ? playhead.TimeMs : playhead.KeyMs(keyboard.ChangedAt(key));
            long judged = at - PlayOffset.TotalMs(playfield, context.Offsets.OffsetMs);
            long early = thrust.EndMs - judged;

            Judgement judgement;
            if (!held)
                judgement = early > window ? Judgement.Miss : ScoreRules.Judge(early);
            else if (-early > window)
            {
                judgement = Judgement.Fair;
                early = -window;
            }
            else
            {
                // An open hold rides with the body; once let go the spear stays where it was.
                thrust.Age = PlayRules.SpearOutShare * thrust.Lifetime;
                if (playfield.TryGetComponent(out CurveBody body))
                    thrust.From = body.Position;
                continue;
            }

            thrust.EndMs = -1;
            thrust.Age = PlayRules.SpearOutShare * thrust.Lifetime;
            ref ScoreState score = ref playfield.GetComponent<ScoreState>();
            PlayScoring.Apply(ref score, judgement, early);
            score.JudgementPosition = playfield.GetComponent<PlayfieldView>().PlayfieldToScreen(thrust.At);
            score.JudgementTimeMs = playhead.ShownMs;
        }
    }

    /// <summary>Pokes whose held tap's tail is still open.</summary>
    private readonly record struct OpenHolds(List<int> Open) : IEachEntity<Thrust>
    {
        public void Execute(ref Thrust thrust, int id)
        {
            if (thrust.EndMs >= 0)
                Open.Add(id);
        }
    }
}
