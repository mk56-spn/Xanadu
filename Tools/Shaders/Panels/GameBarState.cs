using Friflo.Engine.ECS;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>The game as the IDE world's panels show it (<c>ide.requests</c>' <c>ideGame</c> inbox): an answer, never a decision.</summary>
internal static class GameBarState
{
    /// <summary>The shown session's run, the IDE's game when a Spine stack is shown, the look bar's state and who has the keys.</summary>
    public static IdeGameRow Of(Entity session)
    {
        IEditorPreview view = session.GetComponent<ShaderPreview>().View;
        var row = new IdeGameRow { Looks = Looks(session), Focus = Focus(session) };
        StackFixtures fixtures = session.GetComponent<Fixtures>().Value;
        row.FixtureName = IdeGameRow.Words.Of(fixtures.Running);
        row.Flags |= (fixtures.Names.Length > 0 ? IdeGameRow.Fixtures : 0) | (fixtures.Running is not null ? IdeGameRow.FixtureRuns : 0);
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
                             | (run.Ring.TooBig ? IdeGameRow.Unkept : 0)
                             | (run.Snapped ? IdeGameRow.Snapped : 0)
                             | (run.Editing ? IdeGameRow.Editing : 0)
                             | (run.ScenePlays ? IdeGameRow.ScenePlays : 0)
                             | (effect.Spine.Fault is not null ? IdeGameRow.Stopped : 0);
                (row.TapeAt, row.TapeCount, row.TapeEnd, row.ReachStart) = ((uint)run.Tape.Position, (uint)run.Tape.Count, run.Tape.End, run.ReachStart);
                if (effect.Spine.Stage.Edits is { } edits)
                    row.Flags |= (edits.CanUndo ? IdeGameRow.CanUndo : 0) | (edits.CanRedo ? IdeGameRow.CanRedo : 0);
                if (effect.Spine.Inspection.Entity != 0)
                    row.Flags |= IdeGameRow.Picked;
            }
        }
        if (view.Run is not { } shown)
            return row;
        row.Flags |= IdeGameRow.Runs | (shown.Paused ? IdeGameRow.Paused : 0) | (shown.Busy ? IdeGameRow.Busy : 0);
        (row.Frame, row.Time) = ((uint)shown.Ran, shown.Clock.Time);
        row.HeldMs = shown.Pace.Held && (!shown.Paused || shown.Busy) ? (float)shown.Pace.CostMs : 0f;
        if (shown.Cut is { } cut)
        {
            // Where the paused frame is cut: after which node, its place among the nodes.
            string?[] nodes = ShaderSessions.RunNodes(session);
            (int place, int count) = RunNodes.Count(nodes, cut);
            row.CutWords = IdeGameRow.Words.Of($"after {(cut < nodes.Length ? nodes[cut] : "?")} ({place}/{count})");
            row.Flags |= IdeGameRow.Cut;
        }
        return row;
    }

    /// <summary>What the look bar has on: the session's overlays, map, compare and size, and whether a graph shows.</summary>
    private static uint Looks(Entity session)
    {
        Tags tags = session.Tags;
        SessionEditor editor = session.GetComponent<SessionEditor>();
        uint looks = 0;
        (bool On, uint Look)[] all =
        [
            (tags.Has<TrianglesShown>(), IdeGameRow.Triangles), (tags.Has<UvShown>(), IdeGameRow.Uv),
            (editor.Code?.Inspector.On == true, IdeGameRow.Inspect), (tags.Has<UndefinedShown>(), IdeGameRow.Undefined),
            (tags.Has<ValuesShown>(), IdeGameRow.Values), (tags.Has<CostShown>(), IdeGameRow.Cost),
            (tags.Has<CompareShown>(), IdeGameRow.Compare), (tags.Has<SizeFull>(), IdeGameRow.SizeFull),
            (tags.Has<SizeHalf>(), IdeGameRow.SizeHalf), (tags.Has<SizeQuarter>(), IdeGameRow.SizeQuarter),
            (editor.Effect?.HasGraph == true, IdeGameRow.Graph),
        ];
        foreach ((bool on, uint look) in all)
            looks |= on ? look : 0;
        return looks;
    }

    /// <summary>Who has the keys: the code while it is focused, else the game (a press on the viewport gave them to it).</summary>
    private static uint Focus(Entity session) =>
        session.GetComponent<SessionEditor>().Code is { AnyFocused: false } ? IdeGameRow.FocusGame : IdeGameRow.FocusText;
}
