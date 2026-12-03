using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The code's shapes as handles over the preview (<see cref="SlangHandles"/>): the shape the
/// caret is in shows its own (size, radius, corner, points, and a move square, a turn arm and a
/// scale square) with its outline; the shape the GPU says is under the pointer (<see cref="ShapeSites.Picked"/>:
/// painted last among those the pointer is inside, else the nearest edge) is outlined, and a press takes it, puts
/// the caret on it and drags it. A drag writes into the code (a literal, or a step or argument
/// it adds) or into a tuned value, whole pixels, the drag one undo step. The handles are UI grips
/// on a layer of their own over the preview, on a frame that follows the preview's box, shown through the preview's
/// pan and zoom (<see cref="PanZoom"/>) as the shader is.
/// A shape is placed where the GPU drew it (<see cref="ShapeSites"/>: the compile marks each one, its first run's placement
/// reported back), else where the CPU works it out. A shape drawn in several places (panels, loops) has one live instance,
/// the last until another is pressed, whose handles show; the caret's shape's other instances draw as ghost outlines,
/// and pressing one makes it the live one. While a handle is held
/// the CPU leads where it can, the reports being frames late.
/// The code is read again only when the text, the preview's size, a tuned value, the reports or the library
/// changes, and the grips placed again only then, when the selected shape changes or the view moves.
/// </summary>
internal sealed class PreviewHandles
{
    private const float DotReach = 10, PickReach = 4;
    private static readonly Color Guide = Palette.PrimarySoft with { A = 0.7f };

    private readonly UiNode _layer, _frame, _outline, _arm, _hover, _pick;
    private readonly GhostOutlines _ghostOutlines;
    private readonly List<UiNode> _grips = [];

    /// <summary>The selected shape's handle each shown grip is.</summary>
    private readonly List<ChainHandle> _slots = [];

    /// <summary>The shape instances the GPU last said are under the pointer, each its site and which of the site's instances.</summary>
    private readonly ShapePicks _picks = new();

    private Rect2 _framed;
    private PanZoom _view = new();
    private TextBuffer? _buffer;
    private TextHistory? _history;
    private SlangHandleDrag? _drag;
    private Action _done = () => { };

    private readonly Func<string, int, IReadOnlyList<string>> _parameterNames;
    private readonly EditorTuning _tuning;
    private readonly DragPreview _preview;

    /// <summary>The shapes as last read (each site's live instance), the other instances, and what they were read from.</summary>
    private List<ChainHandles> _shapes = [];
    private List<(int Site, int Instance, ChainHandles Shape)> _ghosts = [];

    /// <summary>Each site's live instance, when one was pressed; else its last.</summary>
    private readonly Dictionary<int, int> _live = [];
    private Dictionary<ChainHandles, int> _siteOf = [];
    private (TextBuffer? Buffer, int Text, Vector2 Canvas, int Tuning, SlangHandleTags Tags)? _read;
    private Dictionary<int, List<SitedShape>> _reported = [];
    private ChainHandles? _selected;
    private bool _placed, _edited;

    /// <param name="parameterNames">The library's parameter names by call and argument.</param>
    /// <param name="tuning">The tuned values a shape may read, and that a drag may set.</param>
    /// <param name="preview">Runs the drag without compiling each pull.</param>
    public PreviewHandles(EntityStore entities, Func<string, int, IReadOnlyList<string>> parameterNames, EditorTuning tuning, DragPreview preview)
    {
        (_parameterNames, _tuning, _preview) = (parameterNames, tuning, preview);
        _layer = UiNode.Layer(entities, default, UiLayers.ShaderPreviewHandles, null, UiStage.Full).Theme(UiThemes.Tools);
        _frame = _layer.Column().IgnoreLayout();
        _outline = _frame.Shape([Vector2.Zero, Vector2.One], default, Guide, 1.5f).IgnoreLayout();
        _arm = _frame.Shape([Vector2.Zero, Vector2.One], default, Guide, 1.5f, closed: false).IgnoreLayout();
        _ghostOutlines = new GhostOutlines(_frame);
        _hover = _frame.Shape([Vector2.Zero, Vector2.One], default, Palette.PrimarySoft, 1.5f).IgnoreLayout();
        // The whole preview is the pick's to press, shown only while there is something under the pointer to take.
        _pick = _frame.Grip(0);
        _pick.Entity.AddSignalHandler<GripTaken>(signal => TakePicked(signal.Event.Pointer, signal.Event.Alt));
        _pick.Entity.AddSignalHandler<GripPulled>(signal => Pull(signal.Event.Pointer));
        _pick.Entity.AddSignalHandler<GripLetGo>(_ => LetGo());
        _switches = new PreviewSwitches(_frame, parameterNames);
    }

    public bool Dragging => _drag is not null;

    /// <summary>Where the caret starts in the shader's text (the shader tool's <c>--caret</c>), for a shot of a shape's handles.</summary>
    public static (int Line, int Column)? StartCaret { get; set; }

    /// <summary>The library's handle tags, read again with the library; the switches' buttons are made from them.</summary>
    public SlangHandleTags Tags
    {
        get => _tags;
        set
        {
            _tags = value;
            _switches.Use(value);
        }
    }

    private SlangHandleTags _tags = SlangHandleTags.FromSources([]);
    private readonly PreviewSwitches _switches;

    /// <summary>The canvas the shapes are drawn on: the stack's own [Target] when it has one, else the square.</summary>
    public Vector2? Target { private get; set; }

    private Vector2 Canvas => Target ?? _framed.Size;

    /// <summary>What the shape probe is asked (<see cref="ShapeSites.Canvas"/>): the preview's size and the pointer's pixel on it.</summary>
    public Vector4 Probe { get; private set; }

    /// <summary>
    /// Each frame: the shapes in <paramref name="buffer"/> (the shader's own text; null hides them)
    /// and their grips on <paramref name="preview"/>, seen through <paramref name="view"/>. <paramref name="done"/> runs when a drag ends.
    /// </summary>
    /// <paramref name="reports"/> are the shown material's, where the shape sites come back; <paramref name="pointer"/>
    /// is where the pointer is over the preview (null when it isn't), which the GPU picks a shape at.
    public void Follow(Rect2 preview, PanZoom view, TextBuffer? buffer, TextHistory history, Action done, MaterialReports? reports, Vector2? pointer)
    {
        bool reread = Reported(reports);
        if (view.Pan != _view.Pan || view.Zoom != _view.Zoom)
            (_view, _placed) = (view, false);

        if (preview != _framed && preview.Size.X > 0)
        {
            _framed = preview;
            _frame.Box(preview);
        }

        (_buffer, _history, _done) = (buffer, history, done);
        if (buffer is not null && StartCaret is var (startLine, startColumn))
        {
            StartCaret = null;
            buffer.Place(Math.Min(startLine, buffer.Lines.Count - 1), startColumn);
        }

        var read = (buffer, buffer?.Version ?? -1, Canvas, _tuning.Version, Tags);
        if (_read != read || reread)
        {
            _read = read;
            Read(buffer);
            _placed = false;
        }

        Vector2 picked = pointer is { } over ? Seen(over) + Canvas * 0.5f : new Vector2(-1e6f);
        Probe = new Vector4(Canvas.X, Canvas.Y, picked.X, picked.Y);
        Pick(pointer is null ? null : reports, buffer);

        ChainHandles? selected = Selected(buffer);
        if (_placed && ReferenceEquals(selected, _selected))
            return;
        _placed = true;
        _selected = selected;
        _slots.Clear();
        _slots.AddRange(selected?.Handles ?? []);
        Show(selected);
        ShowPicked();
        _switches.Show(selected?.Chain, buffer, history, done);
    }

    /// <summary><paramref name="text"/> with its draggable numbers as uniforms, its shapes marked as a compile marks them.</summary>
    public SlangDragLift Lift(string text)
    {
        SlangDragLift lifted = SlangDragLift.Of(text, Tags, _parameterNames, _tuning.Values);
        return lifted with { Text = Sited(lifted.Text) };
    }

    /// <summary><paramref name="text"/> with each shape marked to report where the GPU put it.</summary>
    public string Sited(string text) => ShapeSites.Sited(text, Tags);

    /// <summary>Takes what the GPU found under the pointer from <paramref name="reports"/> (none without them), the top one outlined while nothing is held.</summary>
    private void Pick(MaterialReports? reports, TextBuffer? buffer)
    {
        List<(int, int)> under = [];
        if (buffer is not null && _drag is null && reports?.TryGet(ShapeSites.List, out ReadOnlySpan<byte> bytes) == true)
        {
            foreach ((int site, SitedShape shape) in ShapeSites.Under(bytes, PickReach / _view.Zoom))
            {
                if (_reported.TryGetValue(site, out List<SitedShape>? instances) && instances.IndexOf(shape) is var instance and >= 0
                    && Instance(site, instance) is { } found && ShapeLooks.Movable(found))
                    under.Add((site, instance));
            }
        }

        if (_picks.Set(under))
            _placed = false;
    }

    /// <summary>The shape that is <paramref name="site"/>'s <paramref name="instance"/>: the live one, or a ghost.</summary>
    private ChainHandles? Instance(int site, int instance)
    {
        foreach ((int ghostSite, int ghostInstance, ChainHandles ghost) in _ghosts)
        {
            if (ghostSite == site && ghostInstance == instance)
                return ghost;
        }

        return _shapes.Find(shape => _siteOf[shape] == site);
    }

    /// <summary>Takes the latest shape sites from <paramref name="reports"/>; true when they moved.</summary>
    private bool Reported(MaterialReports? reports)
    {
        Dictionary<int, List<SitedShape>> reported = reports?.TryGet(ShapeSites.List, out ReadOnlySpan<byte> bytes) == true
            ? ShapeSites.Read(bytes)
            : [];
        if (reported.Count == _reported.Count
            && reported.All(site => _reported.TryGetValue(site.Key, out List<SitedShape>? had) && had.SequenceEqual(site.Value)))
            return false;
        _reported = reported;
        return true;
    }

    /// <summary>Every shape in the text the GPU reported or the CPU can place, with its handles: each site's live instance, and its others as ghosts.</summary>
    private void Read(TextBuffer? buffer)
    {
        (_shapes, _ghosts, _siteOf) = ([], [], []);
        if (buffer is null)
            return;
        List<ShapeChain> chains = SlangShapeChains.Find(buffer.Text, Tags, _tuning.Values);
        for (int site = 0; site < chains.Count; site++)
        {
            List<SitedShape> instances = _reported.TryGetValue(site, out List<SitedShape>? found) ? found : [];
            int live = Live(site);
            SitedShape? drawn = live >= 0 ? instances[live] : null;
            if (_drag is not null && drawn is { } held && ShapePlacement.FirstRun(chains[site], Canvas) is { } predicted)
                drawn = held with { Run = predicted };
            if (SlangHandles.Of(chains[site], Tags, _parameterNames, Canvas, drawn) is not { } shape)
                continue;
            _shapes.Add(shape);
            _siteOf[shape] = site;
            for (int other = 0; other < instances.Count; other++)
            {
                if (other != live && SlangHandles.Of(chains[site], Tags, _parameterNames, Canvas, instances[other]) is { } ghost)
                    _ghosts.Add((site, other, ghost));
            }
        }
    }

    /// <summary>Which of <paramref name="site"/>'s instances is live: the one pressed, else its last.</summary>
    private int Live(int site)
    {
        int count = _reported.TryGetValue(site, out List<SitedShape>? found) ? found.Count : 0;
        return _live.TryGetValue(site, out int pressed) && pressed < count ? pressed : count - 1;
    }

    /// <summary>The shape being dragged, else the innermost one the caret is in.</summary>
    private ChainHandles? Selected(TextBuffer? buffer)
    {
        if (buffer is null)
            return null;
        int caret = TextPlaces.Offset(buffer.Lines, buffer.Line, buffer.Column);
        ChainHandles? selected = null;
        foreach (ChainHandles shape in _shapes)
        {
            if (_drag is { } drag ? drag.ChainStart == shape.Chain.Start : shape.Chain.Holds(caret))
                selected = shape;
        }

        return selected;
    }

    public void Delete()
    {
        _switches.Dispose();
        UiLayout.DeleteSubtree(_layer.Entity);
    }

    private void Show(ChainHandles? selected)
    {
        while (_grips.Count < _slots.Count)
            _grips.Add(MakeGrip(_grips.Count));
        for (int i = 0; i < _grips.Count; i++)
        {
            UiNode grip = _grips[i];
            bool shown = i < _slots.Count;
            UiLayout.SetHidden(grip.Entity, !shown);
            if (!shown)
                continue;
            grip.At(_view.Shown(_slots[i].At));
            ShapeLooks.Look(grip.Entity, _slots[i].Kind);
        }

        UiLayout.SetHidden(_outline.Entity, selected is null);
        UiLayout.SetHidden(_arm.Entity, selected is null);
        ShowGhosts(selected);
        if (selected is null)
            return;
        _outline.Reshape([.. ShapeLooks.Outline(selected).Select(_view.Shown)]);
        Vector2 top = selected.Placement.Apply(new Vector2(0, -selected.Extent.Y));
        int turn = selected.Handles.FindIndex(handle => handle.Kind == HandleKind.Turn);
        Vector2 end = turn < 0 ? top : selected.Handles[turn].At;
        _arm.Reshape([_view.Shown(top), _view.Shown(end)]);
    }

    /// <summary>The selected shape's other instances, as faint outlines.</summary>
    private void ShowGhosts(ChainHandles? selected)
    {
        int site = selected is null ? -1 : _siteOf[selected];
        _ghostOutlines.Show([.. _ghosts.Where(ghost => ghost.Site == site).Select(ghost => ghost.Shape)], _view);
    }

    /// <summary>The picked shape outlined, and the preview pressable while there is one (the handles, reaching less, are taken first).</summary>
    private void ShowPicked()
    {
        ChainHandles? picked = _picks.Top is var (site, instance) ? Instance(site, instance) : null;
        UiLayout.SetHidden(_hover.Entity, picked is null);
        UiLayout.SetHidden(_pick.Entity, picked is null && _drag is null);
        if (picked is not null)
            _hover.Reshape([.. ShapeLooks.Outline(picked).Select(_view.Shown)]);
        _pick.At(Vector2.Zero);
        _pick.Entity.GetComponent<UiGrip>().Reach = _framed.Size.Length() * 0.5f;
    }

    private UiNode MakeGrip(int slot)
    {
        UiNode grip = _frame.Grip(DotReach);
        grip.Entity.AddSignalHandler<GripTaken>(signal => Take(slot, signal.Event));
        grip.Entity.AddSignalHandler<GripPulled>(signal => Pull(signal.Event.Pointer));
        grip.Entity.AddSignalHandler<GripLetGo>(_ => LetGo());
        return grip;
    }

    /// <summary>A press on one of the selected shape's handles starts its drag; an Alt+press cycles to the shape under it.</summary>
    private void Take(int slot, GripTaken taken)
    {
        if (taken.Alt)
            TakePicked(taken.Pointer, alt: true);
        else if (slot < _slots.Count && _selected is { } shape)
            Drag(shape, _slots[slot], taken.Pointer);
    }

    /// <summary>
    /// A press on the picked shape (with <paramref name="alt"/>, the one under the selected shape): it becomes its
    /// site's live instance, the caret goes onto it, and it is moved from where it is.
    /// </summary>
    private void TakePicked(Vector2 pointer, bool alt)
    {
        (int, int)? selected = _selected is { } current && _siteOf[current] is var at ? (at, Live(at)) : null;
        if ((alt ? _picks.After(selected) : _picks.Top) is not var (site, instance) || _buffer is null)
            return;
        _live[site] = instance;
        _placed = false;
        Read(_buffer);
        if (_shapes.Find(shape => _siteOf[shape] == site) is not { } shape)
            return;
        (int line, int column) = TextPlaces.Place(_buffer.Lines, shape.Chain.Start);
        _buffer.Place(line, column);
        int move = shape.Handles.FindIndex(own => own.Kind == HandleKind.Move);
        if (move >= 0)
            Drag(shape, shape.Handles[move], pointer);
    }

    private void Drag(ChainHandles shape, ChainHandle taken, Vector2 pointer)
    {
        (_drag, _edited) = (SlangHandleDrag.Take(shape, taken, Seen(pointer), _parameterNames), false);
        _history?.Hold();
        _preview.Grab();
    }

    /// <summary>The held handle's new value, written into the code as it is now, or into its tuned value.</summary>
    private void Pull(Vector2 pointer)
    {
        if (_drag is not { } drag || _buffer is not { } buffer)
            return;
        List<ShapeChain> chains = SlangShapeChains.Find(buffer.Text, Tags, _tuning.Values);
        int at = chains.FindIndex(found => found.Start == drag.ChainStart);
        float[] value = drag.Pull(Seen(pointer), Canvas);
        if (at < 0 || drag.Edit(chains[at], value, _parameterNames) is not { } edit)
            return;
        _edited = true;
        if (edit.Uniform is { } uniform)
        {
            _tuning.Set(uniform, edit.Value);
            return;
        }

        _preview.Set(at, drag.Handle.Key, SlangHandles.Rounded(drag.Handle.Kind, edit.Value));
        (int line, int from) = TextPlaces.Place(buffer.Lines, edit.From);
        (int endLine, int to) = TextPlaces.Place(buffer.Lines, edit.To);
        if (endLine == line && buffer.Lines[line][from..to] != edit.Text)
            buffer.Edit(line, from, to, edit.Text);
    }

    /// <summary>The pointer as the shader has it: from the preview's middle, the view's pan and zoom undone.</summary>
    private Vector2 Seen(Vector2 pointer) => _view.Seen(pointer - _framed.GetCenter());

    private void LetGo()
    {
        if (_drag is null)
            return;
        _drag = null;
        _preview.LetGo();
        _history?.LetGo();
        if (_edited)
            _done();
    }
}
