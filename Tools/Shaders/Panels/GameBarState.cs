using Friflo.Engine.ECS;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>The game as the game's bar shows it (<c>ide.game_bar</c>'s <c>ideGame</c> inbox): an answer, never a decision.</summary>
internal static class GameBarState
{
    /// <summary>The shown session's run, and the IDE's game when a Spine stack is shown.</summary>
    public static IdeGameRow Of(Entity session)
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
                (row.TapeAt, row.TapeCount, row.TapeEnd, row.ReachStart) = ((uint)run.Tape.Position, (uint)run.Tape.Count, run.Tape.End, run.ReachStart);
            }
        }
        if (view.Run is not { } shown)
            return row;
        row.Flags |= IdeGameRow.Runs | (shown.Paused ? IdeGameRow.Paused : 0) | (shown.Busy ? IdeGameRow.Busy : 0);
        (row.Frame, row.Time) = ((uint)shown.Ran, shown.Clock.Time);
        return row;
    }
}
