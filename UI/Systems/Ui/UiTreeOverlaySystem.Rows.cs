using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// The tree list: the root's subtree walked through the open branches (or, while
/// searching, every match under the root), drawn into the pooled rows in place.
/// </summary>
public sealed partial class UiTreeOverlaySystem
{
    /// <summary>Components every drawn entity carries; they say nothing about what it is.</summary>
    private static readonly HashSet<Type> Plumbing =
    [
        typeof(Position), typeof(Rectangle), typeof(VisualItem), typeof(Drawable),
        typeof(FillColor), typeof(TreeNode), typeof(EntityName), typeof(Text),
        typeof(TextStyle), typeof(TextAlignment), typeof(UiFlex), typeof(UiCommand),
    ];

    private const int MaxItems = 512;

    private readonly List<UiTreeItem> _items = [];
    private readonly Dictionary<string, Entity> _byId = [];
    private readonly List<string> _expandIds = [];
    private readonly HashSet<int> _expanded = [];
    private readonly HashSet<string> _stubbed = [];
    private readonly Dictionary<Archetype, string> _kinds = [];
    private readonly List<Entity> _roots = [];
    private readonly HashSet<Entity> _rootSet = [];
    private const float RefreshInterval = 0.15f;

    private bool _toTop;
    private bool? _everyRoot;
    private bool _selectInTree;
    private bool _rowsDirty = true;
    private float _refreshClock;
    private int _lastEntityCount = -1;
    private int _totalSeen;
    private string _query = "";

    private static string NodeId(Entity entity) => entity.Id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The entity behind the tree row under the pointer, so the screen shows which it is.</summary>
    private Entity HoveredRow()
    {
        if (_tree.IsNull)
            return default;

        foreach (Entity node in UiTreeControl.Nodes(_tree.Entity))
        {
            if (UiTreeControl.Label(node).Tags.Has<Hovered>() ||
                UiTreeControl.Disclosure(node).Tags.Has<Hovered>())
            {
                return _byId.GetValueOrDefault(node.GetComponent<UiTreeNode>().Id);
            }
        }
        return default;
    }

    private void SyncExpanded()
    {
        if (_tree.IsNull)
            return;

        foreach (Entity node in UiTreeControl.Nodes(_tree.Entity))
        {
            string id = node.GetComponent<UiTreeNode>().Id;
            if (!_byId.TryGetValue(id, out Entity entity))
                continue;

            bool folded = node.Tags.Has<UiTreeFolded>();
            if (_stubbed.Contains(id) && !folded)
            {
                _expanded.Add(entity.Id);
                _rowsDirty = true;
            }
            else if (_expanded.Contains(entity.Id) && folded)
            {
                _expanded.Remove(entity.Id);
                _rowsDirty = true;
            }
        }
    }

    private void ShowRows()
    {
        SyncExpanded();
        string query = _search.Node.Entity.GetComponent<TextField>().Value.Trim();
        int entityCount = Query.Store.Count;
        _refreshClock += Tick.deltaTime;
        bool due = _rowsDirty || query != _query || entityCount != _lastEntityCount
            || _expandIds.Count > 0 || _selectInTree || _toTop
            || _refreshClock >= RefreshInterval;
        if (!due)
            return;

        _rowsDirty = false;
        _refreshClock = 0;
        _query = query;
        _lastEntityCount = entityCount;

        _items.Clear();
        _byId.Clear();
        _stubbed.Clear();
        _totalSeen = 0;
        if (_query.Length > 0)
        {
            foreach (Entity top in Tops())
                Match(top);
        }
        else
        {
            foreach (Entity top in Tops())
                Walk(top, null);
        }

        _tree.SetTreeItems(_items);

        foreach (string id in _stubbed)
            UiTreeControl.SetExpanded(_tree.Entity, id, false);

        if (_expandIds.Count > 0)
        {
            foreach (string id in _expandIds)
                UiTreeControl.SetExpanded(_tree.Entity, id, true);
            _expandIds.Clear();
        }

        if (_selectInTree && !_inspected.IsNull)
        {
            _selectInTree = false;
            UiTreeControl.Select(_tree.Entity, NodeId(_inspected), raiseChanged: false);
        }

        if (_toTop)
        {
            _toTop = false;
            if (!_scroll.IsNull && _scroll.Entity.HasComponent<ScrollOffset>())
                _scroll.Entity.GetComponent<ScrollOffset>().Value = 0;
        }

        int shown = _byId.Count;
        string countText = _totalSeen > shown ? $"{shown} OF {_totalSeen}" : shown.ToString(CultureInfo.InvariantCulture);
        _foot.Node.SetText(shown == 0
            ? _query.Length > 0 ? "NOTHING MATCHES" : "NOTHING HERE"
            : $"{countText} ITEMS   ▸ OPENS   NAME INSPECTS, AGAIN MAKES IT THE ROOT");

        _path.Node.SetText(PathText());
        if (_everyRoot != _root.IsNull)
        {
            _everyRoot = _root.IsNull;
            _up.Node.Disabled(_root.IsNull);
            _all.Node.Chosen(_root.IsNull);
        }
    }

    /// <summary>The root alone, or every top-level entity there is when there is no root.</summary>
    private List<Entity> Tops()
    {
        _roots.Clear();
        if (!_root.IsNull)
        {
            _roots.Add(_root);
            return _roots;
        }

        _rootSet.Clear();
        foreach (Entity entity in Query.Store.Entities)
        {
            Entity top = entity;
            while (!top.Parent.IsNull)
                top = top.Parent;
            if (Listable(top) && _rootSet.Add(top))
                _roots.Add(top);
        }

        // Ids keep the listing still while archetypes shuffle.
        _roots.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        return _roots;
    }

    /// <summary>Things on screen: anything drawn or placed, and never the debug views.</summary>
    private static bool Listable(Entity entity) =>
        !entity.Tags.Has<DebugUi>() &&
        (entity.HasComponent<Position>() || entity.HasComponent<VisualItem>() || entity.ChildCount > 0);

    private static bool HasListableChild(Entity entity)
    {
        foreach (Entity child in entity.ChildEntities)
        {
            if (!child.Tags.Has<DebugUi>())
                return true;
        }
        return false;
    }

    private void Walk(Entity entity, string? parentId)
    {
        if (entity.Tags.Has<DebugUi>())
            return;

        _totalSeen++;
        if (_items.Count >= MaxItems)
            return;

        string id = NodeId(entity);
        _byId[id] = entity;
        _items.Add(new UiTreeItem(
            id,
            parentId,
            Name(entity),
            Cells: [SizeOf(entity)],
            Tint: IsShown(entity) ? null : UiRole.TextDim));

        if (!HasListableChild(entity))
            return;

        if (_expanded.Contains(entity.Id))
        {
            foreach (Entity child in entity.ChildEntities)
                Walk(child, id);
        }
        else if (_items.Count < MaxItems)
        {
            // One hidden placeholder gives UiTreeControl its disclosure arrow without materialising collapsed subtrees.
            _stubbed.Add(id);
            _items.Add(new UiTreeItem("stub:" + id, id, ""));
        }
    }

    private void Match(Entity entity)
    {
        if (entity.Tags.Has<DebugUi>())
            return;

        if (Name(entity).Contains(_query, StringComparison.OrdinalIgnoreCase))
        {
            _totalSeen++;
            if (_items.Count < MaxItems)
            {
                string id = NodeId(entity);
                _byId[id] = entity;
                string label = entity.Parent.IsNull ? Name(entity) : $"{Name(entity)}   in {Name(entity.Parent)}";
                _items.Add(new UiTreeItem(
                    id,
                    null,
                    label,
                    Cells: [SizeOf(entity)],
                    Tint: IsShown(entity) ? null : UiRole.TextDim));
            }
        }

        foreach (Entity child in entity.ChildEntities)
            Match(child);
    }

    /// <summary>Whether the entity is drawn: neither it nor anything above it is hidden or switched off.</summary>
    private static bool IsShown(Entity entity)
    {
        for (Entity up = entity; !up.IsNull; up = up.Parent)
        {
            if (!up.Enabled || UiLayout.IsHidden(up))
                return false;
        }
        return true;
    }

    /// <summary>Where the root sits: its ancestors, outermost first.</summary>
    private string PathText()
    {
        if (_root.IsNull)
            return "EVERY ROOT";

        var parts = new List<string>();
        for (Entity up = _root; !up.IsNull; up = up.Parent)
            parts.Add(Name(up));
        parts.Reverse();
        return string.Join("  ›  ", parts);
    }

    /// <summary>What a row calls an entity: what it is, what it says, and its id.</summary>
    private new string Name(Entity entity)
    {
        string kind = KindOf(entity);
        string? words = entity.TryGetComponent(out EntityName name) && !string.IsNullOrWhiteSpace(name.value)
            ? name.value
            : entity.TryGetComponent(out Text text) && !string.IsNullOrWhiteSpace(text.Value)
                ? text.Value
                : null;
        return words is null
            ? $"{kind}  #{entity.Id}"
            : $"{kind}  \"{Shorten(words.ReplaceLineEndings(" "))}\"  #{entity.Id}";
    }

    private static string Shorten(string words) => words.Length > 40 ? words[..39] + "…" : words;

    private static string SizeOf(Entity entity) =>
        entity.TryGetComponent(out Laid laid) && laid.Box.Size != Vector2.Zero
            ? string.Create(CultureInfo.InvariantCulture, $"{laid.Box.Size.X:0}×{laid.Box.Size.Y:0}")
            : "";

    /// <summary>What an entity is, from its most telling component.</summary>
    private string KindOf(Entity entity)
    {
        if (entity.TryGetComponent(out Layer layer))
            return $"LAYER {layer.ZIndex}";
        if (entity.TryGetComponent(out UiContainer container))
        {
            string stack = container.Columns > 0
                ? $"GRID {container.Columns}"
                : container.Direction == StackDirection.Vertical ? "COLUMN" : "ROW";
            return entity.Tags.Has<ButtonVisual>() ? stack + " BUTTON" : stack;
        }
        if (entity.Tags.Has<ButtonVisual>())
            return "BUTTON";

        Archetype archetype = entity.Archetype;
        if (_kinds.TryGetValue(archetype, out string? kind))
            return kind;

        kind = entity.HasComponent<Text>() ? "TEXT" : entity.HasComponent<Rectangle>() ? "RECT" : "ENTITY";
        foreach (ComponentType type in archetype.ComponentTypes)
        {
            if (Plumbing.Contains(type.Type))
                continue;

            kind = UpperSnake(type.Name);
            break;
        }
        _kinds[archetype] = kind;
        return kind;
    }

    /// <summary>UiSliderFill → UI SLIDER FILL, so type names read like the panel's other words.</summary>
    private static string UpperSnake(string name)
    {
        var builder = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1]))
                builder.Append(' ');
            builder.Append(char.ToUpperInvariant(c));
        }
        return builder.ToString();
    }
}
