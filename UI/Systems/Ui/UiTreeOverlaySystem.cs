using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>What the F4 panel's buttons ask for.</summary>
public enum UiTreeCommand
{
    Pick,
    Up,
    All,

    /// <summary>The full-screen catcher in pick mode: take what is under the cursor.</summary>
    PickHere,
}

/// <summary>
/// F4: the draw visualiser, after osu!framework's. It opens picking: whatever is
/// under the cursor is outlined and named, and a click opens the tree on it. The
/// tree uses <see cref="UiTree"/> (<see cref="UiTreeControl"/>) under the chosen
/// root. Hovering a row outlines its entity; clicking a name inspects it (every
/// component and its fields, live, below the tree), and clicking the inspected
/// name again makes it the root. UP climbs to the root's parent, ALL lists every root.
/// </summary>
/// <remarks>The query is what picking hit-tests: everything with a box.</remarks>
public sealed partial class UiTreeOverlaySystem(
    IOverlayToggleSource toggle,
    IVisualItemFactory? visuals = null,
    IPointerInputSource? pointer = null) : QuerySystem<PointerIn>
{
    private readonly IVisualItemFactory? _visuals = visuals;
    private readonly IPointerInputSource? _pointer = pointer;
    private readonly OverlayLatch _latch = new OverlayLatch(toggle);
    private readonly Queue<UiCommand> _commands = new();
    private readonly ButtonPress _reclick = new();
    private System.IDisposable? _listening;

    /// <summary>The tree's root, or null for every root at once.</summary>
    private Entity _root;

    private Entity _inspected;
    private Entity _hovered;
    private bool _picking;
    private bool _justInspected;

    /// <summary>Whether the panel is waiting for a click on the screen.</summary>
    public bool Picking => _picking;

    /// <summary>The entity the inspector shows, or null.</summary>
    public Entity Inspected => _inspected;

    /// <summary>The tree's root, or null when it lists every root.</summary>
    public Entity Root => _root;

    protected override void OnUpdate()
    {
        _latch.Update();
        if (!_latch.Visible)
        {
            Close();
            return;
        }

        if (_layer.IsNull)
            Open(Query.Store);

        while (_commands.TryDequeue(out UiCommand command))
            Run(command);

        if (!_inspected.IsNull && !_tree.IsNull)
        {
            Entity node = UiTreeControl.FindNode(_tree.Entity, NodeId(_inspected));
            if (!node.IsNull && _reclick.Started(UiTreeControl.Label(node)) && !_justInspected && _inspected != _root)
                Reroot(_inspected);
        }
        _justInspected = false;

        Entity hover = _picking ? PickAt(Pointer()) : HoveredRow();
        Hover(hover);
        ShowPickHint(hover);
        ShowRows();
        ShowInspector();
    }

    private void Run(UiCommand command)
    {
        switch (command.As<UiTreeCommand>())
        {
            case UiTreeCommand.Pick:
                SetPicking(!_picking);
                break;
            case UiTreeCommand.PickHere:
                Entity picked = PickAt(Pointer());
                SetPicking(false);
                if (!picked.IsNull)
                    Reveal(picked);
                break;
            case UiTreeCommand.Up:
                if (!_root.IsNull)
                    Reroot(_root.Parent);
                break;
            case UiTreeCommand.All:
                Reroot(default);
                break;
        }
    }

    private void SelectById(string id)
    {
        if (_byId.TryGetValue(id, out Entity entity))
        {
            _justInspected = true;
            Inspect(entity);
        }
    }

    private Vector2 Pointer() => _pointer?.Read().Position ?? new Vector2(float.NaN);

    /// <summary>Opens the tree on <paramref name="entity"/>'s parent with everything under it open, and inspects it.</summary>
    public void Reveal(Entity entity)
    {
        Entity parent = entity.Parent;
        Entity target = parent.IsNull ? entity : parent;
        Reroot(target);
        _expandIds.Clear();
        for (Entity up = entity.Parent; !up.IsNull; up = up.Parent)
        {
            _expanded.Add(up.Id);
            _expandIds.Add(NodeId(up));
        }
        Inspect(entity);
        _selectInTree = true;
    }

    /// <summary>A new root: opens its direct children without materialising thousands of collapsed descendants.</summary>
    private void Reroot(Entity root)
    {
        _root = root;
        _expanded.Clear();
        if (!root.IsNull)
            _expanded.Add(root.Id);
        _toTop = true;
        _rowsDirty = true;
    }

    private void Inspect(Entity entity)
    {
        if (entity == _inspected)
            return;

        if (!_inspected.IsNull)
            _inspected.RemoveTag<UiTreeOverlaySelected>();
        if (!entity.IsNull)
            entity.AddTag<UiTreeOverlaySelected>();
        _inspected = entity;
    }

    private void Hover(Entity entity)
    {
        if (entity == _hovered)
            return;

        if (!_hovered.IsNull)
            _hovered.RemoveTag<UiTreeOverlayHovered>();
        if (!entity.IsNull)
            entity.AddTag<UiTreeOverlayHovered>();
        _hovered = entity;
    }

    private void Close()
    {
        if (_layer.IsNull)
            return;

        _listening?.Dispose();
        _listening = null;
        _commands.Clear();
        Hover(default);
        Inspect(default);
        UiLayout.DeleteSubtree(_layer);
        _layer = default;
        _picking = false;
        _justInspected = false;
        _root = default;
        _tree = default;
        _scroll = default;
        _items.Clear();
        _byId.Clear();
        _expanded.Clear();
        _stubbed.Clear();
        _expandIds.Clear();
        _selectInTree = false;
        _rowsDirty = true;
        _refreshClock = 0;
        _lastEntityCount = -1;
        _everyRoot = null;
        _propRows.Clear();
        _props.Clear();
    }

    /// <summary>Whether the entity belongs to a debug view (this panel among them), which nothing here lists or picks.</summary>
    private static bool IsDebug(Entity entity)
    {
        for (Entity up = entity; !up.IsNull; up = up.Parent)
        {
            if (up.Tags.Has<DebugUi>())
                return true;
        }
        return false;
    }
}
