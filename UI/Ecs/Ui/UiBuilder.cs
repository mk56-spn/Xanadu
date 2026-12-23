using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Ui.Systems;
using LayerComponent = Xanadu.Ui.Ecs.Ui.Layer;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>Chainable builder for layers, containers, and rectangles.</summary>
public sealed partial class UiBuilder(EntityStore entities, IVisualItemFactory visuals)
{
    private static readonly Color DefaultContainerColor = Palette.SurfaceAlt;

    private readonly EntityStore _entities = entities;
    private readonly IVisualItemFactory _visuals = visuals;
    private CreateEntityBatch? _createBatch;

    /// <summary>
    /// The factory this builder creates canvas items with. Exposed so a tree can
    /// be continued through <see cref="UiNode.Wrap"/> without inventing a
    /// second one (which would need the engine in tests).
    /// </summary>
    public IVisualItemFactory Visuals => _visuals;
    private Entity _root;

    private Entity _current;
    private Entity _layer;
    private int _layerZIndex;

    /// <summary>
    /// Used when a builder is begun without a factory. Unit tests set it to a
    /// fake, since the default one needs the engine's rendering server.
    /// </summary>
    public static IVisualItemFactory? DefaultVisuals { get; set; }

    public static UiBuilder Begin(EntityStore entities, IVisualItemFactory? visuals = null)
    {
        UiTreeEvents.Ensure(entities);
        return new UiBuilder(entities, visuals ?? DefaultVisuals ?? HostPlatform.Visuals);
    }

    /// <summary>The entity currently receiving children.</summary>
    public Entity Current => _current;

    public UiBuilder Layer(int zIndex)
    {
        Entity layer = _entities.CreateEntity(
            new VisualItem(_visuals.CreateCanvasItem()),
            new LayerComponent(zIndex));

        _layerZIndex = zIndex;
        _layer = layer;
        _root = layer;
        _current = layer;
        return this;
    }

    public UiBuilder Container(
        Vector2 position,
        Vector2 size,
        StackDirection direction = StackDirection.Horizontal,
        float spacing = 0,
        bool clip = false,
        Color? color = null,
        string? text = null,
        bool takesInput = false,
        float padding = 0,
        StackCrossAlignment cross = StackCrossAlignment.Center,
        bool autoWidth = false,
        bool autoHeight = false,
        bool anchorTop = false,
        StackMainAlignment main = StackMainAlignment.Center,
        float skew = 0,
        bool anchorLeft = false,
        int columns = 0,
        float lineSpacing = -1)
    {
        RequireLayer();

        Tags tags = takesInput
            ? Tags.Get<Dirty, LayoutDirty, TakesInput>()
            : Tags.Get<Dirty, LayoutDirty>();

        CreateEntityBatch batch = BeginEntity(position, size, tags)
            .Add(new FillColor(color ?? DefaultContainerColor))
            .Add(new UiContainer(
                direction,
                spacing,
                clip,
                padding,
                cross,
                autoWidth,
                autoHeight,
                anchorTop,
                main,
                skew,
                anchorLeft,
                columns,
                lineSpacing));
        if (text is not null)
            batch.Add(new Text(text));

        Entity container = batch.CreateEntity();
        AddChild(_current, container);
        _current = container;
        return this;
    }

    /// <summary>
    /// A container that lays its children out in a grid of
    /// <paramref name="columns"/> columns, filling row by row. With
    /// <paramref name="autoSize"/> it shrinks to fit its cells.
    /// </summary>
    public UiBuilder Grid(
        Vector2 position,
        Vector2 size,
        int columns,
        float spacing = 0,
        float lineSpacing = -1,
        float padding = 0,
        bool autoSize = true,
        Color? color = null,
        bool takesInput = false,
        StackMainAlignment main = StackMainAlignment.Center,
        StackCrossAlignment cross = StackCrossAlignment.Center) =>
        Container(
            position,
            size,
            StackDirection.Horizontal,
            spacing,
            color: color ?? new Color(0, 0, 0, 0),
            takesInput: takesInput,
            padding: padding,
            cross: cross,
            autoWidth: autoSize,
            autoHeight: autoSize,
            main: main,
            columns: Math.Max(1, columns),
            lineSpacing: lineSpacing);

    /// <summary>An unstyled/attached text drawable.</summary>
    public Entity Text(
        string value,
        Vector2 size,
        int fontSize = UiTheme.FontSize,
        Color? color = null,
        TextAlign align = TextAlign.Center,
        Vector2? position = null)
    {
        RequireLayer();
        Entity label = BeginEntity(position ?? Vector2.Zero, size, Tags.Get<Dirty>())
            .Add(new FillColor(new Color(0, 0, 0, 0)))
            .Add(new Text(value))
            .Add(new TextStyle(fontSize, color ?? UiRole.Text))
            .Add(new TextAlignment(align))
            .CreateEntity();
        AddChild(_current, label);
        return label;
    }

    /// <summary>A button with fill, text style, and hover/flash visual state.</summary>
    public Entity Button(
        string value,
        Vector2 size,
        Color? color = null,
        Vector2? position = null,
        int fontSize = UiTheme.FontSize)
    {
        RequireLayer();
        Entity button = BeginEntity(position ?? Vector2.Zero, size, Tags.Get<Dirty, TakesInput, ButtonVisual>())
            .Add(new FillColor(color ?? UiRole.Primary))
            .Add(new Text(value))
            .Add(new TextStyle(fontSize, color is null ? UiRole.OnPrimary : UiRole.Text))
            .CreateEntity();
        AddChild(_current, button);
        return button;
    }

    /// <summary>A panel container with sensible padding, spacing, and colors.</summary>
    public UiBuilder Panel(
        Vector2 position,
        Vector2 size,
        StackDirection direction = StackDirection.Vertical,
        StackCrossAlignment cross = StackCrossAlignment.Start,
        bool autoHeight = false,
        StackMainAlignment main = StackMainAlignment.Center)
    {
        return Container(
            position,
            size,
            direction,
            spacing: UiTheme.ContainerSpacing,
            color: UiRole.Surface,
            padding: UiTheme.ContainerPadding,
            cross: cross,
            autoHeight: autoHeight,
            main: main);
    }

    /// <summary>
    /// Creates a labeled dropdown in the current parent. The list and options
    /// are created as siblings on the layer so they do not participate in the
    /// parent container's stack.
    /// </summary>
    public UiDropdownControl Dropdown(
        string label,
        IReadOnlyList<string> options,
        int selected = 0,
        Vector2? size = null,
        bool closeOthers = true,
        Color? buttonColor = null,
        Func<int, Color>? optionColor = null)
    {
        RequireLayer();

        float width = size?.X ?? 280f;
        float buttonHeight = size?.Y ?? UiTheme.ButtonHeight;
        Entity button = Button(
            label,
            new Vector2(width, buttonHeight),
            buttonColor ?? UiRole.Primary);

        return DropdownList(button, options, selected, closeOthers, optionColor);
    }

    /// <summary>
    /// Gives an existing button a dropdown list built on this builder's layer.
    /// The button can live elsewhere, such as a header, while its list floats
    /// on a higher layer and draws above the panels beneath it.
    /// </summary>
    public UiDropdownControl DropdownList(
        Entity button,
        IReadOnlyList<string> options,
        int selected = 0,
        bool closeOthers = true,
        Func<int, Color>? optionColor = null)
    {
        RequireLayer();

        float width = button.GetComponent<Rectangle>().Bounds.Size.X;
        float listHeight = Math.Max(
            4f,
            options.Count *
            (UiTheme.DropdownOptionHeight + UiTheme.DropdownOptionSpacing) + 4f);

        // Closed lists start hidden, as the dropdown system leaves them on close.
        Entity list = RectEntity(
            Vector2.Zero,
            new Vector2(width, listHeight),
            UiRole.Surface,
            takesInput: true);
        list.AddTag<LayoutIgnore>();
        UiLayout.SetHidden(list, true);
        list.AddTag<DropdownListPanel>();
        UiMotions.Default(list, UiDefaultMotions.Dropdown);
        var optionEntities = new List<Entity>();
        for (int i = 0; i < options.Count; i++)
        {
            Color optionFill = optionColor?.Invoke(i) ?? UiRole.Raised;
            Entity option = RectEntity(
                Vector2.Zero,
                new Vector2(width - 12, UiTheme.DropdownOptionHeight),
                optionFill,
                options[i],
                takesInput: true);
            option.AddTag<LayoutIgnore>();
            UiLayout.SetHidden(option, true);
            UiMotions.Default(option, UiDefaultMotions.Dropdown);
            option.AddComponent(new TextStyle(
                UiTheme.FontSize,
                UiRole.Text));
            option.AddTag<ButtonVisual>();
            option.Add(new Owner(button), new ListIndex(i), Tags.Get<DropdownItem>());
            optionEntities.Add(option);
        }

        button.AddComponent(new Dropdown(list, selected, new Vector2(width, listHeight), closeOthers));
        return new UiDropdownControl(button, list, optionEntities);
    }

    public UiBuilder Rect(
        Vector2 position,
        Vector2 size,
        Color color,
        string? text = null,
        bool takesInput = false)
    {
        RectEntity(position, size, color, text, takesInput);
        return this;
    }

    /// <summary>Creates a rectangle and returns its entity for further setup.</summary>
    public Entity RectEntity(
        Vector2 position,
        Vector2 size,
        Color color,
        string? text = null,
        bool takesInput = false)
    {
        RequireLayer();

        Tags tags = takesInput
            ? Tags.Get<Dirty, TakesInput>()
            : Tags.Get<Dirty>();

        CreateEntityBatch batch = BeginEntity(position, size, tags)
            .Add(new FillColor(color));
        if (text is not null)
            batch.Add(new Text(text));

        Entity rect = batch.CreateEntity();
        AddChild(_current, rect);
        return rect;
    }

    /// <summary>Creates an image drawable backed by a texture.</summary>
    public Entity ImageEntity(
        Vector2 position,
        Vector2 size,
        Handle texture)
    {
        RequireLayer();

        Entity image = BeginEntity(position, size, Tags.Get<Dirty>())
            .Add(new UiImage(texture))
            .CreateEntity();
        AddChild(_current, image);
        return image;
    }

    /// <summary>Creates a gradient-filled rectangle with no solid FillColor.</summary>
    public Entity LinearGradientEntity(
        Vector2 position,
        Vector2 size,
        LinearGradient gradient,
        bool takesInput = false)
    {
        RequireLayer();

        Tags tags = takesInput
            ? Tags.Get<Dirty, TakesInput>()
            : Tags.Get<Dirty>();

        Entity entity = BeginEntity(position, size, tags)
            .Add(gradient)
            .CreateEntity();
        AddChild(_current, entity);
        return entity;
    }

    /// <summary>Resumes adding children under an existing entity.</summary>
    public UiBuilder Use(Entity parent)
    {
        if (parent.IsNull)
            throw new ArgumentException("Parent entity is null.", nameof(parent));

        _current = parent;
        _root = parent;
        if (parent.TryGetComponent<LayerComponent>(out LayerComponent layer))
        {
            // Resuming on a layer itself: new entities belong to that layer.
            _layer = parent;
            _layerZIndex = layer.ZIndex;
        }
        else if (parent.TryGetComponent<Drawable>(out Drawable drawable))
        {
            _layerZIndex = drawable.ZIndex;
        }
        return this;
    }

    public UiBuilder End()
    {
        if (_current != _root)
            _current = _current.Parent;

        return this;
    }

    /// <summary>Adds an existing entity to a container and flags the container.</summary>
    public void AddChild(Entity parent, Entity child) => parent.AddChild(child);

    /// <summary>Starts a single-archetype create batch with the shared visual, bounds, laid-out box, and pointer components.</summary>
    private CreateEntityBatch BeginEntity(Vector2 position, Vector2 size, Tags tags) =>
        BeginEntity(position, new Rect2(-size / 2, size), tags);

    private CreateEntityBatch BeginEntity(Vector2 position, Rect2 bounds, Tags tags)
    {
        CreateEntityBatch batch = _createBatch ??= new CreateEntityBatch(_entities);
        batch.Clear();
        batch.Add(new VisualItem(_visuals.CreateCanvasItem()))
            .Add(new Rectangle(bounds))
            .Add(new Drawable(_layerZIndex))
            .Add(new Position(position))
            .Add(new Laid(bounds, position))
            .Add(new PointerIn())
            .AddTags(tags);
        return batch;
    }

    private void RequireLayer()
    {
        if (_current.IsNull)
            throw new InvalidOperationException("Call Layer(...) before adding UI entities.");
    }
}
