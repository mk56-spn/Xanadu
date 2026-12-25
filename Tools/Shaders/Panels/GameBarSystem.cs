using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core.Storage;
using Xanadu.Host;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The IDE's own Spine world (<see cref="IdeWorld"/>) over the whole window: each frame it gives the world the
/// pointer (where none of the host's panels are), the keys (not while the terminal has them), what its panels show of
/// the game (<see cref="GameBarState"/>) and the panels asked to come forward; puts the host's own panels where the
/// world's page laid their slots out, hiding those it doesn't show; while the world holds the pointer (a menu, a
/// drag), lets it have it wherever it is (<see cref="ShaderToolLayout.IdeCatch"/>); and has <see cref="GameRequests"/>
/// carry out what it asked.
/// </summary>
internal sealed class GameBarSystem(EntityStore store, ShaderToolLayout ui, IdeWorld world, MoonWorks.Input.Inputs inputs, GameRequests requests, ExplorerSystem explorer, ManualSystem manual, Func<bool> terminal) : BaseSystem
{
    private readonly Rect2?[] _placed = new Rect2?[IdeSlot.Count];
    private bool _started;
    private bool? _holds;
    private PressOwner _press;

    protected override void OnUpdateGroup()
    {
        Rect2 area = UiLayout.Box(ui.IdeArea.Entity);
        Entity session = Session.Shown(store);
        world.State = session.IsNull ? default : GameBarState.Of(session);
        // While the UI section shows, these are done to the scene's source, whatever the world could undo.
        if (world.Design.Shows)
            world.State.Flags |= IdeGameRow.CanUndo | IdeGameRow.CanRedo | IdeGameRow.Picked;
        Entity places = Shelf.Places(store);
        bool picking = places.Tags.Has<PickingProject>();
        ui.Head.Project = IdeGameRow.Words.Of(ProjectSystem.OpenName(store));
        world.Head = ui.Head;
        if (picking)
        {
            world.State.Flags |= IdeGameRow.Picking;
            world.Projects = ProjectSystem.Rows(store);
        }
        if (area.Size.X <= 0 || area.Size.Y <= 0)
            return;
        while (ui.Shows.TryDequeue(out int slot))
            world.Send(IdeRequest.Show, slot);
        List<EditorGroup> codeViews = session.IsNull || session.GetComponent<SessionEditor>().Code is null ? [] : CodeViews.Of(session);
        world.Code.Show([.. codeViews.Select(view => view.Editor)]);
        SendCodeChrome(session, codeViews);
        (Vector2 pointer, bool over) = Pointer(session, codeViews);
        List<IdeRequest> requested = world.Tick(inputs, area, pointer, over, keys: !terminal(), Tick.time);
        Place(picking);
        // The world's explorer took the keys: the code lets go of them, as it does for a press elsewhere.
        if (world.Types)
            foreach (Entity editor in store.Query().AllTags(Tags.Get<TextEditorFocused>()).ToEntityList())
                editor.RemoveTag<TextEditorFocused>();
        foreach (IdeRequest request in requested)
        {
            if (request.Verb == IdeRequest.Projects)
                ProjectSystem.Request(store);
            else if (request.Verb == IdeRequest.OpenManual)
                manual.Choose(request.Key);
            else if (request.Verb == IdeRequest.Project)
                places.EmitSignal(new PickProject((int)request.Value));
            else if (request.Verb is >= IdeRequest.Explore and <= IdeRequest.RemoveFile)
                explorer.Requested(request);
            else if (IdeCodeRequest.FromRow(request.Verb, request.Key) is { } codeReq && codeReq.View < codeViews.Count)
                codeViews[codeReq.View].Strip.Request(codeReq.Kind, codeReq.Tab);
        }
        requests.Do(requested, session);
    }

    private void SendCodeChrome(Entity session, List<EditorGroup> codeViews)
    {
        if (session.IsNull || session.GetComponent<SessionEditor>().Code is not { } code)
        {
            world.CodeChrome.SetStrips([]);
            world.CodeChrome.SetStatus("", default, -1, -1);
            return;
        }
        bool splits = codeViews.Count < CodeViews.Most;
        world.CodeChrome.SetStrips([.. codeViews.Select(view => view.Strip.Row(splits))]);
        (string text, Color colour, int line, int column) = ChromeSystem.StatusOf(session, code);
        world.CodeChrome.SetStatus(text, UiPaint.Resolve(colour, UiThemes.All[UiThemes.IndexOf(UiThemes.Tools)]), line, column);
    }

    /// <summary>
    /// The pointer as the world gets it: anywhere while it holds it (the catcher over everything says where), over the
    /// body where none of the host's panels is shown (they take the pointer over their own slots), or nowhere. A press
    /// stays whose it was when it began (<see cref="PressOwner"/>).
    /// </summary>
    private (Vector2, bool) Pointer(Entity session, List<EditorGroup> codeViews)
    {
        PointerAt caught = ui.IdeCatch.Entity.GetComponent<PointerAt>();
        if (world.Holds && !UiLayout.IsHidden(ui.IdeCatch))
            return (caught.In(UiLayout.Box(ui.IdeCatch.Entity)), caught.Over);
        if (world.Code.Pointer() is { } code)
            return (code, true);
        // The game's widgets are pressed on the world's canvas, over the host's picture of the game.
        if (!session.IsNull && session.Tags.Has<Designing>() && session.GetComponent<SessionEditor>().Code is { } shown
            && shown.PreviewPointer.Entity is var game && game.TryGetComponent(out PointerAt onGame) && onGame.Over)
            return (onGame.In(UiLayout.Box(game)), true);
        PointerAt at = ui.IdeArea.Entity.GetComponent<PointerAt>();
        Vector2 point = at.In(UiLayout.Box(ui.IdeArea.Entity));
        if (_press.Follow(at, at.Over && !OverPanel(point, codeViews)))
            return (point, true);
        return (new Vector2(-1e4f), false);
    }

    private bool OverPanel(Vector2 point, List<EditorGroup> codeViews)
    {
        for (int slot = 0; slot < _placed.Length; slot++)
        {
            if (_placed[slot] is not { } box || !box.HasPoint(point))
                continue;
            if (slot == IdeSlot.Code && (UiLayout.Box(ui.BarSlot.Entity).HasPoint(point) || codeViews.Exists(view => view.Strip.Box.HasPoint(point))))
                return false;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Each of the host's panels where the world laid its slot out, or hidden while its tab is behind or a project is being
    /// picked (once the world has laid out at all: until then they keep still); the catcher while the world holds the pointer.
    /// </summary>
    private void Place(bool picking)
    {
        _started |= world.Place(IdeSlot.Viewport) is not null || world.Place(IdeSlot.Code) is not null;
        for (int slot = 0; _started && slot < IdeSlot.Count; slot++)
        {
            Rect2? place = picking ? null : world.Place(slot);
            if (place == _placed[slot])
                continue;
            _placed[slot] = place;
            if (ui.Slot(slot) is not { } node)
                continue;
            node.Hidden(place is null);
            if (place is { } box)
                node.Box(box);
        }
        if (_holds != world.Holds)
        {
            _holds = world.Holds;
            ui.IdeCatch.Hidden(!world.Holds);
        }
    }
}

/// <summary>The IDE world's slots (<c>ide.requests</c>' <c>IdeSlot*</c>): where its dock lays out the host's own panels.</summary>
internal static class IdeSlot
{
    public const int Viewport = 0, Explorer = 1, Resources = 2, Code = 3, Inspect = 4, Data = 5, Perf = 6, Output = 7, World = 8, Timeline = 9, Design = 10, Properties = 11, Manual = 12, Count = 13;
}
