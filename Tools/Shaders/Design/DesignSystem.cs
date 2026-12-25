using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Ecs.Ui;
using XSlang.Frames;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The UI section's host side (<c>Assets/Shaders/Spine/ide/design.xs</c>): while it shows, the open stack's <c>scene</c>
/// blocks are edited live. An act is a step of the document (<see cref="SceneDocument"/>), shown as the tree
/// (<see cref="DesignScenes"/>), and the same edit of the running game (<see cref="DesignWorld"/>), which goes on; undo and
/// redo take a step in both. The source is written from the document off the frame when it is saved
/// (<see cref="DesignSource"/>), and at once when the files are about to be left. A program compiled from it meanwhile waits
/// (<see cref="HoldsProgram"/>): the game has the edits already. The game renders at its full size and gets neither pointer
/// nor keys.
/// </summary>
internal sealed class DesignSystem : BaseSystem
{
    /// <summary>How long the sets of one property are one step.</summary>
    private const long BurstMs = 750;

    private readonly EntityStore _store;
    private readonly IdeWorld _ide;
    private readonly DesignFiles _files = new();
    private readonly DesignScenes _scenes = new();
    private readonly DesignWorld _game = new();
    private readonly DesignSource _source;
    private readonly DesignProps _props;
    private Entity _session;
    private Tags _sizes;

    /// <summary>The selected widget; a scene itself has no key.</summary>
    private (string File, string Scene, uint Key)? _selected;

    private uint _group = (uint)Environment.TickCount | 1u;
    private (uint Key, string Field, long At) _burst;
    private string _note = "";

    /// <summary>Since when the game is waited for; 0 when it isn't. A wait too short to wonder about isn't said.</summary>
    private long _waitsSince;
    private const long WonderMs = 500;

    public DesignSystem(EntityStore store, IdeWorld ide)
    {
        (_store, _ide, _source) = (store, ide, new DesignSource(_files, _game));
        _props = new DesignProps(file => Texts.Buffer(_files.Text(file)).Text);
        Entity session = Session.Of(store);
        session.AddSignalHandler<SaveStack>(_ =>
        {
            if (session.Tags.Has<EditsWaiting>())
                _source.Save();
        });
        session.AddSignalHandler<SettleFiles>(_ => Settle());
        session.AddSignalHandler<RevertStack>(_ => Drop());
        session.AddSignalHandler<DropEdits>(_ => Drop());
    }

    protected override void OnUpdateGroup()
    {
        IdeDesignLink link = _ide.Design;
        Entity session = Session.Shown(_store);
        ShaderCodeEditor? code = session.IsNull ? null : session.GetComponent<SessionEditor>().Code;
        SpinePreview? spine = code is not null && session.GetComponent<ShaderPreview>().View is EffectPreview { Spine: { } shown } ? shown : null;
        if (!link.Shows || code is null || spine is null || session != _session)
            Leave();
        if (!link.Shows || code is null || spine is null)
        {
            while (link.Next() is not null) { }
            (link.Drawn, link.HasGame) = (null, false);
            if (spine is not null && _source.Starts)
                _source.Follow(session, code!, spine, shows: false);
            return;
        }
        if (_session.IsNull)
            Enter(session);
        spine.Widgets.Wanted = true;

        Read(session);
        while (link.Next() is { } act)
            Do(act, spine);
        _source.Write(session, code);
        _note = _source.TakeSays() ?? _note;
        bool runs = _source.Follow(session, code, spine, shows: true);
        Show(link, spine, runs, session);
    }

    /// <summary>An ask of the game's that is the section's while it shows: undo and redo, the selected widget deleted or copied, and the game started again, from the scenes as they are.</summary>
    public bool Takes(IdeRequest request)
    {
        if (_session.IsNull)
            return false;
        SpinePreview spine = ((EffectPreview)_session.GetComponent<ShaderPreview>().View).Spine;
        switch (request.Verb)
        {
            case IdeRequest.Delete or IdeRequest.Duplicate:
                if (SelectedRow() is var row and >= 0)
                    Do(new DesignAct(request.Verb == IdeRequest.Delete ? DesignAct.Delete : DesignAct.Copy, (uint)row, 0, DesignAct.NoRow, default), spine);
                return true;
            case IdeRequest.Undo or IdeRequest.Redo:
                Step(request.Verb == IdeRequest.Undo);
                return true;
            case IdeRequest.Reset:
                _source.Rebuild();
                if (_session.GetComponent<CompileState>().GaveUp)
                    _session.AddTag<CompileNow>();
                return true;
            case IdeRequest.AddKind or IdeRequest.RemoveKind or IdeRequest.Spawn or IdeRequest.Unparent or IdeRequest.ParentPick:
                _note = "Scenes are edited here: add and move widgets on the canvas";
                return true;
            default:
                return false;
        }
    }

    private void Enter(Entity session)
    {
        (_session, _note) = (session, "");
        _sizes = session.Tags;
        Size(session, full: true, half: false, quarter: false);
        session.AddTag<Designing>();
        if (session.GetComponent<SessionEditor>().Code is { Inspector: { On: true } inspector })
            inspector.Flip();
        // Delete and Ctrl+Z are the section's, not the code's behind it.
        foreach (Entity editor in _store.Query().AllTags(Tags.Get<TextEditorFocused>()).ToEntityList())
            editor.RemoveTag<TextEditorFocused>();
    }

    private void Leave()
    {
        if (_session.IsNull)
            return;
        Entity session = _session;
        Settle();
        Drop();
        _session = default;
        session.RemoveTag<Designing>();
        Size(session, _sizes.Has<SizeFull>(), _sizes.Has<SizeHalf>(), _sizes.Has<SizeQuarter>());
        if (session.GetComponent<ShaderPreview>().View is EffectPreview fx)
            (fx.Spine.Widgets.Wanted, fx.Spine.Seen) = (false, null);
    }

    /// <summary>
    /// The files are about to be read or left: what waits goes into the code now, and the game's entities get the numbers
    /// they have there. The code opens at what was selected.
    /// </summary>
    private void Settle()
    {
        if (_session.IsNull || _files.Document is not { } document || _session.GetComponent<SessionEditor>().Code is not { } code)
            return;
        bool waited = document.Unwritten.Any();
        if (_files.Flush() is { } problem)
            _session.AddComponent(new CompileStatus($"some widgets edited couldn't be written into the code: {problem}", UiRole.Bad));
        Dictionary<string, (uint, IReadOnlyList<uint>)> scenes = _files.Spawned().ToDictionary(s => s.Name, s => (s.Shape, s.Keys));
        if (_source.Steady && _game.Settled && _session.GetComponent<ShaderPreview>().View is EffectPreview { Spine.Active: true } fx)
            _game.Leave(fx.Spine, scenes);
        else
            _source.Starts = true;
        if (_selected is var (file, scene, key) && _files.LineOf(file, scene, key) is { } line)
            Texts.Buffer(_files.Text(file)).Place(line - 1, 0);
        if (waited && Session.Stack(_session) is { IsNull: false } stack)
        {
            if (StackFiles.Of(stack, FilesState.Saved) is { } saved && ChangesSystem.Same(saved, code.Files))
                StackFiles.Drop(stack, FilesState.Edited);
            else
                stack.AddRelation(new StackFiles(FilesState.Edited, code.Files));
        }
        Drop(keepsGame: true);
    }

    /// <summary>Lets go of the document, whatever isn't written; the game starts again unless what it shows is in the code.</summary>
    private void Drop(bool keepsGame = false)
    {
        if (_session.IsNull)
            return;
        _source.Starts |= !keepsGame && _files.Document is not null;
        _files.Forget();
        _scenes.Forget();
        StackFiles.Drop(_session, FilesState.Drafted);
        _session.RemoveTags(Tags.Get<EditsWaiting, HoldsProgram>());
        _source.Drop();
        (_selected, _note) = (null, "");
    }

    private static void Size(Entity session, bool full, bool half, bool quarter)
    {
        session.SetTag<SizeFull>(full);
        session.SetTag<SizeHalf>(half);
        session.SetTag<SizeQuarter>(quarter);
        ToolbarSystem.ShowSize(session);
    }

    /// <summary>Takes in texts changed by anything else: values changed in the same scenes join the document, others start it again.</summary>
    private void Read(Entity session)
    {
        DesignTexts read = _files.Read(session);
        if (read == DesignTexts.Same)
            return;
        // What was changed is not in the game yet, so its program is shown when it is compiled.
        session.RemoveTag<HoldsProgram>();
        StackFiles.Drop(session, FilesState.Drafted);
        _scenes.ReadPrefabs(session);
        if (read == DesignTexts.New)
        {
            _note = _files.TakeParted() ?? _note;
            _source.Restarted();
            _game.Start(_files.Spawned(), runsOn: !_source.Starts);
        }
        else if (read == DesignTexts.Values)
            _source.Rebuild();
        session.SetTag<EditsWaiting>(_files.Document!.Unwritten.Any());
        List();
    }

    private void List()
    {
        // What was selected may be gone: then the nearest it was in that isn't.
        var around = new List<DesignRow>();
        for (int at = SelectedRow(); at >= 0; at = _scenes.Rows[at].Parent)
            around.Add(_scenes.Rows[at]);
        _scenes.List(_files);
        foreach (DesignRow row in around)
            if (SelectedRow() < 0)
                Select(row);
        if (SelectedRow() < 0)
            Select(_scenes.Rows.FirstOrDefault());
    }

    private int SelectedRow() => _selected is var (file, scene, key)
        ? _scenes.Rows.ToList().FindIndex(r => r.File == file && r.Scene == scene && r.Key == key) : -1;

    private void Do(DesignAct act, SpinePreview spine)
    {
        IReadOnlyList<DesignRow> rows = _scenes.Rows;
        DesignRow? row = act.Row < rows.Count ? rows[(int)act.Row] : null;
        if (act.Act is DesignAct.SetProp or DesignAct.SetText)
            Set(act);
        else if (act.Act == DesignAct.NewScreen)
            Shelf.Places(_store).EmitSignal(new MakeStack(ShaderStacks.FolderOf(Shelf.PathOf(Session.Stack(_session))), Screen: true));
        else if (act.Act is DesignAct.Select or DesignAct.SelectParent)
            Select(act.Act == DesignAct.Select ? row : row is { Parent: >= 0 } ? rows[row.Parent] : row);
        else if (rows.Count == 0 && _scenes.TooBig is null)
            _note = "This file has no scene to add to: New screen makes one";
        else if (rows.Count > 0 && new DesignEdits(rows, _files.Document!, r => WidgetOf(r, spine), spine.Fixed ?? (1920, 1080)).Of(act, row) is { } edit)
            Do(edit, act.Act == DesignAct.Nudge ? Burst(edit.Of.Key, "nudge") : ++_group);
    }

    /// <summary>One act: a step of the document, and its edits of the game.</summary>
    /// <param name="selects">Whether what it was done to is selected; a field left for another widget is not its widget's.</param>
    private void Do(DesignEdit edit, uint group, bool selects = true)
    {
        _note = edit.Said;
        if (edit.Changes.Count == 0)
            return;
        if (_files.Document!.Do(group, edit.Of.File, edit.Of.Scene, edit.Changes, out string? refused) is not { } step)
        {
            _note = refused!;
            return;
        }
        _game.Do(step, edit.Rows);
        if (selects)
            _selected = (edit.Of.File, edit.Of.Scene, edit.Selects);
        Edited();
    }

    /// <summary>A line of the properties panel was set.</summary>
    private void Set(DesignAct act)
    {
        IReadOnlyList<DesignRow> rows = _scenes.Rows;
        if (_props.Of(act, rows, file => _files.Document!.Names(file)) is var (edit, what))
            Do(edit, Burst(edit.Of.Key, what), selects: false);
    }

    /// <summary>The group of a set of one field: that of the one before, when it was just now.</summary>
    private uint Burst(uint key, string field)
    {
        long now = Environment.TickCount64;
        if (_burst.Key != key || _burst.Field != field || now - _burst.At > BurstMs)
            _group++;
        _burst = (key, field, now);
        return _group;
    }

    private void Step(bool undo)
    {
        if (_files.Document is not { } document)
            return;
        _burst = default;
        _props.Forget();
        if ((undo ? document.Undo() : document.Redo()) is { } step)
        {
            _note = undo ? "Undone" : "Redone";
            _game.Step(step, undo);
            Edited();
            return;
        }
        // Before this document there was the text: a step of its history is another program.
        bool done = _files.StepText(undo);
        _note = done ? undo ? "Undone" : "Redone" : undo ? "Nothing to undo" : "Nothing to redo";
        if (!done)
            return;
        _source.Starts = true;
        _session.AddTag<CompileNow>();
    }

    private void Edited()
    {
        _source.Edited();
        bool waits = _files.Document!.Unwritten.Any();
        _session.SetTag<EditsWaiting>(waits);
        if (!waits)
            StackFiles.Drop(_session, FilesState.Drafted);
        List();
    }

    private void Select(DesignRow? row) => _selected = row is null ? null : (row.File, row.Scene, row.Key);

    private SceneWidget? WidgetOf(DesignRow row, SpinePreview spine)
    {
        foreach (SceneWidget widget in spine.Widgets.All)
            if (widget.Scene == row.Scene && _game.KeyOf(widget) == row.Key)
                return widget;
        return null;
    }

    private void ShowProps(IdePropsLink link, DesignRow? row, SpinePreview spine)
    {
        SpinePicked? picked = row is not null && spine.Inspection.Picked is { } shown && SceneWriteBack.SceneOf(shown) is var (scene, number, shape)
            && scene == row.Scene && _game.KeyOf(scene, (uint)number, shape) == row.Key ? shown : null;
        Vector2 within = row is { Parent: >= 0 } && WidgetOf(row, spine) is { } own
            ? new Vector2(own.Rect.X, own.Rect.Y) - (WidgetOf(_scenes.Rows[row.Parent], spine) is { } around ? new Vector2(around.Rect.X, around.Rect.Y) : default) : default;
        _props.Show(link, row, picked, spine.Plan, within);
    }

    private void Show(IdeDesignLink link, SpinePreview spine, bool runs, Entity session)
    {
        int selected = SelectedRow();
        var widgets = new List<IdeDesignWidget>();
        var places = new Dictionary<(string, uint), int>();
        for (int i = 0; i < _scenes.Rows.Count; i++)
            places.TryAdd((_scenes.Rows[i].Scene, _scenes.Rows[i].Key), i);
        uint picked = 0;
        foreach (SceneWidget widget in spine.Widgets.All)
        {
            if (widget.Order == 0 || _game.KeyOf(widget) is not { } key || !places.TryGetValue((widget.Scene, key), out int at))
                continue;
            DesignRow row = _scenes.Rows[at];
            widgets.Add(new IdeDesignWidget(widget.Rect, (uint)at, (uint)row.Size, row.IsRoot(_scenes.Rows) ? DesignAct.NoRow : (uint)row.Parent,
                (row.Container ? IdeDesignWidget.Container : 0) | (widget.Stacked ? IdeDesignWidget.Stacked : 0)
                    | (widget.Horizontal ? IdeDesignWidget.Horizontal : 0) | (widget.Free || row.IsRoot(_scenes.Rows) ? IdeDesignWidget.Free : 0)));
            if (at == selected && picked == 0)
                picked = widget.Entity + 1;
        }

        // The properties are what the game says of the entity it inspects.
        if (picked != 0 && spine.Inspection.Entity != picked)
            spine.Inspection.Choose(picked - 1);
        ShowProps(link.Props, selected < 0 ? null : _scenes.Rows[selected], spine);
        link.Show(_scenes.Shown(selected));
        link.Selected = selected < 0 ? DesignAct.NoRow : (uint)selected;
        link.Widgets = [.. widgets];
        link.Target = spine.Fixed ?? (1920, 1080);
        // Filling the window, the game is shown whole.
        link.Drawn = session.GetComponent<SessionEditor>().Code!.PreviewFills ? null : link.View;
        spine.Seen = link.Drawn is var (left, scale) ? new Rect2(left, new Vector2(link.Target.Width, link.Target.Height) * scale) : null;
        (link.HasGame, link.Busy) = (true, !runs);
        link.NoScene = _scenes.Rows.Count == 0;
        link.Unsaved = _files.Document!.Waiting is var waiting and > 0 ? waiting
            : Session.Stack(session) is { IsNull: false } stack && StackFiles.Of(stack, FilesState.Edited) is not null ? IdeDesignLink.TextOnly : 0;
        bool failed = session.TryGetComponent(out CompileStatus status) && status.Colour == UiRole.Bad;
        _waitsSince = _source.Waits is null ? 0 : _waitsSince == 0 ? Environment.TickCount64 : _waitsSince;
        bool compiles = session.GetComponent<CompileState>().Running is not null;
        link.Note = _files.Problem is { } problem ? "Fix the code first: " + problem
            : _source.Waits is { } waits && (compiles || !failed) && Environment.TickCount64 - _waitsSince > WonderMs ? waits
            : session.GetComponent<CompileState>().GaveUp ? "The compile got stuck and was given up: Reset tries again"
            : failed ? session.GetComponent<SessionEditor>().Code!.ShownProblems is [var first, ..] ? "It doesn't compile: " + first.Message : status.Text
            : _scenes.TooBig is { } big && _scenes.Rows.Count == 0 ? $"{big} has over {IdeDesignLink.Most - 1} widgets: edit it in Source"
            : _source.Trouble is { } trouble ? trouble
            : _note.Length > 0 ? _note
            : link.NoScene ? "This file has no scene. New screen makes a file with one."
            : "Drag widgets or their edges. The wheel zooms, a middle drag pans";
    }
}
