using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Core.Rendering.Rhythm;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Model.Settings;
using Xanadu.Storage.Settings;
using Xanadu.Ui.Systems.Input;
using Position = Xanadu.Core.Position;

namespace Xanadu.Logic.Playfields;

/// <summary>
/// Routes an action key press to the note it should judge: one in reach and in
/// the window.
/// The judging itself lives in <see cref="PlayNoteJudge"/>, with the hit
/// effects in <see cref="PlayNoteHits"/> and the run changes in
/// <see cref="PlayNoteActions"/>; missed notes are left to
/// <see cref="PlayNoteMisses"/>.
/// </summary>
public sealed class PlayNoteInputSystem : QuerySystem<Note>
{
    private readonly EntityStore _entities;
    private readonly KeybindSettings _keybinds;
    private readonly IKeyboardState _keyboard;
    private readonly KeyPress _presses = new();
    private readonly PlayNoteJudge _judge;
    private readonly PlayNoteMisses _misses;
    private readonly PlayHoldTails _tails;
    private readonly PlayPokeTails _pokeTails;
    private readonly BodyBlocks _walls;

    public PlayNoteInputSystem(
        EntityStore entities,
        KeybindSettings keybinds,
        IKeyboardState keyboard,
        OffsetSettings? offsets = null)
    {
        _entities = entities;
        _keybinds = keybinds;
        _keyboard = keyboard;

        var context = new PlayNoteContext(
            entities,
            keybinds,
            offsets ?? new OffsetSettings(persist: false));
        _judge = new PlayNoteJudge(context, new PlayNoteHits(context, new PlayNoteActions()));
        _misses = new PlayNoteMisses(context);
        _tails = new PlayHoldTails(context, keyboard);
        _pokeTails = new PlayPokeTails(context, keyboard);
        _walls = new BodyBlocks(entities);
    }

    protected override void OnUpdate()
    {
        Entity playfield = FindPlayfield();
        if (playfield.IsNull || playfield.Tags.Has<PlayPaused>())
            return;

        if (playfield.HasComponent<PlaySession>())
        {
            PlaySession session = playfield.GetComponent<PlaySession>();
            if (!session.Started || session.Finished || session.Died)
                return;
        }

        foreach (KeybindAction action in KeybindActions.All)
        {
            Key key = _keybinds.Get(action);
            if (!_presses.Started(key, _keyboard.IsPressed(key)))
                continue;

            // Level shaders read each key's last press (keys. in xanadu.anim).
            ShaderKeys.Press((int)action);

            // Judged when the key went down, not when this frame read it.
            Note? hit = _judge.Note(action, playfield, playfield.GetComponent<Playhead>().KeyMs(_keyboard.ChangedAt(key)));
            // Direction keys only hit dashes; action keys strike too, held out on a held tap.
            if (!KeybindActions.IsDirection(action))
                Strike(playfield, action, hit);
        }

        _tails.Update(playfield);
        _pokeTails.Update(playfield);
        _misses.Mark(playfield);
    }

    /// <summary>
    /// The body's strike for an action key, as the character it plays as: the
    /// lancer's spear any way, or the ranger's near spear, mid pierce or far bolt,
    /// flying at the tap it hit.
    /// </summary>
    private void Strike(Entity playfield, KeybindAction action, Note? hit)
    {
        Fighter fighter = playfield.Tags.Has<Ranger>() ? Fighter.Ranger : Fighter.Lancer;
        Vector2 from = playfield.TryGetComponent(out CurveBody body) ? body.Position : default;
        Vector2 way = fighter == Fighter.Lancer ? PlayRules.SpearWay(action) : PlayRules.RangeWay(from, hit?.Position);
        float reach = PlayRules.StrikeReach(fighter, action);
        // The far bolt stops at the first block in its way; the mid lance goes through.
        if (fighter == Fighter.Ranger && action == KeybindAction.Action2)
            reach = _walls.Clear(from, way, reach);
        var thrust = new Thrust(from, way, reach, action);
        if (hit is { IsHeld: true } held)
        {
            thrust.EndMs = held.EndMs;
            thrust.At = held.Position;
        }

        Tags kind = fighter == Fighter.Lancer || action == KeybindAction.Action1 ? default
            : action == KeybindAction.Action3 ? Tags.Get<Pierce>()
            : Tags.Get<Bolt>();
        _entities.CreateEntity(thrust, kind);
    }

    private Entity FindPlayfield()
    {
        foreach (Entity entity in _entities
                     .Query<Playhead, PlayfieldView, PlayfieldMode, ScoreState>()
                     .Entities)
        {
            if (entity.GetComponent<PlayfieldMode>().Kind == PlayfieldKind.Play &&
                entity.HasComponent<Player>() &&
                entity.HasComponent<Position>())
            {
                return entity;
            }
        }

        return default;
    }
}
