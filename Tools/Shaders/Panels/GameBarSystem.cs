using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The game's bar (<c>ide.game_bar</c>, in the IDE's own Spine world, <see cref="IdeWorld"/>) over its slot under the
/// viewport: each frame it gives the world the pointer and what the bar shows of the game, and carries out the asks the
/// bar's presses made (an outbox row each, done once) on the game's run, as the run strip's commands
/// (<see cref="RunStripSystem.Press"/>). The bar decides what was pressed and what it asks; this only does it.
/// </summary>
internal sealed class GameBarSystem(EntityStore store, ShaderToolLayout ui, IdeWorld world, MoonWorks.Input.Inputs inputs) : BaseSystem
{
    protected override void OnUpdateGroup()
    {
        Rect2 box = UiLayout.Box(ui.GameBar.Entity);
        PointerAt at = ui.GameBar.Entity.GetComponent<PointerAt>();
        Entity session = Session.Shown(store);
        world.State = session.IsNull ? default : StateOf(session);
        if (box.Size.X <= 0 || box.Size.Y <= 0)
            return;
        foreach (IdeAsk ask in world.Tick(inputs, box, at.In(box), at.Over, Tick.time))
            if (!session.IsNull && CommandOf(ask.Verb) is { } command)
                RunStripSystem.Press(command, session);
    }

    private static ToolCommand? CommandOf(uint verb) => verb switch
    {
        IdeAsk.Toggle => ToolCommand.Pause,
        IdeAsk.Step => ToolCommand.Step,
        IdeAsk.Fast => ToolCommand.RunFast,
        IdeAsk.BackSecond => ToolCommand.Rewind,
        IdeAsk.Replay => ToolCommand.Replay,
        IdeAsk.Snap => ToolCommand.Snap,
        IdeAsk.Restore => ToolCommand.Restore,
        IdeAsk.Reset => ToolCommand.Reset,
        IdeAsk.Tape => ToolCommand.Tape,
        IdeAsk.PlayWaiting => ToolCommand.PlayOpen,
        _ => null,
    };

    /// <summary>The game as the bar shows it: the shown session's run, and the IDE's game when a Spine stack is shown.</summary>
    private static IdeGameRow StateOf(Entity session)
    {
        IEditorPreview view = session.GetComponent<ShaderPreview>().View;
        var row = new IdeGameRow();
        if (view is EffectPreview { Game: { } game } effect)
        {
            row.GameName = IdeGameRow.Words.Of(game.Stack is { } stack ? IdeGame.Name(stack) : null);
            row.WaitingName = IdeGameRow.Words.Of(game.Waiting is var (waiting, _) ? IdeGame.Name(waiting) : null);
            if (game.Waiting is not null)
                row.Flags |= IdeGameRow.Waiting;
            if (effect.Spine.Active)
            {
                WorldRun run = effect.Spine.Run;
                row.Flags |= IdeGameRow.World
                             | (run.Tape.Replaying ? IdeGameRow.Replaying : 0)
                             | (run.Snapped ? IdeGameRow.Snapped : 0)
                             | (effect.Spine.Fault is not null ? IdeGameRow.Stopped : 0);
                (row.TapeAt, row.TapeCount) = ((uint)run.Tape.Position, (uint)run.Tape.Count);
            }
        }
        if (view.Run is not { } shown)
            return row;
        row.Flags |= IdeGameRow.Runs | (shown.Paused ? IdeGameRow.Paused : 0) | (shown.Busy ? IdeGameRow.Busy : 0);
        (row.Frame, row.Time) = ((uint)shown.Ran, shown.Clock.Time);
        return row;
    }
}
