using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The tool's buttons (<see cref="ToolCommand"/>), and the action palette doing the same by name (<see cref="Press"/>):
/// heard while the UI runs, done in the update on the session. What they switch (the graph, the overlays) is a tag on
/// the session, so it carries over to the next stack; saving and reverting are the session's signals.
/// </summary>
internal sealed class ToolbarSystem : BaseSystem, IDisposable
{
    private readonly EntityStore _store;
    private readonly ShaderToolLayout _ui;
    private readonly ShaderGrid _grid;
    private readonly ShaderDocs _docs;
    private readonly IDisposable _presses;
    private readonly List<ToolCommand> _pressed = [];

    public ToolbarSystem(EntityStore store, ShaderToolLayout ui, ShaderGrid grid, ShaderDocs docs)
    {
        (_store, _ui, _grid, _docs) = (store, ui, grid, docs);
        _presses = UiCommandEvents.OnPressed<ToolCommand>(store, (command, _, _) => Press(command));
    }

    public void Dispose() => _presses.Dispose();

    /// <summary>Does <paramref name="command"/> in the next update, as if its button were pressed.</summary>
    public void Press(ToolCommand command) => _pressed.Add(command);

    protected override void OnUpdateGroup()
    {
        ToolCommand[] pressed = [.. _pressed];
        _pressed.Clear();
        foreach (ToolCommand command in pressed)
            Do(command);
    }

    private void Do(ToolCommand command)
    {
        Entity session = Session.Of(_store);
        SessionEditor editor = session.GetComponent<SessionEditor>();
        if (editor.Code is not { } code)
            return;
        switch (command)
        {
            case ToolCommand.Explorer or ToolCommand.Resources: _ui.ShowLeft(command); break;
            case ToolCommand.Data or ToolCommand.Perf or ToolCommand.Output: _ui.ShowFooter(command, toggle: true); break;
            case ToolCommand.Browse: _grid.Show(true); return;
            case ToolCommand.Code: session.RemoveTag<GraphShown>(); code.ShowCode(); _ui.ShowView(ShaderViewMode.Code); break;
            case ToolCommand.Graph: session.AddTag<GraphShown>(); code.ShowsGraph = true; _ui.ShowView(ShaderViewMode.Graph); break;
            case ToolCommand.Spirv:
                session.RemoveTag<GraphShown>();
                code.ShowSpirv();
                _ui.ShowView(code.ShowsSpirv ? ShaderViewMode.Spirv : ShaderViewMode.Code);
                break;
            case ToolCommand.Triangles: Flip<TrianglesShown>(session, _ui.TrianglesButton); break;
            case ToolCommand.Uv: Flip<UvShown>(session, _ui.UvButton); break;
            case ToolCommand.Docs: _docs.System.Toggle(); break;
            case ToolCommand.Inspect: _ui.InspectButton.Chosen(code.Inspector.Flip()); break;
            case ToolCommand.Fixture: session.GetComponent<Fixtures>().Value.Next(); break;
            case ToolCommand.Save: session.EmitSignal(new SaveStack()); break;
            case ToolCommand.Revert: session.EmitSignal(new RevertStack()); return;
            case ToolCommand.Pause or ToolCommand.Step or ToolCommand.RunFast or ToolCommand.Reset or ToolCommand.NodeBack or ToolCommand.NodeOn:
                RunStripSystem.Press(command, session);
                break;
        }
        code.Focus();
    }

    /// <summary>Flips an overlay: bright blue while it shows (the buttons at rest are muted).</summary>
    private static void Flip<T>(Entity session, UiNode button) where T : struct, ITag
    {
        bool on = !session.Tags.Has<T>();
        session.SetTag<T>(on);
        button.Chosen(on);
        session.GetComponent<SessionEditor>().Effect?.ShowOverlays(session.Tags.Has<TrianglesShown>(), session.Tags.Has<UvShown>());
    }
}
