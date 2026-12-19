using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Canvas;
using Xanadu.Ui.Systems.Ui;
using Handle = Xanadu.Core.Maths.Handle;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// Keeps the session's editor on the open stack: when <see cref="Selected"/> moves, or the editor was closed
/// (<see cref="Session.Close"/>: revert, a move), it builds a fresh one on the stack's files, its edits if it has
/// some, else the folder's. A Spine stack runs on the IDE's game (<see cref="IdeGame"/>), which outlives the editors. It also does the explorer's wishes about the open stack's own files. It waits for the
/// tool's slots to be laid out, and rests while the docs cover the tool.
/// </summary>
internal sealed class SessionSystem : BaseSystem
{
    /// <summary>The editor draws above the ECS layer it sits on.</summary>
    public const int StageZ = UiLayers.Base + 1;

    private readonly EntityStore _store;
    private readonly ShaderToolLayout _ui;
    private readonly CanvasRenderer _renderer;
    private readonly Handle _canvasRoot;
    private readonly ToastSystem _toasts;
    private readonly PerfTracker _perf;
    private readonly ShaderGrid _grid;
    private readonly IdeGame _game;
    private readonly Entity _explorer;

    /// <summary>A text replaced in the first stack's files as it opens (<c>--edit=from=>to</c>), so a shot has edits to show.</summary>
    public static (string From, string To)? StartEdit { get; set; }

    /// <summary>The explorer's wishes about the open stack's files, heard while the UI ran.</summary>
    private readonly List<Action<ShaderCodeEditor>> _requested = [];

    public SessionSystem(EntityStore store, ShaderToolLayout ui, CanvasRenderer renderer, Handle canvasRoot, ToastSystem toasts, PerfTracker perf,
        ShaderGrid grid, Entity explorer, bool graph, bool triangles, IdeGame game)
    {
        (_store, _ui, _renderer, _canvasRoot, _toasts, _perf, _grid, _game, _explorer) = (store, ui, renderer, canvasRoot, toasts, perf, grid, game, explorer);
        Entity session = store.CreateEntity(new SessionEditor(), new ComparedVersion(-1), Tags.Get<ShaderSession, ToolSession>());
        session.SetTag<GraphShown>(graph);
        session.SetTag<TrianglesShown>(triangles);

        explorer.AddSignalHandler<OpenStackFile>(signal => _requested.Add(code => code.ShowFile(signal.Event.Name)));
        explorer.AddSignalHandler<MakeStackFile>(_ => _requested.Add(code => code.RequestNewFile()));
        explorer.AddSignalHandler<RenameStackFile>(signal => _requested.Add(code => code.RenameStackFile(signal.Event.Name, signal.Event.To)));
        explorer.AddSignalHandler<RemoveStackFile>(signal => _requested.Add(code => code.RemoveFile(signal.Event.Name)));
    }

    protected override void OnUpdateGroup()
    {
        Entity session = Session.Of(_store);
        // The editor waits for the game's place too: the IDE's world lays the viewport out (GameBarSystem).
        if (session.Tags.Has<Covered>() || !UiLayout.Settled(_ui.CodeSlot) || !UiLayout.Settled(_ui.SideSlot)
            || !UiLayout.Settled(_ui.Preview) || UiLayout.Box(_ui.Preview.Entity).Size.X <= 0)
            return;

        Entity open = Shelf.Open(_store);
        if (open.IsNull)
            return;
        if (session.GetComponent<SessionEditor>().Code is null || Session.Stack(session) != open)
            Build(session, open);

        ShaderCodeEditor code = session.GetComponent<SessionEditor>().Code!;
        Action<ShaderCodeEditor>[] requested = [.. _requested];
        _requested.Clear();
        foreach (Action<ShaderCodeEditor> action in requested)
            action(code);
    }

    /// <summary>A fresh editor on <paramref name="stack"/>, drawing under its own canvas item.</summary>
    private void Build(Entity session, Entity stack)
    {
        Session.Close(session);
        string path = Shelf.PathOf(stack);
        if (stack.Tags.Has<JustMade>())
        {
            stack.RemoveTag<JustMade>();
            _game.Claim(path);
        }
        List<StackFile> saved = ShaderStacks.Store.Read(path);
        stack.AddRelation(new StackFiles(FilesState.Saved, saved));
        List<StackFile> files = StackFiles.Of(stack, FilesState.Edited) ?? saved;
        if (StartEdit is var (from, to))
        {
            StartEdit = null;
            files = [.. files.Select(file => file with { Text = file.Text.Replace(from, to) })];
        }
        _perf.SetStack(path);

        Handle item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(item, _canvasRoot);
        CanvasServer.Current.SetZIndex(item, StageZ);
        // The IDE's world, one above the editor's item, draws the code; the code's boxes go over it.
        Handle boxes = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(boxes, _canvasRoot);
        CanvasServer.Current.SetZIndex(boxes, StageZ + 2);
        var slots = new ShaderEditorSlots(_ui.CodeSlot, _ui.BarSlot, _ui.Preview, _ui.SideSlot, _ui.DividerSlot, Column: false, Boxes: boxes);
        EffectPreview? effect = null;
        var code = new ShaderCodeEditor(session, item, slots, path, files, under =>
        {
            effect = new EffectPreview(_renderer, under, path, game: _game);
            effect.ShowOverlays(session.Tags.Has<TrianglesShown>(), session.Tags.Has<UvShown>());
            return effect;
        });
        code.SaveRequested += () => session.EmitSignal(new SaveStack());
        code.FileAdded += name => _explorer.EmitSignal(new NameNew(path, name));
        code.Toasts = _toasts;
        code.ShowsGraph = session.Tags.Has<GraphShown>();

        session.GetComponent<SessionEditor>() = new SessionEditor { Code = code, Effect = effect, Item = item, Boxes = boxes };
        session.GetComponent<ComparedVersion>().Value = -1;
        session.AddComponent(new Subject(stack));
        bool file = Shelf.Places(_store).GetComponent<ShaderPlaces>().Value.Any(place => place.Path == path && place.File);
        _ui.ShowStack(Shelf.ShortName(stack) + (file ? XsStack.Extension : ""));
        ToolbarSystem.ShowSize(session);
        _grid.Mark();
    }
}
