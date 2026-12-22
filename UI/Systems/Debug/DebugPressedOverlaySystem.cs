using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems.Input;
using static Xanadu.Core.Theme.UiMetrics;
using static Xanadu.Ui.Ecs.Ui.Tree.UiSpecs;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Debug;

/// <summary>
/// The F3 panels: the running GPU world first (<see cref="GpuWorldPane"/>), and on a second tab the CPU ECS and
/// system metrics beside the archetype table. They are ordinary ECS UI, tagged <see cref="DebugUi"/> so that what
/// they report leaves them out.
/// </summary>
public sealed partial class DebugPressedOverlaySystem : QuerySystem<Rectangle, Position>
{
    /// <summary>Above the F4 boxes, so they do not tint the panels.</summary>
    private const int FontSize = UiType.Body;
    private const int NameLength = 32;

    private static readonly Vector2 TopLeft = new(UiMetrics.Space.Lg, UiMetrics.Space.Lg);

    private readonly EntityStore _store;
    private readonly SystemRoot? _systems;
    private readonly IFpsSource? _fpsSource;
    private readonly IOverlayPageSource? _paging;
    private readonly IGpuMemorySource? _gpuMemory;
    private readonly IFramePhaseSource? _phases;
    private readonly IVisualItemFactory? _visuals;
    private readonly OverlayLatch _latch;
    private readonly Dictionary<BaseSystem, string> _names = [];
    private readonly ArchetypeQuery _debug;
    private readonly ArchetypeQuery _dirty;
    private readonly ArchetypeQuery _moved;
    private readonly ArchetypeQuery _input;
    private readonly ArchetypeQuery _pressed;
    private readonly ArchetypeQuery _containers;
    private readonly ArchetypeQuery _layoutDirty;

    private readonly ArchetypeTable _archetypes = new();
    private readonly GpuWorldPane _gpu;
    private readonly List<int> _sampleIds = [];
    private double _elapsedMs;
    private bool _pageUpHeld;
    private bool _pageDownHeld;
    private bool _selectUpHeld;
    private bool _selectDownHeld;
    private bool _sortHeld;

    private Entity _layer;

    /// <summary>A closed layer, hidden until the next update deletes it.</summary>
    private Entity _closing;
    private DebugTable _archetypeTable = null!;
    private Entity _archetypeTitle;
    private Entity _pageLine;
    private UiNode _detail;
    private ArchetypeRow? _detailFor;

    public DebugPressedOverlaySystem(
        IOverlayToggleSource toggle,
        EntityStore store,
        SystemRoot? systems = null,
        IFpsSource? fpsSource = null,
        IOverlayPageSource? paging = null,
        IVisualItemFactory? visuals = null,
        IGpuMemorySource? gpuMemory = null,
        IFramePhaseSource? phases = null,
        IGpuWorldView? gpuWorld = null)
    {
        _gpuMemory = gpuMemory;
        _phases = phases;
        _latch = new OverlayLatch(toggle);
        _store = store;
        _systems = systems;
        _fpsSource = fpsSource;
        _paging = paging;
        _visuals = visuals;
        _gpu = new GpuWorldPane(gpuWorld, paging);

        var debug = Tags.Get<DebugUi>();
        _debug = store.Query().WithDisabled().AllTags(debug);
        _dirty = store.Query<Rectangle>().AllTags(Tags.Get<Dirty>()).WithoutAnyTags(debug);
        _moved = store.Query<VisualItem>().AllTags(Tags.Get<Moved>()).WithoutAnyTags(debug);
        _input = store.Query<Rectangle>().AllTags(Tags.Get<TakesInput>()).WithoutAnyTags(debug);
        _pressed = store.Query<Rectangle>().AllTags(Tags.Get<Pressed>()).WithoutAnyTags(debug);
        _containers = store.Query<UiContainer>().WithoutAnyTags(debug);
        _layoutDirty = store.Query<UiContainer>().AllTags(Tags.Get<LayoutDirty>()).WithoutAnyTags(debug);
    }

    protected override void OnUpdate()
    {
        DeleteClosed();
        _latch.Update();
        if (!_latch.Visible)
        {
            Close();
            return;
        }

        if (_layer.IsNull)
            Open();

        _elapsedMs += Tick.deltaTime * 1000.0;
        _gpu.Update(Tick.deltaTime, (long)_elapsedMs);
        if (_gpu.Shown)
            return;

        _archetypes.Refresh(_store, (long)_elapsedMs);
        RefreshMetrics(Tick.deltaTime);
        RefreshArchetypes();
    }

    private void Open()
    {
        UiNode layer = UiNode.Layer(_store, default, UiLayers.DebugPressed, _visuals, UiStage.Full)
            .Tag<DebugUi>()
            .Theme(UiThemes.Debug);
        _layer = layer.Entity;

        float panelHeight = UiStage.Full.Height - TopLeft.Y * 2 - UiMetrics.Control.Sm - Space.Sm;
        var body = new Column(gap: Space.Sm, cross: Cross.Start);
        var metrics = new Column(
            gap: Space.Sm,
            pad: Space.Sm,
            cross: Cross.Start,
            height: panelHeight,
            tone: Tone.Solid,
            style: n => n.Border(UiRole.Edge).Input())
        {
            new Label("F3 ECS DEBUG", UiType.Section, ink: Ink.Accent),
            new Scroll(width: TreeWidth, grow: 1) { body },
        };
        var archetypes = new Column(
            gap: Space.Sm,
            pad: Space.Sm,
            cross: Cross.Start,
            tone: Tone.Solid,
            style: n => n.Border(UiRole.Edge).Input());

        // Pinned by its top left corner, so it grows right and down with its contents. An app without a GPU view has
        // the ECS panels alone.
        var ecs = new Row(gap: Space.Md, cross: Cross.Start) { metrics, archetypes };
        string[] names = _gpu.Available ? ["GPU", "ECS"] : ["ECS"];
        var tabs = new Tabs(names, style: n => n.At(TopLeft).AnchorTop().AnchorLeft());
        if (_gpu.Available)
            tabs.Add(_gpu.Spec(panelHeight));
        tabs.Add(ecs);
        layer.Add(tabs);

        UiNode content = body.Node;
        BuildSummary(content);
        BuildPhases(content);

        BuildSystemTree(content);
        if (_systems is not null)
            MonitorNested(_systems);

        BuildArchetypePanel(archetypes.Node);
    }

    /// <summary>
    /// Hides the panels now and deletes them next update. Systems earlier this
    /// frame, such as layout, may have queued changes to them; hidden, they are
    /// out of every query, so by the next update nothing is queued for them.
    /// </summary>
    private void Close()
    {
        if (_layer.IsNull)
            return;

        UiLayout.SetHidden(_layer, true);
        _gpu.Close();
        _closing = _layer;
        _layer = default;
        _detailFor = null;
    }

    private void DeleteClosed()
    {
        if (_closing.IsNull)
            return;

        UiLayout.DeleteSubtree(_closing);
        _closing = default;
    }

    private void RefreshMetrics(float delta)
    {
        double fps = _fpsSource?.GetFps() ?? 60;
        float systemsMs = _systems is null ? 0 : RefreshSystems(_systems, delta);
        RefreshSummary(delta, fps, systemsMs);
        RefreshPhases(delta);
    }

    /// <summary>Sets a line of text, widening it if it has outgrown its box.</summary>
    private static void SetLine(Entity line, string text)
    {
        if (line.GetComponent<Text>().Value == text)
            return;

        UiText.Set(line, text);
        Vector2 size = UiNode.Measure(text, FontSize);
        if (size.X <= line.GetComponent<Rectangle>().Bounds.Size.X)
            return;

        line.GetComponent<Rectangle>().Bounds = new Rect2(-size / 2, size);
        line.Parent.AddTag<LayoutDirty>();
    }

    private new string Name(BaseSystem system)
    {
        if (_names.TryGetValue(system, out string? name))
            return name;

        name = system.Name.EndsWith("System", StringComparison.Ordinal)
            ? system.Name[..^6]
            : system.Name;
        if (name.Length > NameLength)
            name = name[..NameLength];
        _names[system] = name;
        return name;
    }
}
