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
/// carry out what it asked. <c>--then</c>'s <c>tap</c> and <c>drag</c> press the world
/// with a scripted pointer (<see cref="BarScript"/>), in the world's pixels, and <c>type</c> and <c>key</c> press its keys,
/// so a shot can check the whole way round.
/// </summary>
internal sealed class GameBarSystem(EntityStore store, ShaderToolLayout ui, IdeWorld world, MoonWorks.Input.Inputs inputs, GameRequests requests, ExplorerSystem explorer, ManualSystem manual, Func<bool> terminal) : BaseSystem
{
    /// <summary>Presses for the world from <c>--then</c>, in its own pixels, done in turn.</summary>
    public static Queue<BarScript> Scripted { get; } = new();

    /// <summary>Whether a scripted press is under way, or its asks may still be on their way back.</summary>
    public static bool Scripting => Scripted.Count > 0 || _scriptFrame >= 0;

    private static int _scriptFrame = -1;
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
            // No stack loads while a project is picked, so a scripted press for the card is taken here.
            if (!Scripting && RunStripSystem.Then.TryPeek(out var then) && then.Bar is { } bar)
            {
                RunStripSystem.Then.Dequeue();
                Scripted.Enqueue(bar);
            }
        }
        if (area.Size.X <= 0 || area.Size.Y <= 0)
            return;
        while (ui.Shows.TryDequeue(out int slot))
            world.Send(IdeRequest.Show, slot);
        List<EditorGroup> codeViews = session.IsNull || session.GetComponent<SessionEditor>().Code is null ? [] : CodeViews.Of(session);
        world.Code.Show([.. codeViews.Select(view => view.Editor)]);
        SendCodeChrome(session, codeViews);
        (Vector2 pointer, bool over, uint? held, MoonWorks.Input.ScanCode? key) = Script(area) ?? Pointer(session, codeViews);
        List<IdeRequest> requested = world.Tick(inputs, area, pointer, over, keys: !terminal(), Tick.time, held, key);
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
    private (Vector2, bool, uint?, MoonWorks.Input.ScanCode?) Pointer(Entity session, List<EditorGroup> codeViews)
    {
        PointerAt caught = ui.IdeCatch.Entity.GetComponent<PointerAt>();
        if (world.Holds && !UiLayout.IsHidden(ui.IdeCatch))
            return (caught.In(UiLayout.Box(ui.IdeCatch.Entity)), caught.Over, null, null);
        if (world.Code.Pointer() is { } code)
            return (code, true, null, null);
        // The game's widgets are pressed on the world's canvas, over the host's picture of the game.
        if (!session.IsNull && session.Tags.Has<Designing>() && session.GetComponent<SessionEditor>().Code is { } shown
            && shown.PreviewPointer.Entity is var game && game.TryGetComponent(out PointerAt onGame) && onGame.Over)
            return (onGame.In(UiLayout.Box(game)), true, null, null);
        PointerAt at = ui.IdeArea.Entity.GetComponent<PointerAt>();
        Vector2 point = at.In(UiLayout.Box(ui.IdeArea.Entity));
        if (_press.Follow(at, at.Over && !OverPanel(point, codeViews)))
            return (point, true, null, null);
        return (new Vector2(-1e4f), false, null, null);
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

    /// <summary>The scripted pointer this frame, if a script runs: where (on the window), the buttons held, and the key held (a key script's).</summary>
    private (Vector2, bool, uint?, MoonWorks.Input.ScanCode?)? Script(Rect2 area)
    {
        if (_scriptFrame < 0 && Scripted.Count == 0)
            return null;
        _scriptFrame++;
        BarScript script = Scripted.Peek();
        if (script.At(_scriptFrame) is not var (at, held, key))
        {
            Scripted.Dequeue();
            _scriptFrame = -1;
            return null;
        }
        if (_scriptFrame == 0 && script.Text != 0)
            world.Type(script.Text);
        return (area.Position + at, true, held, key);
    }
}

/// <summary>The IDE world's slots (<c>ide.requests</c>' <c>IdeSlot*</c>): where its dock lays out the host's own panels.</summary>
internal static class IdeSlot
{
    public const int Viewport = 0, Explorer = 1, Resources = 2, Code = 3, Inspect = 4, Data = 5, Perf = 6, Output = 7, World = 8, Timeline = 9, Design = 10, Properties = 11, Manual = 12, Count = 13;
}

/// <summary>
/// A scripted press on the IDE's world (<c>--then=tap:x:y</c>, <c>rtap:x:y</c> with <see cref="Buttons"/> the right one,
/// or <c>drag:x0:y:x1</c> with <c>:y1</c> to end on another line, in its pixels: the shell's centre from its top-left): the pointer goes to <see cref="From"/>,
/// presses, moves to <see cref="To"/> over
/// <see cref="Moving"/> frames, lets go, then waits while the asks come back. A key script (<c>type:text</c>, a script a
/// character, or <c>key:Name</c>) holds <see cref="Key"/> instead, the pointer off the world; <c>text:words</c> types
/// <see cref="Text"/>, a script a character, into the field that has the keys.
/// </summary>
internal readonly record struct BarScript(Vector2 From, Vector2 To, uint Buttons = 1, MoonWorks.Input.ScanCode? Key = null, uint Text = 0)
{
    private const int Moving = 8, Waiting = 16;

    /// <summary>A script holding <paramref name="key"/> with the pointer off the world.</summary>
    public static BarScript Press(MoonWorks.Input.ScanCode key) => new(new Vector2(-1e4f), new Vector2(-1e4f), 0u, key);

    /// <summary>A script typing <paramref name="character"/> with the pointer off the world.</summary>
    public static BarScript Type(char character) => new(new Vector2(-1e4f), new Vector2(-1e4f), 0u, Text: character);

    /// <summary>Where the pointer is on script frame <paramref name="frame"/> (from 0), the buttons and key it holds; null once done.</summary>
    public (Vector2 At, uint Held, MoonWorks.Input.ScanCode? Key)? At(int frame) => frame switch
    {
        <= 1 => (From, 0u, null),
        <= 2 + Moving => (Vector2.Lerp(From, To, (frame - 2) / (float)Moving), Buttons, Key),
        <= 3 + Moving + Waiting => (To, 0u, null),
        _ => null,
    };
}
