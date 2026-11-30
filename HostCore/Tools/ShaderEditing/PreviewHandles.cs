using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The code's shapes as handles over the preview (<see cref="SlangHandles"/>): the shape the
/// caret is in shows its own (size, radius, corner, points, and a move square, a turn arm and a
/// scale square) with its outline; every shape placed is somewhere to press, which puts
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
    private const float DotReach = 10, LeastBody = 14;
    private static readonly Color Guide = Palette.PrimarySoft with { A = 0.7f }, Ghost = Palette.PrimarySoft with { A = 0.3f };

    private readonly UiNode _layer, _frame, _outline, _arm;
    private readonly List<UiNode> _grips = [], _ghostOutlines = [];

    /// <summary>
    /// What each shown grip is: its shape, and its handle, or null for the shape's body; its site, and for a ghost's body
    /// the instance it is (else -1).
    /// </summary>
    private readonly List<(ChainHandles Shape, ChainHandle? Handle, int Site, int Instance)> _slots = [];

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
    private bool _placed;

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
        _switches = new PreviewSwitches(_frame);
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

    private Vector2 Canvas => _framed.Size;

    /// <summary>
    /// Each frame: the shapes in <paramref name="buffer"/> (the shader's own text; null hides them)
    /// and their grips on <paramref name="preview"/>, seen through <paramref name="view"/>. <paramref name="done"/> runs when a drag ends.
    /// </summary>
    /// <paramref name="reports"/> are the shown material's, where the shape sites come back.
    public void Follow(Rect2 preview, PanZoom view, TextBuffer? buffer, TextHistory history, Action done, IReadOnlyDictionary<string, byte[]>? reports)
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

        ChainHandles? selected = Selected(buffer);
        if (_placed && ReferenceEquals(selected, _selected))
            return;
        _placed = true;
        _selected = selected;
        _slots.Clear();
        // Ghosts first, so a live body over one is taken before it.
        foreach ((int site, int instance, ChainHandles ghost) in _ghosts)
        {
            if (Movable(ghost))
                _slots.Add((ghost, null, site, instance));
        }

        foreach (ChainHandles shape in _shapes)
        {
            if (Movable(shape))
                _slots.Add((shape, null, _siteOf[shape], -1));
        }

        // The caret's shape's own handles last: they are drawn over the bodies and, being smaller, taken first.
        foreach (ChainHandle handle in selected?.Handles ?? [])
            _slots.Add((selected!, handle, _siteOf[selected!], -1));
        Show(selected);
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

    /// <summary>Takes the latest shape sites from <paramref name="reports"/>; true when they moved.</summary>
    private bool Reported(IReadOnlyDictionary<string, byte[]>? reports)
    {
        Dictionary<int, List<SitedShape>> reported = reports?.TryGetValue(ShapeSites.List, out byte[]? bytes) == true && bytes is not null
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
            int live = _live.TryGetValue(site, out int pressed) && pressed < instances.Count ? pressed : instances.Count - 1;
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

    private static bool Movable(ChainHandles shape) => shape.HasExtent && shape.Handles.Exists(handle => handle.Kind == HandleKind.Move);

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
            (ChainHandles shape, ChainHandle? handle, _, _) = _slots[i];
            grip.At(_view.Shown(handle?.At ?? shape.Origin));
            grip.Entity.GetComponent<UiGrip>().Reach = handle is null ? Body(shape) * _view.Zoom : DotReach;
            Look(grip.Entity, handle?.Kind);
        }

        UiLayout.SetHidden(_outline.Entity, selected is null);
        UiLayout.SetHidden(_arm.Entity, selected is null);
        ShowGhosts(selected);
        if (selected is null)
            return;
        _outline.Reshape([.. Outline(selected).Select(_view.Shown)]);
        Vector2 top = selected.Placement.Apply(new Vector2(0, -selected.Extent.Y));
        int turn = selected.Handles.FindIndex(handle => handle.Kind == HandleKind.Turn);
        Vector2 end = turn < 0 ? top : selected.Handles[turn].At;
        _arm.Reshape([_view.Shown(top), _view.Shown(end)]);
    }

    /// <summary>The selected shape's other instances, as faint outlines.</summary>
    private void ShowGhosts(ChainHandles? selected)
    {
        int site = selected is null ? -1 : _siteOf[selected];
        List<ChainHandles> ghosts = [.. _ghosts.Where(ghost => ghost.Site == site).Select(ghost => ghost.Shape)];
        while (_ghostOutlines.Count < ghosts.Count)
            _ghostOutlines.Add(_frame.Shape([Vector2.Zero, Vector2.One], default, Ghost, 1f).IgnoreLayout());
        for (int i = 0; i < _ghostOutlines.Count; i++)
        {
            UiLayout.SetHidden(_ghostOutlines[i].Entity, i >= ghosts.Count);
            if (i < ghosts.Count)
                _ghostOutlines[i].Reshape([.. Outline(ghosts[i]).Select(_view.Shown)]);
        }
    }

    /// <summary>How near a press has to be to a shape's centre to take its body: its size, as placed.</summary>
    private static float Body(ChainHandles shape) =>
        MathF.Max(MathF.Max(shape.Extent.X, shape.Extent.Y) * shape.Placement.Scale, LeastBody);

    /// <summary>The placement handles are squares, the shape's own dots; a body has no look.</summary>
    private static void Look(Entity grip, HandleKind? kind)
    {
        bool square = kind is HandleKind.Move or HandleKind.Scale, dot = kind is not null && !square;
        if (grip.Tags.Has<GripSquare>() != square)
        {
            if (square) grip.AddTag<GripSquare>(); else grip.RemoveTag<GripSquare>();
        }

        if (grip.Tags.Has<GripDot>() != dot)
        {
            if (dot) grip.AddTag<GripDot>(); else grip.RemoveTag<GripDot>();
        }
    }

    /// <summary>The shape's edge as placed: a ring for one sized by a radius, else its box.</summary>
    private static Vector2[] Outline(ChainHandles shape)
    {
        Vector2 e = shape.Extent;
        bool round = shape.Handles.Exists(handle => handle.Kind == HandleKind.Radius);
        const int Segments = 48;
        Vector2[] local = round
            ? [.. Enumerable.Range(0, Segments).Select(i => e.X * new Vector2(MathF.Cos(i * MathF.Tau / Segments), MathF.Sin(i * MathF.Tau / Segments)))]
            : [new(-e.X, -e.Y), new(e.X, -e.Y), new(e.X, e.Y), new(-e.X, e.Y)];
        return [.. local.Select(shape.Placement.Apply)];
    }

    private UiNode MakeGrip(int slot)
    {
        UiNode grip = _frame.Grip(DotReach);
        grip.Entity.AddSignalHandler<GripTaken>(signal => Take(slot, signal.Event.Pointer));
        grip.Entity.AddSignalHandler<GripPulled>(signal => Pull(signal.Event.Pointer));
        grip.Entity.AddSignalHandler<GripLetGo>(_ => LetGo());
        return grip;
    }

    /// <summary>A press on a grip: a handle starts its drag; a shape's body puts the caret on it and moves it.</summary>
    private void Take(int slot, Vector2 pointer)
    {
        if (slot >= _slots.Count || _buffer is null)
            return;
        (ChainHandles shape, ChainHandle? handle, int site, int instance) = _slots[slot];
        if (instance >= 0)
        {
            // A ghost pressed becomes its site's live instance, and is dragged from where it is.
            _live[site] = instance;
            _placed = false;
            Read(_buffer);
        }

        if (handle is null)
        {
            (int line, int column) = TextPlaces.Place(_buffer.Lines, shape.Chain.Start);
            _buffer.Place(line, column);
            int move = shape.Handles.FindIndex(own => own.Kind == HandleKind.Move);
            handle = move < 0 ? null : shape.Handles[move];
        }

        if (handle is not { } taken)
            return;
        _drag = SlangHandleDrag.Take(shape, taken, Seen(pointer), _parameterNames);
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
        if (edit.Uniform is { } uniform)
        {
            _tuning.Set(uniform, edit.Value);
            return;
        }

        _preview.Set(at, drag.Handle.Parameter, SlangHandles.Rounded(drag.Handle.Kind, value));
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
        _done();
    }
}
