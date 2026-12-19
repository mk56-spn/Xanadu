using System.Linq;
using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Systems.Canvas;
using Handle = Xanadu.Core.Maths.Handle;

namespace Xanadu.Tools.Shaders;

/// <summary>What a press in the grid asks: open the pressed card's stack, a new stack, or back to the code.</summary>
internal enum GridCommand { Pick, New, Close }

/// <summary>
/// The shader tool's picker: every stack as a card (a live thumbnail over its name)
/// in a scrolling grid, a tab per folder (Game, Lab, Learn…; <see cref="UiTabs"/>), on a
/// scrim over the whole editor, hidden until the bar's SHADERS button opens it on the
/// open stack's tab. Each card is a <see cref="StackCard"/> whose <see cref="Subject"/> is its stack
/// (<see cref="StackOf"/> finds it from any part of the card). A right-click on a card offers RENAME (a field in
/// place of its name; <see cref="Renamed"/> hands back what was typed) and DELETE, which asks first; the shelf reads
/// the picks from <see cref="TakeMenuPick"/> and does the disk's part.
/// </summary>
internal sealed class ShaderGrid
{
    private const int Columns = 5;
    private const float ThumbWidth = 288, ThumbHeight = 162;
    private static readonly Color ScrimColour = new(0f, 0f, 0f, 0.6f);

    private readonly UiNode _scrim;
    private readonly UiNode _strip;
    private readonly UiNode _pages;
    /// <summary>A card's menu for its stack: its entries' places are <see cref="Rename"/> and <see cref="Delete"/>.</summary>
    private static MenuItems CardMenu(string name) => new([new MenuItem("RENAME"), new MenuItem("DELETE", Confirm: true, $"DELETE {name}?")]);

    public const int Rename = 0, Delete = 1;

    /// <summary>The last menu pick not yet taken: the card's stack and the entry.</summary>
    private (Entity Stack, int Item)? _menuPick;

    /// <summary>The card being renamed and its field, while the field is up.</summary>
    private (Entity Card, Entity Field)? _renaming;

    /// <summary>Each folder's tab button and grid, in the order first met.</summary>
    private readonly List<(string Folder, Entity Button, UiNode Grid)> _tabs = [];

    public ShaderGrid(UiNode layer)
    {
        _scrim = layer.Column().Cover().Fill(ScrimColour).Input().With(UiCommand.Of(GridCommand.Close))
            .Pad(UiMetrics.Space.Xl).Cross(StackCrossAlignment.Center).Main(StackMainAlignment.Center);
        UiNode panel = _scrim.Panel().Outlined().Input().Pad(UiMetrics.Space.Lg).Gap(UiMetrics.Space.Md).Cross(StackCrossAlignment.Stretch).Grow();
        UiNode head = panel.Row().Gap(UiMetrics.Space.Sm).Cross(StackCrossAlignment.Center);
        head.Text("SHADERS", UiType.Section).AccentText().Grow();
        head.Button("NEW", UiType.Small).Secondary().Tooltip("Make a new effect from the template and open it").With(UiCommand.Of(GridCommand.New));
        head.Button("CLOSE", UiType.Small).Flat().Tooltip("Back to the open shader (Escape)").With(UiCommand.Of(GridCommand.Close));
        panel.Rect(UiRole.EdgeSubtle, size: new Vector2(0, 1)).Stretch();
        _strip = panel.Row().Gap(UiMetrics.Space.Xs);
        UiNode pages = default;
        panel.Add(new Scroll(grow: 1, stretch: true) { new Custom(p => pages = p.Column().Cross(StackCrossAlignment.Start)) });
        _pages = pages;
        _scrim.Hidden();
    }

    public bool Open { get; private set; }

    /// <summary>Opens the grid on the first frame (<c>--picker</c>), as if SHADERS were pressed.</summary>
    public static bool StartOpen { get; set; }

    /// <summary>Whether to open now for <see cref="StartOpen"/>; true once.</summary>
    public static bool TakeStartOpen()
    {
        bool open = StartOpen;
        StartOpen = false;
        return open;
    }

    /// <summary>Opens on the open stack's tab, or closes.</summary>
    public void Show(bool open)
    {
        Open = open;
        UiLayout.SetHidden(_scrim, !open);
        Entity card = CardOf(Shelf.Open(_scrim.Entity.Store));
        if (open && !card.IsNull && _tabs.FindIndex(tab => tab.Grid.Entity == card.Parent) is >= 0 and int tab)
            _strip.Entity.GetComponent<UiTabs>().Selected = tab;
    }

    /// <summary>The folder a stack's card goes under: the first part of its short name.</summary>
    private static string FolderOf(string name) => name.IndexOf('/') is var slash and > 0 ? name[..slash] : "Other";

    /// <summary>The stack whose card <paramref name="part"/> is part of; null for none.</summary>
    public static Entity StackOf(Entity part)
    {
        for (Entity at = part; !at.IsNull; at = at.Parent)
        {
            if (at.Tags.Has<StackCard>())
                return at.GetComponent<Subject>().Target;
        }
        return default;
    }

    /// <summary>The stack's card; null for none.</summary>
    private static Entity CardOf(Entity stack)
    {
        if (stack.IsNull)
            return default;
        foreach (EntityLink<Subject> link in stack.GetIncomingLinks<Subject>())
        {
            if (link.Entity.Tags.Has<StackCard>())
                return link.Entity;
        }
        return default;
    }

    /// <summary>A card's parts, from the tree: the box clipping the thumbnail, then the name.</summary>
    private static Entity Thumb(Entity card) => card.ChildEntities[0].ChildEntities[0];

    private static Entity NameOf(Entity card) => card.ChildEntities[1];

    /// <summary>The tab for <paramref name="folder"/>, made with its grid the first time.</summary>
    private int TabFor(string folder)
    {
        int tab = _tabs.FindIndex(made => made.Folder == folder);
        if (tab >= 0)
            return tab;
        Entity button = _strip.Button(folder.ToUpperInvariant(), UiType.Small).Flat().Tooltip($"The stacks under Assets/Shaders/{folder}");
        UiNode grid = _pages.Grid(Columns, UiMetrics.Space.Md, UiMetrics.Space.Md).Hidden();
        _tabs.Add((folder, button, grid));
        // The strip's component is its buttons and bodies, so it is made again with every tab.
        int selected = _strip.Entity.TryGetComponent(out UiTabs had) ? had.Selected : 0;
        UiTabs.Attach(_strip.Entity, new UiTabs([.. _tabs.Select(made => made.Button)], [.. _tabs.Select(made => made.Grid.Entity)], Vector2.Zero, selected));
        return _tabs.Count - 1;
    }

    /// <summary>
    /// A stack's card. The effect as shipped, drawn live with its own defaults; a box the thumbnail's size
    /// clips it, as an effect that moves its own vertices (a deform) would draw past it.
    /// </summary>
    public void Add(Entity stack)
    {
        string path = Shelf.PathOf(stack), name = Shelf.ShortName(path);
        UiNode card = _tabs[TabFor(FolderOf(name))].Grid.Column().Fill(UiRole.Raised).Border(UiRole.EdgeSubtle, 1)
            .Pad(UiMetrics.Space.Xs).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch).Width(ThumbWidth + UiMetrics.Space.Xs * 2)
            .Tag<StackCard>().With(new Subject(stack)).With(CardMenu(name));
        UiNode frame = card.Column().Size(ThumbWidth, ThumbHeight).Fill(UiRole.Inset).Clip();
        var size = new Vector2(ThumbWidth, ThumbHeight);
        frame.Rect(Colors.White, size: size).With(new UiMaterial(new CanvasMaterial(path)))
            .Input()
            .Tooltip(path)
            .With(UiCommand.Of(GridCommand.Pick));
        card.Button(name, UiType.Small).Flat().With(UiCommand.Of(GridCommand.Pick));
        card.Entity.OnMenuPicked(item => _menuPick = (StackOf(card), item));
    }

    /// <summary>The last right-click pick on a card, once: its stack and the entry (<see cref="Rename"/>, <see cref="Delete"/>).</summary>
    public (Entity Stack, int Item)? TakeMenuPick()
    {
        (Entity Stack, int Item)? pick = _menuPick;
        _menuPick = null;
        return pick;
    }

    /// <summary>Puts a field holding the stack's name (its last part) in place of its card's name, with the keys.</summary>
    public void BeginRename(Entity stack)
    {
        EndRename();
        Entity card = CardOf(stack);
        string name = Shelf.ShortName(stack);
        UiLayout.SetHidden(NameOf(card), true);
        Entity field = UiNode.Wrap(card).Add(new Field(name[(name.LastIndexOf('/') + 1)..], UiType.Small, width: ThumbWidth,
            height: UiMetrics.Control.Sm)).Node.Entity;
        field.AddTag<TextFieldFocused>();
        _renaming = (card, field);
    }

    /// <summary>The name typed for the card being renamed, once its field lets go of the keys; null until then.</summary>
    public (Entity Stack, string Typed)? Renamed()
    {
        if (_renaming is not { } renaming || renaming.Field.Tags.Has<TextFieldFocused>())
            return null;
        string typed = renaming.Field.GetComponent<TextField>().Value.Trim();
        EndRename();
        return (StackOf(renaming.Card), typed);
    }

    private void EndRename()
    {
        if (_renaming is not { } renaming)
            return;
        UiLayout.DeleteSubtree(renaming.Field);
        UiLayout.SetHidden(NameOf(renaming.Card), false);
        _renaming = null;
    }

    /// <summary>The stack's card shows its path as it is now: its name, and its thumbnail drawing the new path.</summary>
    public static void Retarget(Entity stack)
    {
        Entity card = CardOf(stack);
        string path = Shelf.PathOf(stack), name = Shelf.ShortName(path);
        UiText.Set(NameOf(card), name);
        card.AddComponent(CardMenu(name));
        UiNode.Wrap(Thumb(card)).Tooltip(path).With(new UiMaterial(new CanvasMaterial(path)));
    }

    /// <summary>The stack's thumbnail, its live material: for a picture of the stack elsewhere.</summary>
    public static Entity ThumbOf(Entity stack) => Thumb(CardOf(stack));

    /// <summary>Takes the stack's card out of the grid: the stack is going. Its place stays, so the rest keep theirs.</summary>
    public static void Remove(Entity stack)
    {
        Entity card = CardOf(stack);
        UiLayout.SetHidden(card, true);
        card.RemoveComponent<Subject>();
        card.RemoveTag<StackCard>();
    }

    /// <summary>Each card as its stack is: bright blue for the one open, the rest at rest, a dot on the name when it has edits not yet saved.</summary>
    public void Mark()
    {
        foreach (Entity stack in Shelf.All(_scrim.Entity.Store))
        {
            Entity card = CardOf(stack);
            Entity name = NameOf(card);
            UiNode button = UiNode.Wrap(name);
            bool picked = stack.Tags.Has<Selected>();
            UiNode.Wrap(card).Border(picked ? UiRole.Accent : UiRole.EdgeSubtle, 1);
            if (picked)
                button.Chosen(true);
            else
                button.QuietChosen(false);
            UiText.Set(name, StackFiles.Of(stack, FilesState.Edited) is not null ? Shelf.ShortName(stack) + " •" : Shelf.ShortName(stack));
            name.AddTag<Dirty>();
        }
    }
}
