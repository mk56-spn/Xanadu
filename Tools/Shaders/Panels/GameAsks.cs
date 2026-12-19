using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core.Storage;
using Xanadu.Host;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// Carries out what the IDE's world asked (<see cref="IdeAsk"/>, each once, oldest first) on the shown session: the
/// run's commands (<see cref="RunStripSystem.Press"/>), a seek or a hold of its clock, what INSPECT and RESOURCES ask
/// (an entity or a pass picked, a watch, an entity edited: <see cref="PlanPanels.Ask"/>), the look bar's commands (done as
/// the tool's buttons do them, <see cref="ToolbarSystem.Press"/>), the next fixture, and SAVE/LOAD WORLD, which ask the
/// host's native file dialog for a file and hand its path to Storage's backup store. The world decided what was asked;
/// this only does it.
/// </summary>
internal sealed class GameAsks(EntityStore store, ToolbarSystem toolbar, HostFileDialog dialog, PlanPanels panels)
{
    public void Do(List<IdeAsk> asks, Entity session)
    {
        if (session.IsNull)
            return;
        float? seek = null;
        foreach (IdeAsk ask in asks)
        {
            // A drag asks a seek a frame: only the newest of those that came back together is done.
            if (ask.Verb == IdeAsk.Seek)
            {
                seek = ask.Value;
                continue;
            }
            Seek(session, ref seek);
            if (ask.Verb is IdeAsk.SaveWorld or IdeAsk.LoadWorld)
                WorldFileAsk(session, ask.Verb);
            else if (ask.Verb == IdeAsk.Hold)
                session.GetComponent<ShaderPreview>().View.Run?.Pause();
            else if (ask.Verb is IdeAsk.Undo or IdeAsk.Redo or IdeAsk.Delete or IdeAsk.Duplicate)
                WorldEdit(session, ask.Verb);
            else if (ask.Verb == IdeAsk.Fixture)
                session.GetComponent<Fixtures>().Value.Next();
            else if (panels.Ask(ask, session.GetComponent<ShaderPreview>().View is EffectPreview { Spine.Active: true } fx ? fx.Spine : null))
                continue;
            else if (IdeVerbs.CommandOf(ask.Verb) is { } command)
            {
                if (IdeVerbs.TransportVerb(command) is not null)
                    RunStripSystem.Press(command, session);
                else
                    toolbar.Press(command);
            }
        }
        Seek(session, ref seek);
        ShowWorldNotices(session);
    }

    /// <summary>SAVE/LOAD WORLD: asks the host's native file dialog, then hands the picked path to Storage's backup store.</summary>
    private void WorldFileAsk(Entity session, uint verb)
    {
        bool save = verb == IdeAsk.SaveWorld;
        if (WorldBackups.Store is not { } backups)
        {
            if (save)
                RunOf(session)?.SaveWorld("");
            else
                RunOf(session)?.LoadWorld("");
            return;
        }
        string suggested = backups.DefaultPath(WorldName(session));
        if (save)
            dialog.SaveWorld(suggested, path => PickWorld(path, save: true));
        else
            dialog.OpenWorld(System.IO.Path.GetDirectoryName(suggested) ?? suggested, path => PickWorld(path, save: false));
    }

    private void PickWorld(string path, bool save)
    {
        Entity session = Session.Shown(store);
        if (session.IsNull || RunOf(session) is not { } run)
            return;
        if (save)
            run.SaveWorld(path);
        else
            run.LoadWorld(path);
    }

    /// <summary>A world edit (Docs/engine.md step 4) on the game's world: undo, redo, or the picked entity deleted or duplicated with its subtree.</summary>
    private static void WorldEdit(Entity session, uint verb)
    {
        if (session.GetComponent<ShaderPreview>().View is not EffectPreview { Spine.Active: true } fx)
            return;
        uint picked = fx.Spine.Inspection.Entity;
        SpineEdit? edit = verb switch
        {
            IdeAsk.Undo => SpineEdit.Undo(),
            IdeAsk.Redo => SpineEdit.Redo(),
            IdeAsk.Delete when picked != 0 => SpineEdit.Delete(picked - 1),
            IdeAsk.Duplicate when picked != 0 => SpineEdit.Duplicate(picked - 1),
            _ => null,
        };
        if (edit is not null)
            fx.Spine.Run.Edit(edit);
    }

    private uint _edits;

    /// <summary>Shows what SAVE/LOAD WORLD reported as the stack's status, and a world edit the GPU refused.</summary>
    private void ShowWorldNotices(Entity session)
    {
        if (RunOf(session) is not { } run)
            return;
        while (run.TakeWorldNotice() is { } notice)
            session.AddComponent(new CompileStatus(notice.Text, notice.Good ? UiRole.Good : UiRole.Bad));
        if (session.GetComponent<ShaderPreview>().View is not EffectPreview { Spine.Stage.Edits: { } edits } || edits.Edits == _edits)
            return;
        _edits = edits.Edits;
        if (edits.Last is not (SpineEdits.EditStatus.Ok or SpineEdits.EditStatus.None))
            session.AddComponent(new CompileStatus($"edit {edits.Op?.ToString().ToLowerInvariant()}: {SpineEdits.Describe(edits.Last)}",
                edits.Last == SpineEdits.EditStatus.NotUndoable ? UiRole.Warn : UiRole.Bad));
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
}
