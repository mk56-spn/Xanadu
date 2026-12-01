using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Drives tree controls: arrow presses expand and collapse, label presses
/// select, and arrows and the selection highlight follow the state.
/// </summary>
public sealed class UiTreeSystem : QuerySystem<UiTree>
{
    private const string Expanded = "▾";
    private const string Collapsed = "▸";

    private readonly ButtonPress _presses = new();
    private ArchetypeQuery<Rectangle>? _disclosures;
    private ArchetypeQuery<Rectangle>? _labels;
    private readonly List<Entity> _clicked = [];

    protected override void OnUpdate()
    {
        if (Query.Count == 0)
            return;

        HandleDisclosures();
        HandleLabels();
        Present();
    }

    private void HandleDisclosures()
    {
        _disclosures ??= Query.Store.Query<Rectangle>().WithDisabled().AllTags(Tags.Get<UiTreeDisclosure>());
        _clicked.Clear();
        _disclosures.EachEntity(new CollectPressed(Query.Store, _presses, _clicked));
        foreach (Entity arrow in _clicked)
        {
            Entity body = UiTreeControl.Body(UiTreeControl.NodeOfPart(arrow));
            UiLayout.SetHidden(body, !UiLayout.IsHidden(body));
        }
    }

    private void HandleLabels()
    {
        _labels ??= Query.Store.Query<Rectangle>().WithDisabled().AllTags(Tags.Get<UiTreeLabel>());
        _clicked.Clear();
        _labels.EachEntity(new CollectPressed(Query.Store, _presses, _clicked));
        foreach (Entity label in _clicked)
        {
            Entity node = UiTreeControl.NodeOfPart(label);
            UiTreeControl.Select(UiTreeControl.TreeOf(node), node.GetComponent<UiTreeNode>().Id);
        }
    }

    private void Present()
    {
        _clicked.Clear();
        Query.EachEntity(new CollectTrees(Query.Store, _clicked));
        foreach (Entity tree in _clicked)
            Present(tree, tree.GetComponent<UiTree>());
    }

    /// <summary>Walks the tree directly: this runs every frame for every row.</summary>
    private static void Present(Entity holder, in UiTree state)
    {
        foreach (Entity node in holder.ChildEntities)
        {
            if (!node.HasComponent<UiTreeNode>())
                continue;

            Entity body = UiTreeControl.Body(node);
            if (!body.IsNull)
            {
                SetArrow(UiTreeControl.Disclosure(node), UiLayout.IsHidden(body) ? Collapsed : Expanded);
                Present(body, state);
            }

            string id = node.GetComponent<UiTreeNode>().Id;
            Highlight(UiTreeControl.Label(node), state.Selected == id || state.MultiSelected.Contains(id), node.GetComponent<UiTreeNode>().Tint);
        }
    }

    private static void SetArrow(Entity arrow, string glyph)
    {
        if (!arrow.HasComponent<Text>())
            return;

        ref Text text = ref arrow.GetComponent<Text>();
        if (text.Value == glyph)
            return;

        text.Value = glyph;
        arrow.AddTag<Dirty>();
    }

    private static void Highlight(Entity label, bool selected, Color? tint)
    {
        if (!label.Tags.Has<ButtonVisual>())
            return;

        // A raised row shows the theme's selected colour while picked, on the GPU; a tinted one lightens its own.
        UiText.SetFill(label, UiBuilder.TintFill(tint, selected));
        if (selected != label.Tags.Has<Picked>())
        {
            if (selected)
                label.AddTag<Picked>();
            else
                label.RemoveTag<Picked>();
        }
    }

    private readonly record struct CollectPressed(EntityStore Store, ButtonPress Presses, List<Entity> Into) : IEachEntity<Rectangle>
    {
        public void Execute(ref Rectangle rect, int id)
        {
            Entity entity = Store.GetEntityById(id);
            if (Presses.Started(entity))
                Into.Add(entity);
        }
    }

    private readonly record struct CollectTrees(EntityStore Store, List<Entity> Into) : IEachEntity<UiTree>
    {
        public void Execute(ref UiTree state, int id) => Into.Add(Store.GetEntityById(id));
    }
}
