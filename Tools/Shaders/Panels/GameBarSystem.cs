using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The game's bar (<c>ide.game_bar</c>, in the IDE's own Spine world, <see cref="IdeWorld"/>) over its slot under the
/// viewport: each frame it gives the world the pointer and what the bar shows of the game (<see cref="GameBarState"/>),
/// and carries out the asks the bar's presses made (an outbox row each, done once) on the game's run, as the run
/// strip's commands (<see cref="RunStripSystem.Press"/>) or a seek. The bar decides what was pressed and what it asks;
/// this only does it. <c>--then</c>'s <c>tap</c> and <c>drag</c> press the bar with a scripted pointer
/// (<see cref="BarScript"/>), so a shot can check the whole way round.
/// </summary>
internal sealed class GameBarSystem(EntityStore store, ShaderToolLayout ui, IdeWorld world, MoonWorks.Input.Inputs inputs) : BaseSystem
{
    /// <summary>Presses for the bar from <c>--then</c>, in its own pixels, done in turn.</summary>
    public static Queue<BarScript> Scripted { get; } = new();

    /// <summary>Whether a scripted press is under way, or its asks may still be on their way back.</summary>
    public static bool Scripting => Scripted.Count > 0 || _scriptFrame >= 0;

    private static int _scriptFrame = -1;

    protected override void OnUpdateGroup()
    {
        Rect2 box = UiLayout.Box(ui.GameBar.Entity);
        PointerAt at = ui.GameBar.Entity.GetComponent<PointerAt>();
        Entity session = Session.Shown(store);
        world.State = session.IsNull ? default : GameBarState.Of(session);
        if (box.Size.X <= 0 || box.Size.Y <= 0)
            return;
        (Vector2 pointer, bool over, uint? held) = Script(box) ?? (at.In(box), at.Over, null);
        float? seek = null;
        foreach (IdeAsk ask in world.Tick(inputs, box, pointer, over, Tick.time, held))
        {
            if (session.IsNull)
                continue;
            // A drag asks a seek a frame: only the newest of those that came back together is done.
            if (ask.Verb == IdeAsk.Seek)
            {
                seek = ask.Value;
                continue;
            }
            Seek(session, ref seek);
            if (ask.Verb is IdeAsk.BackFrame or IdeAsk.SaveWorld or IdeAsk.LoadWorld)
                WorldAsk(session, ask.Verb);
            else if (CommandOf(ask.Verb) is { } command)
                RunStripSystem.Press(command, session);
        }
        if (!session.IsNull)
        {
            Seek(session, ref seek);
            ShowWorldNotices(session);
        }
    }

    /// <summary>Step-back and SAVE/LOAD WORLD: asks on the game's run, kept apart from the run strip's commands.</summary>
    private static void WorldAsk(Entity session, uint verb)
    {
        if (RunOf(session) is not { } run)
            return;
        if (verb == IdeAsk.BackFrame)
        {
            if (!run.BackFrame())
                session.AddComponent(new CompileStatus("nothing kept from before the held frame", UiRole.Bad));
        }
        else if (verb == IdeAsk.SaveWorld)
            run.SaveWorld(WorldName(session));
        else if (verb == IdeAsk.LoadWorld)
            run.LoadWorld(WorldName(session));
    }

    /// <summary>Shows what SAVE/LOAD WORLD reported as the stack's status.</summary>
    private static void ShowWorldNotices(Entity session)
    {
        if (RunOf(session) is not { } run)
            return;
        while (run.TakeWorldNotice() is { } notice)
            session.AddComponent(new CompileStatus(notice.Text, notice.Good ? UiRole.Good : UiRole.Bad));
    }

    private static WorldRun? RunOf(Entity session) =>
        session.GetComponent<ShaderPreview>().View is EffectPreview { Spine.Active: true } fx ? fx.Spine.Run : null;

    private static string WorldName(Entity session)
    {
        IEditorPreview view = session.GetComponent<ShaderPreview>().View;
        return view is EffectPreview fx ? fx.Game?.Stack ?? fx.Label : "world";
    }

    private static void Seek(Entity session, ref float? seconds)
    {
        if (seconds is { } at)
            session.GetComponent<ShaderPreview>().View.Run?.Seek(at);
        seconds = null;
    }

    /// <summary>The scripted pointer this frame, if a script runs: where (on the window), and the buttons held.</summary>
    private static (Vector2, bool, uint?)? Script(Rect2 box)
    {
        if (_scriptFrame < 0 && Scripted.Count == 0)
            return null;
        _scriptFrame++;
        BarScript script = Scripted.Peek();
        if (script.At(_scriptFrame) is not var (at, held))
        {
            Scripted.Dequeue();
            _scriptFrame = -1;
            return null;
        }
        return (box.Position + at, true, held);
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
        IdeAsk.Edit => ToolCommand.EditScene,
        IdeAsk.Play => ToolCommand.PlayScene,
        IdeAsk.Stop => ToolCommand.StopScene,
        IdeAsk.SaveScene => ToolCommand.SaveScene,
        _ => null,
    };
}

/// <summary>
/// A scripted press on the game's bar (<c>--then=tap:x:y</c> or <c>drag:x0:y:x1</c>, in the bar's pixels): the pointer
/// goes to <see cref="From"/>, presses, moves to <see cref="To"/> over <see cref="Moving"/> frames, lets go, then waits
/// while the asks come back.
/// </summary>
internal readonly record struct BarScript(Vector2 From, Vector2 To)
{
    private const int Moving = 8, Waiting = 16;

    /// <summary>Where the pointer is on script frame <paramref name="frame"/> (from 0) and what it holds; null once done.</summary>
    public (Vector2 At, uint Held)? At(int frame) => frame switch
    {
        <= 1 => (From, 0u),
        <= 2 + Moving => (Vector2.Lerp(From, To, (frame - 2) / (float)Moving), 1u),
        <= 3 + Moving + Waiting => (To, 0u),
        _ => null,
    };
}
