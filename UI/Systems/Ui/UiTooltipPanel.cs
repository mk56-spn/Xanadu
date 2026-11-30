using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// What every tooltip system shares: which control is hovered, how big its
/// text makes the panel, and writing that text and size onto the panel.
/// Text that fits on one line keeps a one-line panel as wide as it; longer text
/// wraps at <see cref="WrapWidth"/> and the panel grows as tall as its lines.
/// A panel made by <see cref="Create"/> holds its text in a label inside it,
/// inset by the padding; one that holds its own text still shows one line.
/// A hovered control with a <see cref="UiTooltipPicture"/> also gets its look's picture over the text, in one of two
/// children made with the panel (one for a texture, one taking the look's material), the other hidden.
/// Where the panel goes and when it shows is up to each system.
/// </summary>
public static class UiTooltipPanel
{
    private const float CharWidth = 6.2f;
    private const float HorizontalPadding = 24f;
    private const float MinWidth = 96f;
    private const float MaxWidth = 360f;

    /// <summary>The panel's width once its text wraps.</summary>
    private const float WrapWidth = 480f;

    private const float VerticalPadding = 8f;

    /// <summary>A picture's width; its height follows its look's proportions, no taller than <see cref="PictureTallest"/>.</summary>
    private const float PictureWidth = 256f, PictureTallest = 256f;

    /// <summary>Between the panel's edge and its picture, and between the picture and the text.</summary>
    private const float PicturePadding = 6f;

    /// <summary>
    /// A hidden tooltip panel of one-line <paramref name="height"/> on the builder's layer, its
    /// text in a label child that wraps when the text is long.
    /// </summary>
    public static Entity Create(UiBuilder ui, float height)
    {
        Vector2 size = Size("", height);
        Entity panel = ui.RectEntity(Vector2.Zero, size, UiPaint.Role(UiPaint.Slot.Raised, 0.96f), takesInput: false);
        Entity label = ui.Use(panel).RectEntity(Vector2.Zero, size - new Vector2(HorizontalPadding, 0), new Color(0, 0, 0, 0), "", takesInput: false);
        label.AddComponent(new TextStyle(UiTheme.SmallFontSize, UiRole.Text));
        UiLayout.SetHidden(ui.ImageEntity(Vector2.Zero, Vector2.One, default), true);
        Entity drawn = ui.RectEntity(Vector2.Zero, Vector2.One, Colors.White);
        UiLayout.SetHidden(drawn, true);
        ui.End();
        UiLayout.SetHidden(panel, true);
        UiMotions.Default(panel, UiDefaultMotions.Tooltip);
        return panel;
    }

    /// <summary>The entity that carries a panel's text: its label, or the panel itself.</summary>
    public static Entity Label(Entity tooltip)
    {
        foreach (Entity child in tooltip.ChildEntities)
        {
            if (child.HasComponent<Text>())
                return child;
        }

        return tooltip;
    }

    /// <summary>The topmost hovered entity that carries a tooltip, or default.</summary>
    public static Entity Hovered(EntityStore store)
    {
        foreach (Entity entity in store
                     .Query<UiTooltip>()
                     .AllTags(Tags.Get<Hovered>())
                     .Entities)
        {
            return entity;
        }

        return default;
    }

    /// <summary>
    /// The panel size that fits <paramref name="text"/>: one line within the width limits, or,
    /// past <see cref="MaxWidth"/>, wrapped at <see cref="WrapWidth"/> and as tall as its lines.
    /// </summary>
    public static Vector2 Size(string text, float height)
    {
        float line = HorizontalPadding + text.Length * CharWidth;
        if (line <= MaxWidth)
            return new(Math.Max(line, MinWidth), height);
        float lines = UiTextFit.WrappedHeight(text, UiTheme.SmallFontSize, WrapWidth - HorizontalPadding);
        return new(WrapWidth, Math.Max(height, lines + 2 * VerticalPadding));
    }

    /// <summary>Whether <see cref="Size"/> wraps this text.</summary>
    private static bool Wraps(string text) => HorizontalPadding + text.Length * CharWidth > MaxWidth;

    /// <summary>The picture a look gives a tooltip: zero for none, else <see cref="PictureWidth"/> wide at its proportions.</summary>
    public static Vector2 PictureSize(Entity look)
    {
        if (look.IsNull || !(look.HasComponent<UiImage>() || look.HasComponent<UiMaterial>()) || !look.TryGetComponent(out Rectangle rect)
            || rect.Bounds.Size.X <= 0 || rect.Bounds.Size.Y <= 0)
            return Vector2.Zero;
        float height = Math.Min(PictureTallest, PictureWidth * rect.Bounds.Size.Y / rect.Bounds.Size.X);
        return new(height * rect.Bounds.Size.X / rect.Bounds.Size.Y, height);
    }

    /// <summary>The panel size for <paramref name="text"/> under <paramref name="look"/>'s picture (see <see cref="Size(string, float)"/>).</summary>
    public static Vector2 Size(string text, float height, Entity look)
    {
        Vector2 words = Size(text, height);
        Vector2 picture = PictureSize(look);
        return picture == Vector2.Zero
            ? words
            : new(Math.Max(words.X, picture.X + 2 * PicturePadding), words.Y + picture.Y + PicturePadding);
    }

    /// <summary>
    /// Puts the text and size on the panel (and its label, inset), marking them dirty only when either changed; with a
    /// <paramref name="look"/>, its picture goes over the text (the size from <see cref="Size(string, float, Entity)"/>).
    /// </summary>
    public static void SetContent(Entity tooltip, string text, Vector2 size, Entity look = default)
    {
        Resize(tooltip, size);
        Entity label = Label(tooltip);
        if (label != tooltip)
        {
            Vector2 picture = ShowPicture(tooltip, look, size);
            float above = picture == Vector2.Zero ? 0 : picture.Y + PicturePadding;
            Vector2 words = size - new Vector2(0, above);
            UiLayout.Move(label, new Vector2(0, above / 2));
            bool wraps = Wraps(text);
            Resize(label, words - (wraps ? new Vector2(HorizontalPadding, 2 * VerticalPadding) : new Vector2(HorizontalPadding, 0)));
            if (wraps != label.Tags.Has<TextWrap>())
            {
                if (wraps)
                    label.AddTag<TextWrap>();
                else
                    label.RemoveTag<TextWrap>();
                label.AddTag<Dirty>();
            }
        }

        UiText.Set(label, text);
    }

    /// <summary>The panel's picture of <paramref name="look"/> in its top part, the child for its kind shown; its size, zero for none.</summary>
    private static Vector2 ShowPicture(Entity tooltip, Entity look, Vector2 size)
    {
        Vector2 picture = PictureSize(look);
        Entity image = default, drawn = default;
        foreach (Entity child in tooltip.ChildEntities)
        {
            if (child.HasComponent<UiImage>())
                image = child;
            else if (!child.HasComponent<Text>())
                drawn = child;
        }

        if (image.IsNull || drawn.IsNull)
            return Vector2.Zero;
        bool textured = picture != Vector2.Zero && look.HasComponent<UiImage>();
        bool material = picture != Vector2.Zero && !textured;
        UiLayout.SetHidden(image, !textured);
        UiLayout.SetHidden(drawn, !material);
        Entity shown = textured ? image : material ? drawn : default;
        if (shown.IsNull)
            return Vector2.Zero;
        if (textured && image.GetComponent<UiImage>().Texture != look.GetComponent<UiImage>().Texture)
        {
            image.GetComponent<UiImage>().Texture = look.GetComponent<UiImage>().Texture;
            image.AddTag<Dirty>();
        }

        if (material)
            drawn.AddComponent(look.GetComponent<UiMaterial>());
        Resize(shown, picture);
        UiLayout.Move(shown, new Vector2(0, -size.Y / 2 + PicturePadding + picture.Y / 2));
        return picture;
    }

    private static void Resize(Entity entity, Vector2 size)
    {
        ref Rectangle rectangle = ref entity.GetComponent<Rectangle>();
        if (rectangle.Bounds.Size == size)
            return;
        rectangle.Bounds = new Rect2(-size / 2, size);
        entity.AddTag<Dirty>();
    }

    /// <summary>Empties the panel's text, so a hidden tooltip does not flash the old one when shown.</summary>
    public static void Clear(Entity tooltip)
    {
        UiText.Set(Label(tooltip), "");
        ShowPicture(tooltip, default, Vector2.Zero);
    }
}
