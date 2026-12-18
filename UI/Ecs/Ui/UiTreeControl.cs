using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>Reads and drives a tree created by <see cref="UiBuilder.Tree"/>.</summary>
public static class UiTreeControl
{
    public static string Selected(Entity tree) =>
        tree.GetComponent<UiTree>().Selected;

    /// <summary>Tints a second set of rows, for trees whose owner selects several nodes.</summary>
    public static void SetMultiSelected(Entity tree, IEnumerable<string> ids)
    {
        HashSet<string> selected = tree.GetComponent<UiTree>().MultiSelected;
        selected.Clear();
        foreach (string id in ids)
            selected.Add(id);
        tree.AddTag<UiTreeStale>();
    }

    public static bool IsExpanded(Entity tree, string id) => IsExpanded(FindNode(tree, id));

    /// <summary>A node with children shown; a leaf always is.</summary>
    public static bool IsExpanded(Entity node) => node.IsNull || !HasChildren(node) || !node.Tags.Has<UiTreeFolded>();

    public static void SetExpanded(Entity tree, string id, bool expanded) => SetExpanded(FindNode(tree, id), expanded);

    /// <summary>Folds or unfolds every matching node in one pass, refreshing row visibility once at the end when <paramref name="showRows"/> is set.</summary>
    public static void SetExpanded(Entity tree, Func<string, bool?> pick, bool showRows = true)
    {
        bool changed = false;
        foreach (Entity node in Nodes(tree))
        {
            if (pick(node.GetComponent<UiTreeNode>().Id) is not { } expanded || !HasChildren(node) || expanded != node.Tags.Has<UiTreeFolded>())
                continue;
            if (expanded)
                node.RemoveTag<UiTreeFolded>();
            else
                node.AddTag<UiTreeFolded>();
            Entity arrow = Disclosure(node);
            if (arrow.HasComponent<Text>())
                UiText.Set(arrow, expanded ? "▾" : "▸");
            changed = true;
        }
        if (!changed)
            return;
        tree.AddTag<UiTreeStale>();
        if (showRows)
            ShowRows(tree);
    }

    /// <summary>Folds or unfolds a node: the rows under it hide or show (each still folded where it was).</summary>
    public static void SetExpanded(Entity node, bool expanded)
    {
        if (node.IsNull || !HasChildren(node) || expanded != node.Tags.Has<UiTreeFolded>())
            return;
        if (expanded)
            node.RemoveTag<UiTreeFolded>();
        else
            node.AddTag<UiTreeFolded>();
        TreeOf(node).AddTag<UiTreeStale>();
        Entity arrow = Disclosure(node);
        if (arrow.HasComponent<Text>())
            UiText.Set(arrow, expanded ? "▾" : "▸");
        ShowRows(TreeOf(node));
    }

    /// <summary>Shows each row whose every node above is unfolded, and hides the rest.</summary>
    public static void ShowRows(Entity tree)
    {
        var open = new Dictionary<int, bool>();
        foreach (Entity node in Nodes(tree))
        {
            Entity above = ParentNode(node);
            bool shown = above.IsNull || (open.GetValueOrDefault(above.Id) && !above.Tags.Has<UiTreeFolded>());
            open[node.Id] = shown;
            UiLayout.SetHidden(node, !shown);
        }
    }

    /// <summary>Every node of a tree, depth first, collapsed branches included.</summary>
    public static IEnumerable<Entity> Nodes(Entity tree)
    {
        foreach (Entity child in tree.ChildEntities)
        {
            if (child.HasComponent<UiTreeNode>())
                yield return child;
        }
    }

    /// <summary>Whether any node sits under this one.</summary>
    public static bool HasChildren(Entity node)
    {
        foreach (EntityLink<Owner> link in node.GetIncomingLinks<Owner>())
            if (link.Entity.HasComponent<UiTreeNode>())
                return true;
        return false;
    }

    /// <summary>The node with this id, or a null entity when there is none.</summary>
    public static Entity FindNode(Entity tree, string id)
    {
        foreach (Entity node in Nodes(tree))
        {
            if (node.GetComponent<UiTreeNode>().Id == id)
                return node;
        }
        return default;
    }

    /// <summary>The row a node draws (its arrow slot and label): the node itself.</summary>
    public static Entity Row(Entity node) => node;

    /// <summary>A node's arrow button, or the empty slot that keeps a leaf's label aligned.</summary>
    public static Entity Disclosure(Entity node)
    {
        Entity row = Row(node);
        return row.ChildEntities[LabelIndex(row) - 1];
    }

    public static Entity Label(Entity node)
    {
        Entity row = Row(node);
        return row.ChildEntities[LabelIndex(row)];
    }

    /// <summary>A node's column texts, right of its label, in order.</summary>
    public static IEnumerable<Entity> Cells(Entity node)
    {
        Entity row = Row(node);
        for (int i = LabelIndex(row) + 1; i < row.ChildCount; i++)
            yield return row.ChildEntities[i];
    }

    /// <summary>The label is the last child, unless the tree has columns after it.</summary>
    private static int LabelIndex(Entity row)
    {
        for (int i = row.ChildCount - 1; i >= 0; i--)
        {
            if (row.ChildEntities[i].Tags.Has<UiTreeLabel>())
                return i;
        }

        return row.ChildCount - 1;
    }

    /// <summary>The node a row's arrow or label belongs to.</summary>
    public static Entity NodeOfPart(Entity part) => part.Parent;

    /// <summary>The node above this one, or a null entity for a root.</summary>
    public static Entity ParentNode(Entity node) =>
        !node.IsNull && node.TryGetComponent(out Owner above) ? above.Target : default;

    /// <summary>The tree a node belongs to.</summary>
    public static Entity TreeOf(Entity node)
    {
        Entity entity = node;
        while (!entity.IsNull && !entity.HasComponent<UiTree>())
            entity = entity.Parent;
        return entity;
    }

    /// <summary>
    /// Selects a node. <paramref name="reveal"/> expands its ancestors so it is
    /// visible; <paramref name="raiseChanged"/> emits <see cref="TreeNodeSelected"/>,
    /// which a caller reflecting its own state into the tree leaves off.
    /// Returns false when the selection was already that node.
    /// </summary>
    public static bool Select(
        Entity tree,
        string id,
        bool raiseChanged = true,
        bool reveal = true)
    {
        // Revealing tags entities, which moves components; take no reference before it.
        if (reveal && id.Length > 0)
            Reveal(FindNode(tree, id));

        if (tree.GetComponent<UiTree>().Selected == id)
            return false;

        tree.GetComponent<UiTree>().Selected = id;
        tree.AddTag<UiTreeStale>();
        if (raiseChanged)
            tree.EmitSignal(new TreeNodeSelected(id));
        return true;
    }

    /// <summary>
    /// Calls <paramref name="selected"/> with the node id each time the user
    /// selects a node in <paramref name="tree"/> (Friflo's <c>AddSignalHandler</c>
    /// for <see cref="TreeNodeSelected"/>; the handler goes with the entity).
    /// </summary>
    public static Entity OnSelected(this Entity tree, System.Action<string> selected)
    {
        tree.AddSignalHandler<TreeNodeSelected>(signal => selected(signal.Event.Id));
        return tree;
    }

    private static void Reveal(Entity node)
    {
        if (node.IsNull)
            return;

        for (Entity above = ParentNode(node); !above.IsNull; above = ParentNode(above))
            SetExpanded(above, true);
    }
}
