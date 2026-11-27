using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Rendering;

/// <summary>
/// A component the canvas stack reads as a column (Docs/render-graph.md "UI layout and hits on the GPU"): the list it
/// goes into, its value there when a row lacks it, and its value as the GPU wants it.
/// </summary>
internal interface IMirrored<TComponent, TValue>
    where TComponent : struct, IComponent
    where TValue : unmanaged, IEquatable<TValue>
{
    static abstract string Column { get; }

    static abstract TValue Rest { get; }

    static abstract TValue Of(in TComponent component);

    /// <summary>Entities it isn't mirrored for: layers, by default, which sit unplaced under the mount.</summary>
    static virtual ComponentTypes Without => ComponentTypes.Get<Layer>();
}

/// <summary>
/// The UI's side of the GPU's columns: every mirrored component's values on drawn entities, sent when they move.
/// Values are written through <c>ref</c> (layout, tweens), which raises no event, so each column scans its component's
/// chunks against what it last sent; a component taken off an entity is Friflo's own event, and puts its row back to rest.
/// </summary>
internal sealed class UiMirror
{
    private readonly List<IMirrorColumn> _columns = [];
    private readonly Dictionary<Type, List<IMirrorColumn>> _byComponent = [];
    private readonly UiResidentSlots _slots;

    public UiMirror(EntityStore store, UiResidentSlots slots)
    {
        _slots = slots;
        Add<UiPosition, Xanadu.Core.Position, Vector2>(store);
        Add<UiBox, Rectangle, Vector4>(store);
        Add<UiDrawnBox, Rectangle, Vector4>(store);
        Add<UiTurn, UiRotation, float>(store);
        Add<UiGroupPose, UiPose, ResidentPlace>(store);
        Add<UiTweened, UiTweens, ResidentTween>(store);
        Add<UiFade, Opacity, float>(store);
        Add<UiClip, UiContainer, uint>(store);
        Add<UiContainerShape, UiContainer, ResidentContainer>(store);
        Add<UiFlexShape, UiFlex, ResidentFlex>(store);
        Add<UiAnchorShape, UiAnchor, ResidentAnchor>(store);
        Add<UiDropdownList, Dropdown, Vector2>(store);
        Add<UiScroll, ScrollOffset, Vector2>(store);

        store.OnComponentRemoved += changed =>
        {
            if (_byComponent.TryGetValue(changed.ComponentType.Type, out List<IMirrorColumn>? columns))
                foreach (IMirrorColumn column in columns)
                    column.Removed(changed.EntityId, _slots);
        };
    }

    private void Add<TMirror, TComponent, TValue>(EntityStore store)
        where TMirror : IMirrored<TComponent, TValue>
        where TComponent : struct, IComponent
        where TValue : unmanaged, IEquatable<TValue>
    {
        var column = new MirrorColumn<TMirror, TComponent, TValue>(store);
        _columns.Add(column);
        if (!_byComponent.TryGetValue(typeof(TComponent), out List<IMirrorColumn>? columns))
            _byComponent[typeof(TComponent)] = columns = [];
        columns.Add(column);
    }

    /// <summary>Finds every column in <paramref name="tree"/>: they start over, every value sent again.</summary>
    public void Bind(IResidentTree tree)
    {
        foreach (IMirrorColumn column in _columns)
            column.Bind(tree);
    }

    /// <summary>The entity took a row, or gave one back: whatever it had sent is forgotten.</summary>
    public void Forget(int id)
    {
        foreach (IMirrorColumn column in _columns)
            column.Forget(id);
    }

    /// <summary>Sends every value that moved since the last scan.</summary>
    public void Scan()
    {
        foreach (IMirrorColumn column in _columns)
            column.Scan(_slots);
    }
}

internal interface IMirrorColumn
{
    void Bind(IResidentTree tree);

    void Forget(int id);

    void Scan(UiResidentSlots slots);

    void Removed(int id, UiResidentSlots slots);
}

/// <summary>One mirrored component: what it last sent, by entity id, and the tree column it fills.</summary>
internal sealed class MirrorColumn<TMirror, TComponent, TValue>(EntityStore store) : IMirrorColumn
    where TMirror : IMirrored<TComponent, TValue>
    where TComponent : struct, IComponent
    where TValue : unmanaged, IEquatable<TValue>
{
    private readonly ArchetypeQuery<TComponent, VisualItem> _query =
        store.Query<TComponent, VisualItem>().WithoutAnyComponents(TMirror.Without).WithDisabled();

    private TValue[] _sent = [];
    private ResidentColumn<TValue>? _column;

    public void Bind(IResidentTree tree)
    {
        _column = tree.Column(TMirror.Column, TMirror.Rest);
        _sent.AsSpan().Fill(TMirror.Rest);
    }

    public void Forget(int id)
    {
        if (id < _sent.Length)
            _sent[id] = TMirror.Rest;
    }

    /// <summary>The hot loop of a quiet frame: the component's chunks against the flat array of what was sent; a row is touched only on a change.</summary>
    public void Scan(UiResidentSlots slots)
    {
        if (_column is null)
            return;

        foreach (var (components, _, entities) in _query.Chunks)
        {
            Span<TComponent> values = components.Span;
            ReadOnlySpan<int> ids = entities.Ids;
            for (int i = 0; i < values.Length; i++)
            {
                int id = ids[i];
                TValue now = TMirror.Of(values[i]);
                if (id < _sent.Length && _sent[id].Equals(now))
                    continue;

                int slot = slots.Of(id);
                if (slot < 0)
                    continue;

                Grow(id + 1);
                _sent[id] = now;
                _column.Set(slot, now);
            }
        }
    }

    public void Removed(int id, UiResidentSlots slots)
    {
        if (_column is null || id >= _sent.Length || _sent[id].Equals(TMirror.Rest))
            return;

        _sent[id] = TMirror.Rest;
        int slot = slots.Of(id);
        if (slot >= 0)
            _column.Set(slot, TMirror.Rest);
    }

    private void Grow(int size)
    {
        if (_sent.Length >= size)
            return;
        int old = _sent.Length;
        Array.Resize(ref _sent, Math.Max(size, old * 2));
        _sent.AsSpan(old).Fill(TMirror.Rest);
    }
}
