using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The UI section's host side (<c>Assets/Shaders/Spine/ide/design.xs</c>): while it shows, the open stack's <c>scene</c>
/// blocks are its tree (<see cref="DesignScenes"/>), the running game's layout is its canvas
/// (<see cref="SpineSceneWidgets"/>), and each act done there is written into the source (<see cref="DesignEdits"/>), one
/// undo step each. The text is the only document: once it is compiled the game starts again, so it spawns what the text
/// says. The game renders at its full size meanwhile and gets neither pointer nor keys.
/// </summary>
internal sealed class DesignSystem(EntityStore store, IdeWorld world) : BaseSystem
{
    /// <summary>How long a game just started may show other entities than its source has before it is started again.</summary>
    private const long StaleMs = 1500;

    private readonly DesignScenes _scenes = new();
    private Entity _session;
    private Tags _sizes;

    /// <summary>The selected widget, by its place in the source; a scene itself is -1 in it.</summary>
    private (Entity File, string Scene, int Number)? _selected;

    /// <summary>The file edited last, which undo is about.</summary>
    private Entity _edited;
    private bool _respawn;
    private long _startedAt;
    private string _note = "";

    protected override void OnUpdateGroup()
    {
        IdeDesignLink link = world.Design;
        Entity session = Session.Shown(store);
        ShaderCodeEditor? code = session.IsNull ? null : session.GetComponent<SessionEditor>().Code;
        SpinePreview? spine = code is not null && session.GetComponent<ShaderPreview>().View is EffectPreview { Spine: { } shown } ? shown : null;
        if (!link.Shows || code is null || spine is null || session != _session)
            Leave();
        if (!link.Shows || code is null || spine is null)
        {
            while (link.Next() is not null) { }
            return;
        }
        if (_session.IsNull)
            Enter(session);
        spine.Widgets.Wanted = true;

        if (_scenes.Read(session))
            Reselect();
        while (link.Next() is { } act)
        {
            Do(act);
            // The acts after it named rows as they were before.
            if (_scenes.Read(session))
                Reselect();
        }

        bool compiled = Follow(session, code, spine);
        Show(link, spine, compiled, session);
    }

    /// <summary>An ask of the game's that is the design's while the section shows: undo and redo of the text, the selected widget deleted or copied.</summary>
    public bool Takes(IdeRequest request)
    {
        if (_session.IsNull || request.Verb is not (IdeRequest.Undo or IdeRequest.Redo or IdeRequest.Delete or IdeRequest.Duplicate))
            return false;
        if (request.Verb is IdeRequest.Delete or IdeRequest.Duplicate)
        {
            if (SelectedRow() is var row and >= 0)
                Do(new DesignAct(request.Verb == IdeRequest.Delete ? DesignAct.Delete : DesignAct.Copy, (uint)row, 0, DesignAct.NoRow, default));
            return true;
        }
        Entity file = !_edited.IsNull ? _edited : _selected?.File ?? default;
        if (file.IsNull)
            return true;
        bool undo = request.Verb == IdeRequest.Undo, done = undo ? Texts.History(file).Undo() : Texts.History(file).Redo();
        _note = done ? undo ? "Undone" : "Redone" : undo ? "Nothing to undo" : "Nothing to redo";
        if (done)
            Compile();
        return true;
    }

    private void Enter(Entity session)
    {
        (_session, _note) = (session, "");
        _sizes = session.Tags;
        Size(session, full: true, half: false, quarter: false);
        session.AddTag<Designing>();
        if (session.GetComponent<SessionEditor>().Code is { Inspector: { On: true } inspector })
            inspector.Flip();
        // Delete and Ctrl+Z are the design's, not the code's behind it.
        foreach (Entity editor in store.Query().AllTags(Tags.Get<TextEditorFocused>()).ToEntityList())
            editor.RemoveTag<TextEditorFocused>();
    }

    private void Leave()
    {
        if (_session.IsNull)
            return;
        _session.RemoveTag<Designing>();
        Size(_session, _sizes.Has<SizeFull>(), _sizes.Has<SizeHalf>(), _sizes.Has<SizeQuarter>());
        if (_session.GetComponent<ShaderPreview>().View is EffectPreview fx)
            fx.Spine.Widgets.Wanted = false;
        _scenes.Forget();
        (_session, _selected, _edited, _respawn) = (default, null, default, false);
    }

    private static void Size(Entity session, bool full, bool half, bool quarter)
    {
        session.SetTag<SizeFull>(full);
        session.SetTag<SizeHalf>(half);
        session.SetTag<SizeQuarter>(quarter);
        ToolbarSystem.ShowSize(session);
    }

    private int SelectedRow() => _selected is var (file, scene, number)
        ? _scenes.Rows.ToList().FindIndex(r => r.File == file && r.Scene == scene && r.Number == number) : -1;

    /// <summary>The text changed: a selection that is gone from it is dropped, and a stack just opened starts at its first scene.</summary>
    private void Reselect()
    {
        if (SelectedRow() < 0)
            _selected = _scenes.Rows is [var first, ..] ? (first.File, first.Scene, -1) : null;
    }

    private void Do(DesignAct act)
    {
        IReadOnlyList<DesignRow> rows = _scenes.Rows;
        DesignRow? row = act.Row < rows.Count ? rows[(int)act.Row] : null;
        if (act.Act == DesignAct.NewScreen)
        {
            Shelf.Places(store).EmitSignal(new MakeStack(ShaderStacks.FolderOf(Shelf.PathOf(Session.Stack(_session))), Screen: true));
            return;
        }
        if (act.Act == DesignAct.Select || act.Act == DesignAct.SelectParent)
        {
            Select(act.Act == DesignAct.Select ? row : row is { Parent: >= 0 } ? rows[row.Parent] : row);
            return;
        }
        if (rows.Count == 0)
        {
            _note = "This file has no scene to add to: New screen makes one";
            return;
        }

        DesignEdit? edit = new DesignEdits(rows, WidgetOf).Of(act, row);
        if (edit is not { } done)
            return;
        _note = done.Said;
        if (done.Text is not { } text || text == Texts.Buffer(done.File).Text)
            return;
        Change(done.File, text);
        _selected = (done.File, done.Scene, done.Number);
        Compile();
    }

    private void Select(DesignRow? row)
    {
        _selected = row is null ? null : (row.File, row.Scene, row.Number);
        // The code opens at what was last selected.
        if (row is not null)
            Texts.Buffer(row.File).Place((row.Node?.Line ?? row.Block.Line) - 1, 0);
    }

    /// <summary>Puts <paramref name="text"/> in where it differs, as one undo step.</summary>
    private void Change(Entity file, string text)
    {
        TextBuffer buffer = Texts.Buffer(file);
        TextHistory history = Texts.History(file);
        string[] lines = text.Split('\n');
        int most = Math.Min(lines.Length, buffer.Lines.Count), from = 0, tail = 0;
        while (from < most - 1 && buffer.Lines[from] == lines[from])
            from++;
        while (tail < most - from - 1 && buffer.Lines[^(tail + 1)] == lines[^(tail + 1)])
            tail++;
        // What was typed before is a step of its own.
        history.After(typing: false, 0f);
        buffer.Place(from, 0);
        int last = buffer.Lines.Count - 1 - tail;
        buffer.Place(last, buffer.Lines[last].Length, extend: true);
        buffer.Insert(string.Join('\n', lines[from..^tail]));
        buffer.Place(from, 0);
        history.After(typing: false, 0f);
        _edited = file;
    }

    private void Compile()
    {
        _respawn = true;
        _session.AddTag<CompileNow>();
    }

    /// <summary>Starts the game again once it is compiled from the source as it stands; whether it is.</summary>
    private bool Follow(Entity session, ShaderCodeEditor code, SpinePreview spine)
    {
        CompileState state = session.GetComponent<CompileState>();
        if (state.Running is not null || state.CompiledVersion != code.Version || session.Tags.Has<CompileNow>() || !spine.Active)
            return false;
        // The code was edited by hand, so what the game spawned before isn't what the source has now.
        bool stale = spine.Widgets.All.Count > 0 && !spine.Widgets.All.Any(w => RowOf(w) >= 0) && Environment.TickCount64 - _startedAt > StaleMs;
        if (_respawn || stale)
        {
            spine.Run.Reset();
            spine.Widgets.Forget();
            (_respawn, _startedAt) = (false, Environment.TickCount64);
        }
        return spine.Widgets.All.Count > 0;
    }

    /// <summary>The row of a widget the game laid out; -1 when its scene has other entities now.</summary>
    private int RowOf(SceneWidget widget)
    {
        for (int i = 0; i < _scenes.Rows.Count; i++)
            if (_scenes.Rows[i] is var row && row.Number == widget.Number && row.Scene == widget.Scene)
                return row.Block.Shape == widget.Shape ? i : -1;
        return -1;
    }

    private SceneWidget? WidgetOf(DesignRow row)
    {
        SpinePreview spine = ((EffectPreview)_session.GetComponent<ShaderPreview>().View).Spine;
        foreach (SceneWidget widget in spine.Widgets.All)
            if (widget.Scene == row.Scene && widget.Number == row.Number && widget.Shape == row.Block.Shape)
                return widget;
        return null;
    }

    private void Show(IdeDesignLink link, SpinePreview spine, bool compiled, Entity session)
    {
        int selected = SelectedRow();
        var widgets = new List<IdeDesignWidget>();
        uint picked = 0;
        foreach (SceneWidget widget in spine.Widgets.All)
        {
            if (widget.Order == 0 || RowOf(widget) is not (>= 0 and var at))
                continue;
            DesignRow row = _scenes.Rows[at];
            widgets.Add(new IdeDesignWidget(widget.Rect, (uint)at, (uint)row.Size, row.IsRoot(_scenes.Rows) ? DesignAct.NoRow : (uint)row.Parent,
                (row.Container ? IdeDesignWidget.Container : 0) | (widget.Stacked ? IdeDesignWidget.Stacked : 0)
                    | (widget.Horizontal ? IdeDesignWidget.Horizontal : 0) | (widget.Free || row.IsRoot(_scenes.Rows) ? IdeDesignWidget.Free : 0)));
            if (at == selected && picked == 0)
                picked = widget.Entity + 1;
        }

        // INSPECT shows the selected widget's components, and writes what is changed there into the scene too.
        if (picked != 0 && spine.Inspection.Entity != picked)
            spine.Inspection.Choose(picked - 1);
        link.Show(_scenes.Shown(selected));
        link.Selected = selected < 0 ? DesignAct.NoRow : (uint)selected;
        link.Widgets = [.. widgets];
        link.Target = spine.Fixed ?? (1920, 1080);
        link.Busy = !compiled;
        link.NoScene = _scenes.Rows.Count == 0;
        bool failed = session.TryGetComponent(out CompileStatus status) && status.Colour == UiRole.Bad;
        link.Note = _scenes.Problem is { } problem ? "Fix the code first: " + problem
            : failed ? "It doesn't compile: " + (session.GetComponent<SessionEditor>().Code!.ShownProblems is [var first, ..] ? first.Message : status.Text)
            : _note.Length > 0 ? _note
            : link.NoScene ? "This file has no scene. New screen makes a file with one."
            : "Drag widgets into containers, or drag their edges to resize";
    }
}
