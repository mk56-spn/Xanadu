using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;
using Xanadu.Model.Replays;
using Xanadu.Model.Settings;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Logic.Playfields;

/// <summary>
/// F8 switches the character played as (<see cref="Fighter"/>), and this keeps
/// the play entity's <see cref="Ranger"/> tag on it. The choice stays across
/// restarts until F8 again; a replay plays as the characters it recorded
/// instead (<see cref="Replay.Fighters"/>). Runs before anything that strikes
/// or records.
/// </summary>
public sealed class FighterSwitchSystem(IKeyboardState keyboard) : QuerySystem<PlayfieldMode, Playhead>
{
    private Fighter _fighter;
    private bool _wasPressed;

    protected override void OnUpdate()
    {
        bool pressed = keyboard.IsPressed(GameDebugKeys.FighterSwitch);
        if (pressed && !_wasPressed)
            _fighter = _fighter == Fighter.Lancer ? Fighter.Ranger : Fighter.Lancer;
        _wasPressed = pressed;

        Query.EachEntity(new Keep(Query.Store, CommandBuffer, _fighter));
    }

    /// <summary>The character a replay was played as at <paramref name="timeMs"/>: its last change by then, the lancer before any.</summary>
    public static Fighter At(IReadOnlyList<ReplayFighter>? fighters, long timeMs)
    {
        Fighter fighter = Fighter.Lancer;
        foreach (ReplayFighter change in fighters ?? [])
        {
            if (change.TimeMs > timeMs)
                break;
            fighter = change.Fighter;
        }

        return fighter;
    }

    private readonly record struct Keep(EntityStore Store, CommandBuffer Buffer, Fighter Chosen) : IEachEntity<PlayfieldMode, Playhead>
    {
        public void Execute(ref PlayfieldMode mode, ref Playhead playhead, int id)
        {
            if (mode.Kind != PlayfieldKind.Play)
                return;

            Entity entity = Store.GetEntityById(id);
            Fighter wanted = entity.TryGetComponent(out ReplayPlayer player)
                ? At(player.Replay.Fighters, playhead.TimeMs)
                : Chosen;
            bool ranger = wanted == Fighter.Ranger;
            if (ranger == entity.Tags.Has<Ranger>())
                return;

            if (ranger)
                Buffer.AddTag<Ranger>(id);
            else
                Buffer.RemoveTag<Ranger>(id);
        }
    }
}
