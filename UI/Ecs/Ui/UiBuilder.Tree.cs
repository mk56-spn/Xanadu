using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;

namespace Xanadu.Ui.Ecs.Ui;

public sealed partial class UiBuilder
{
    private const float DisclosureWidth = 22f;
    private const int DisclosureFontSize = 18;
    private const float TreeSpacing = 2f;

    /// <summary>
    /// Creates an empty tree control in the current parent. Fill it with
    /// <see cref="SetTreeItems"/>; drive and read it with <see cref="UiTreeControl"/>.
    /// It stretches across its parent, never narrower than <paramref name="width"/>: each
    /// row's label takes the room past that.
    /// </summary>
    public Entity Tree(
        float width,
        float rowHeight = UiTheme.TreeRowHeight,
        float indent = UiTheme.TreeIndent,
        float[]? cellWidths = null)
    {
        Entity tree = TreeStack(width);
        tree.GetComponent<UiFlex>().Min = new Vector2(width, 0);
        tree.AddComponent(UiTree.Create(width, rowHeight, indent, cellWidths));
        tree.AddTag<UiTreeStale>();
        return tree;
    }

    /// <summary>
    /// Makes a tree hold exactly these items, in any order; siblings keep the order
    /// given. Nodes are matched by id, so one that stays keeps its entity, its
    /// expanded state and any interaction it holds.
    /// </summary>
    public void SetTreeItems(Entity tree, IReadOnlyList<UiTreeItem> items, bool showRows = true)
    {
        var existing = new Dictionary<string, Entity>(StringComparer.Ordinal);
        foreach (Entity node in UiTreeControl.Nodes(tree))
            existing[node.GetComponent<UiTreeNode>().Id] = node;

        UiTree state = tree.GetComponent<UiTree>();
        var path = new List<Entity>();
        var kept = new HashSet<string>(StringComparer.Ordinal);
        Entity prevCurrent = _current, prevRoot = _root, prevLayer = _layer;
        int prevZ = _layerZIndex;
        Use(tree);
        int index = 0;
        foreach (TreeRow row in UiTreeOrder.DepthFirst(items))
        {
            kept.Add(row.Item.Id);
            path.RemoveRange(row.Depth, path.Count - row.Depth);
            Entity above = row.Depth == 0 ? default : path[^1];

            existing.TryGetValue(row.Item.Id, out Entity node);
            bool moved = !node.IsNull && UiTreeControl.ParentNode(node) != above;
            if (node.IsNull)
            {
                node = TreeNodeEntity(tree, row, state, above);
                UiLayout.MoveChild(tree, node, index++);
            }
            else
            {
                UiLayout.MoveChild(tree, node, index++);
                if (above.IsNull)
                    node.RemoveComponent<Owner>();
                else
                    node.AddComponent(new Owner(above));
            }

            SyncRow(node, row, state, moved);
            path.Add(node);
        }

        (_current, _root, _layer, _layerZIndex) = (prevCurrent, prevRoot, prevLayer, prevZ);

        foreach ((string id, Entity node) in existing)
        {
            if (!kept.Contains(id))
                UiLayout.DeleteSubtree(node);
        }
        if (showRows)
            UiTreeControl.ShowRows(tree);

        if (!kept.Contains(tree.GetComponent<UiTree>().Selected))
            tree.GetComponent<UiTree>().Selected = "";
        tree.AddTag<UiTreeStale>();
    }

    private Entity TreeStack(float width)
    {
        Container(
            Vector2.Zero,
            new Vector2(width, 4),
            StackDirection.Vertical,
            spacing: TreeSpacing,
            color: new Color(0, 0, 0, 0),
            cross: StackCrossAlignment.Stretch,
            autoHeight: true,
            main: StackMainAlignment.Start);
        Entity stack = _current;
        stack.AddComponent(new UiFlex(new Vector2(width, 4)) { Stretch = true });
        End();
        return stack;
    }

    /// <summary>A node: the row it draws, stretched across the tree, created directly in its final archetype.</summary>
    private Entity TreeNodeEntity(Entity tree, in TreeRow row, in UiTree state, Entity above)
    {
        var size = new Vector2(state.Width, state.RowHeight);
        CreateEntityBatch batch = BeginEntity(Vector2.Zero, size, Tags.Get<Dirty, LayoutDirty>())
            .Add(new FillColor(new Color(0, 0, 0, 0)))
            .Add(new UiContainer(StackDirection.Horizontal, main: StackMainAlignment.Start))
            .Add(new UiFlex(size) { Stretch = true })
            .Add(new UiTreeNode { Id = row.Item.Id, Tint = row.Item.Tint, Badges = row.Item.Badges });
        if (!above.IsNull)
            batch.Add(new Owner(above));
        // A row under another comes in as a body does when its branch opens.
        if (row.Depth > 0)
            UiMotions.AddDefault(batch, _entities, UiDefaultMotions.Body);
        Entity node = batch.CreateEntity();
        AddChild(tree, node);
        return node;
    }

    /// <summary>Builds the row, or rebuilds it when its arrow or indent no longer fits.</summary>
    private void SyncRow(Entity node, in TreeRow row, in UiTree state, bool moved)
    {
        node.GetComponent<UiTreeNode>().Tint = row.Item.Tint;
        if (node.ChildCount > 0 &&
            !moved &&
            !UiTreeControl.Disclosure(node).Tags.Has<UiTreeDisclosure>() == !row.HasChildren &&
            SameBadges(node.GetComponent<UiTreeNode>().Badges, row.Item.Badges))
        {
            UiText.Set(UiTreeControl.Label(node), row.Item.Label);
            TintLabel(UiTreeControl.Label(node), row.Item.Tint);
            int column = 0;
            foreach (Entity cell in UiTreeControl.Cells(node))
                UiText.Set(cell, CellText(row.Item, column++));
            return;
        }

        while (node.ChildCount > 0)
            UiLayout.DeleteSubtree(node.ChildEntities[node.ChildCount - 1]);

        Entity prev = _current;
        _current = node;
        TreeRowParts(row, state);
        _current = prev;
        node.GetComponent<UiTreeNode>().Badges = row.Item.Badges;
    }

    /// <summary>A node's row, into the node: its indent guides, arrow slot, label, badges and cells.</summary>
    private void TreeRowParts(in TreeRow row, in UiTree state)
    {
        float indent = row.Depth * state.Indent;
        float cells = 0;
        if (state.CellWidths is { } widths)
        {
            foreach (float width in widths)
                cells += width;
        }

        if (row.Depth > 0)
            IndentGuides(row.Depth, state);

        var discSize = new Vector2(DisclosureWidth, state.RowHeight);
        Entity disclosure = row.HasChildren
            ? BeginEntity(Vector2.Zero, discSize, Tags.Get<Dirty, TakesInput, ButtonVisual, UiTreeDisclosure>())
                .Add(new FillColor(UiRole.Secondary))
                .Add(new Text("▾"))
                .Add(new TextStyle(DisclosureFontSize, UiRole.Text))
                .CreateEntity()
            : BeginEntity(Vector2.Zero, discSize, Tags.Get<Dirty>())
                .Add(new FillColor(new Color(0, 0, 0, 0)))
                .CreateEntity();
        AddChild(_current, disclosure);

        UiTreeBadge[] badges = row.Item.Badges ?? [];
        var labelSize = new Vector2(state.Width - indent - DisclosureWidth - cells - badges.Length * state.RowHeight, state.RowHeight);
        Color labelColour = row.Item.Tint is { } plain && !UiPaint.IsPaint(plain) ? plain.Darkened(TintTextDarkening) : row.Item.Tint ?? UiRole.Text;
        CreateEntityBatch labelBatch = BeginEntity(Vector2.Zero, labelSize, Tags.Get<Dirty, TakesInput, ButtonVisual, UiTreeLabel>())
            .Add(new FillColor(UiRole.Raised))
            .Add(new Text(row.Item.Label))
            .Add(new TextStyle(UiTheme.FontSize, labelColour, bold: true))
            .Add(new TextAlignment(TextAlign.Left))
            .Add(new UiFlex(labelSize) { Grow = 1 });
        string tips = BadgeTips(badges);
        if (tips.Length > 0)
            labelBatch.Add(new UiTooltip(tips));
        AddChild(_current, labelBatch.CreateEntity());

        foreach (UiTreeBadge badge in badges)
        {
            float side = state.RowHeight * BadgeScale;
            var badgeSize = new Vector2(state.RowHeight, state.RowHeight);
            Entity mark = BeginEntity(Vector2.Zero, badgeSize, Tags.Get<Dirty>())
                .Add(new FillColor(Colors.White))
                .Add(new UiMaterial(UiShapes.Material(
                    badge.Shape,
                    badge.Shape == UiSdfShape.Ellipse ? new Vector2(side, side * 0.65f) : new Vector2(side * 0.75f, side * 0.75f),
                    badge.Color,
                    badge.Filled)))
                .CreateEntity();
            AddChild(_current, mark);
        }
        for (int column = 0; column < (state.CellWidths?.Length ?? 0); column++)
            Text(CellText(row.Item, column), new Vector2(state.CellWidths![column], state.RowHeight), align: TextAlign.Right);
    }

    /// <summary>
    /// A row's label text, bold: a plain-colour tint fills the row (<see cref="TintFill"/>) and its text is the tint
    /// darkened, so coloured words never sit on grey; a theme role tints the words alone; no tint is the theme's text.
    /// </summary>
    private static void TintLabel(Entity label, Color? tint)
    {
        if (label.IsNull || !label.HasComponent<TextStyle>())
            return;
        Color colour = tint is { } plain && !UiPaint.IsPaint(plain) ? plain.Darkened(TintTextDarkening) : tint ?? UiRole.Text;
        ref TextStyle style = ref label.GetComponent<TextStyle>();
        if (style.Color == colour && style.Bold)
            return;
        style.Color = colour;
        style.Bold = true;
        label.AddTag<Dirty>();
    }

    /// <summary>How much darker than its row's fill a tinted row's words are.</summary>
    private const float TintTextDarkening = 0.72f;

    /// <summary>How much a tinted row's fill lightens while it is selected.</summary>
    private const float TintPickedLightening = 0.4f;

    /// <summary>A row's fill: its plain-colour tint (lighter while selected), else the raised role, which the theme lights when picked.</summary>
    public static Color TintFill(Color? tint, bool selected) =>
        tint is { } plain && !UiPaint.IsPaint(plain) ? selected ? plain.Lightened(TintPickedLightening) : plain : UiRole.Raised;

    /// <summary>
    /// The row's indent with a line down from each level's arrow, so a branch can
    /// be followed by eye. Each line runs on through the gap below the row, so the
    /// lines of rows one under another join up.
    /// </summary>
    private void IndentGuides(int depth, in UiTree state)
    {
        float offset = Math.Min(MathF.Floor(DisclosureWidth / 2f), state.Indent - GuideWidth);
        Entity guide = BeginEntity(Vector2.Zero, new Vector2(depth * state.Indent, state.RowHeight), Tags.Get<Dirty>())
            .Add(new FillColor(new Color(0, 0, 0, 0)))
            .Add(new VerticalRules(depth, offset, state.Indent, GuideWidth, state.RowHeight + TreeSpacing, UiRole.Edge))
            .CreateEntity();
        AddChild(_current, guide);
    }

    private const float GuideWidth = 1f;

    /// <summary>A badge's shape as a share of the row's height.</summary>
    private const float BadgeScale = 0.7f;

    private static bool SameBadges(UiTreeBadge[]? a, UiTreeBadge[]? b) =>
        (a ?? []).AsSpan().SequenceEqual(b ?? []);

    private static string BadgeTips(UiTreeBadge[] badges)
    {
        var tips = new List<string>();
        foreach (UiTreeBadge badge in badges)
        {
            if (!string.IsNullOrEmpty(badge.Tip))
                tips.Add(badge.Tip);
        }

        return string.Join(" · ", tips);
    }

    private static string CellText(in UiTreeItem item, int column) =>
        item.Cells is { } cells && column < cells.Length ? cells[column] : "";

    internal readonly record struct TreeRow(UiTreeItem Item, int Depth, bool HasChildren);
}
