using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Input;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// The one reader of the wheel over UI: scrolls the ECS viewport, pooled list
/// (<see cref="UiList"/>) or text editor under the pointer (with Shift sideways, with Ctrl zooming its code), or zooms the view
/// (<see cref="PanZoom"/>) under it about the pointer; the one on the
/// topmost layer and, on that layer, the innermost: an editor in a scrolling
/// page scrolls itself, not the page. It takes the wheel only when there is one, leaving the notches for
/// the host's own wheel behaviour otherwise; an open dropdown list under the
/// pointer swallows it. A viewport's offset is held to its content (layout hangs the content by it, on the GPU); lists are fitted to
/// their viewports each frame, so a resize shows more or fewer rows.
/// </summary>
public sealed partial class ScrollSystem(
    IPointerInputSource? pointerSource = null,
    IWheelSource? wheel = null) : QuerySystem<ScrollOffset, Laid>
{
    private const int EditorLinesPerNotch = 3;
    private const int EditorColumnsPerNotch = 8;

    private ArchetypeQuery<TextEditor>? _editors;

    private ArchetypeQuery<TextEditor> Editors => _editors ??= Query.Store.Query<TextEditor>();

    private ArchetypeQuery<PanZoom, Laid>? _views;

    private ArchetypeQuery<PanZoom, Laid> Views => _views ??= Query.Store.Query<PanZoom, Laid>();

    protected override void OnUpdate()
    {
        if (pointerSource is not null && wheel is { Notches: not 0 } && IsOverOpenList(Query.Store))
            wheel.TakeWheel();
        else if (pointerSource is not null && wheel is { Notches: not 0 })
        {
            Vector2 pointer = pointerSource.Read().Position;
            var topmost = new Topmost(Query.Store, pointer);
            topmost = Query.EachEntity(topmost);
            topmost = Lists.EachEntity(topmost);
            topmost = Editors.EachEntity(topmost);
            topmost = Views.EachEntity(topmost);
            Entity target = topmost.Target;
            if (!target.IsNull && target.HasComponent<PanZoom>())
                target.GetComponent<PanZoom>().ZoomAbout(pointer - target.GetComponent<Laid>().Box.GetCenter(), wheel.TakeWheel());
            else if (!target.IsNull && target.HasComponent<UiList>())
                Scroll(target, wheel.TakeWheel());
            else if (!target.IsNull && target.TryGetComponent(out TextEditor drawn) && drawn.World is not null)
                wheel.TakeWheel(); // its Spine world scrolls it
            else if (!target.IsNull && target.HasComponent<TextEditor>() && wheel.Control)
                TextEditors.Zoom(target, Math.Sign(wheel.TakeWheel()));
            else if (!target.IsNull && target.HasComponent<TextEditor>() && wheel.Shift)
                ScrollSideways(target.GetComponent<TextEditor>(), wheel.TakeWheel());
            else if (!target.IsNull && target.HasComponent<TextEditor>())
                Scroll(target.GetComponent<TextEditor>(), wheel.TakeWheel());
            else if (!target.IsNull)
                target.GetComponent<ScrollOffset>().Value -= wheel.TakeWheel() * 48f;
            else if (UiInputHit.Target(Query.Store) is { IsNull: false } blocker &&
                     (blocker.Tags.Has<DebugUi>() || UiInputHit.LayerZ(blocker) > UiLayers.Base))
                wheel.TakeWheel();
        }

        Query.EachEntity(new HoldOffsets(Query.Store));
        SettleLists();
    }

    /// <summary>
    /// An open dropdown list floats over whatever it was opened in, so the wheel over it stops there instead of
    /// scrolling the page beneath (and the list with it).
    /// </summary>
    private static bool IsOverOpenList(EntityStore store) =>
        UiInputHit.Target(store) is { IsNull: false } over &&
        (over.Tags.Has<DropdownListPanel>() || over.Tags.Has<DropdownItem>());

    private static void Scroll(in TextEditor editor, int notches) =>
        editor.Layout.Scroll = editor.Layout.Folds(editor.Buffer).Step(editor.Layout.Scroll, -notches * EditorLinesPerNotch, editor.Buffer.Lines.Count);

    /// <summary>Shift+wheel: up scrolls left, down right, as the wheel's lines run up and down.</summary>
    private static void ScrollSideways(in TextEditor editor, int notches) =>
        editor.Layout.ScrollColumns(editor.Buffer, -notches * EditorColumnsPerNotch);

    /// <summary>The z index of the layer a viewport draws on, so the topmost one takes the wheel.</summary>
    private static int LayerZ(Entity entity)
    {
        for (; !entity.IsNull; entity = entity.Parent)
        {
            if (entity.TryGetComponent(out Layer layer))
                return layer.ZIndex;
        }
        return int.MinValue;
    }

    private static bool IsInside(Entity entity, Entity other)
    {
        for (entity = entity.Parent; !entity.IsNull; entity = entity.Parent)
        {
            if (entity == other)
                return true;
        }
        return false;
    }

    /// <summary>What takes the wheel under the pointer.</summary>
    private struct Topmost(EntityStore store, Vector2 pointer)
        : IEachEntity<ScrollOffset, Laid>, IEachEntity<UiList, Laid>, IEachEntity<TextEditor>, IEachEntity<PanZoom, Laid>
    {
        public Entity Target;

        public void Execute(ref ScrollOffset view, ref Laid laid, int id) => ConsiderNode(store.GetEntityById(id));

        public void Execute(ref UiList list, ref Laid laid, int id) => ConsiderNode(store.GetEntityById(id));

        public void Execute(ref PanZoom view, ref Laid laid, int id) => ConsiderNode(store.GetEntityById(id));

        /// <summary>
        /// An editor is under the pointer when its text is and so is every viewport it scrolls in (none of it is cut
        /// away there). One whose text fits leaves the wheel to the page it sits in, when there is one.
        /// </summary>
        public void Execute(ref TextEditor editor, int id)
        {
            if (!editor.Layout.Area.HasPoint(pointer))
                return;

            Entity entity = store.GetEntityById(id);
            bool inPage = false;
            for (Entity above = entity.Parent; !above.IsNull; above = above.Parent)
            {
                if (!above.HasComponent<ScrollOffset>())
                    continue;
                if (!PointerIn.IsOver(above, pointer))
                    return;
                inPage = true;
            }

            if (!inPage || editor.Layout.Scroll > 0 || editor.Buffer.Lines.Count > editor.Layout.VisibleRows)
                Consider(entity);
        }

        private void ConsiderNode(Entity entity)
        {
            if (PointerIn.IsOver(entity, pointer))
                Consider(entity);
        }

        private void Consider(Entity entity)
        {
            if (UiInputHit.IsOccluded(store, entity))
                return;

            if (Target.IsNull)
            {
                Target = entity;
                return;
            }

            int z = LayerZ(entity), taken = LayerZ(Target);
            if (z > taken || (z == taken && IsInside(entity, Target)))
                Target = entity;
        }
    }

    /// <summary>Holds each viewport's offset between its top and as far as its content (its first child) scrolls.</summary>
    private readonly record struct HoldOffsets(EntityStore Store) : IEachEntity<ScrollOffset, Laid>
    {
        public void Execute(ref ScrollOffset view, ref Laid laid, int id)
        {
            Entity viewport = Store.GetEntityById(id);
            Entity body = viewport.ChildCount > 0 ? viewport.ChildEntities[0] : default;
            if (body.IsNull || !body.HasComponent<Laid>())
                return;

            float room = laid.Box.Size.Y, height = body.GetComponent<Laid>().Box.Size.Y;
            view.Value = Math.Clamp(view.Value, 0, Math.Max(0, height - room));
        }
    }
}
