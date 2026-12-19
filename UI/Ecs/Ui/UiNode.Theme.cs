
namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// Themed variants: a control asks for a role and the theme in force gives the
/// colours on the GPU (<see cref="UiPaint"/>), so a screen is restyled by its
/// theme, not by editing each control, and nothing is repainted on the CPU.
/// </summary>
public readonly partial struct UiNode
{
    /// <summary>Gives this node and everything built under it <paramref name="roles"/>.</summary>
    public UiNode Theme(UiThemeRoles roles) => IsNull ? this : With(new UiThemeScope(UiThemes.IndexOf(roles)));

    /// <summary>The theme in force here: this node's, else its nearest themed ancestor's.</summary>
    public UiThemeRoles Roles => IsNull ? UiThemes.Default : UiThemes.Of(_entity);

    /// <summary>The main action of a screen or group.</summary>
    public UiNode Primary() => Tone(UiPaint.Slot.PrimaryFill, UiPaint.Slot.PrimaryOn);

    /// <summary>
    /// The one action a screen is there for, drawing the eye past its other actions (the shader tool's SAVE): the
    /// theme's accent, its words in the surface's colour. Where a theme's primary tone is muted, as the tools' is.
    /// </summary>
    public UiNode Accented() => Tone(UiPaint.Slot.Accent, UiPaint.Slot.Surface);

    /// <summary>Any other action.</summary>
    public UiNode Secondary() => Tone(UiPaint.Slot.SecondaryFill, UiPaint.Slot.SecondaryOn);

    /// <summary>An action that should not draw the eye.</summary>
    public UiNode Quiet() => Tone(UiPaint.Slot.QuietFill, UiPaint.Slot.QuietOn);

    /// <summary>A flat toolbar action or list row: clear at rest with full-contrast text, lit on hover.</summary>
    public UiNode Flat() => Tone(UiPaint.Slot.QuietFill, UiPaint.Slot.SecondaryOn);

    /// <summary>An action that destroys something.</summary>
    public UiNode Danger() => Tone(UiPaint.Slot.DangerFill, UiPaint.Slot.DangerOn);

    /// <summary>One choice of a group: secondary, turning to the chosen tone on the GPU while <see cref="Picked"/> (<paramref name="on"/>).</summary>
    public UiNode Chosen(bool on)
    {
        if (IsNull)
            return this;

        Secondary();
        if (on)
            _entity.AddTag<Picked>();
        else
            _entity.RemoveTag<Picked>();
        return this;
    }

    /// <summary>One choice of a quiet group (list rows, flat toolbar toggles): clear at rest with readable text, turning to the chosen tone on the GPU while <see cref="Picked"/> (<paramref name="on"/>).</summary>
    public UiNode QuietChosen(bool on)
    {
        if (IsNull)
            return this;

        Flat();
        if (on)
            _entity.AddTag<Picked>();
        else
            _entity.RemoveTag<Picked>();
        return this;
    }

    /// <summary>A surface tinted with category <paramref name="index"/> (<see cref="UiThemeRoles.Categories"/>), such as a card of one kind.</summary>
    public UiNode CategoryTone(int index) => Tone(UiPaint.CategoryTone(index), UiPaint.Role(UiPaint.Slot.Text));

    /// <summary>Filled with category <paramref name="index"/>'s own colour, such as a swatch or a stripe.</summary>
    public UiNode CategoryFill(int index) => Fill(UiPaint.Category(index));

    /// <summary>Text in category <paramref name="index"/>'s colour, such as a heading over that kind.</summary>
    public UiNode CategoryText(int index) => TextColor(UiPaint.Category(index));

    /// <summary>An opaque panel fill.</summary>
    public UiNode Solid() => Fill(UiPaint.Role(UiPaint.Slot.Surface));

    /// <summary>The see-through backing behind controls over a busy view.</summary>
    public UiNode Backing() => Fill(UiPaint.Role(UiPaint.Slot.Backing));

    /// <summary>A line round the node in the theme's edge colour, so it stands apart from what is behind it.</summary>
    public UiNode Outlined(float width = 1) => Border(UiPaint.Role(UiPaint.Slot.Edge), width);

    /// <summary>Text in the theme's accent, for titles and highlights.</summary>
    public UiNode AccentText() => TextColor(UiPaint.Role(UiPaint.Slot.Accent));

    /// <summary>Text in the theme's dim colour, for captions.</summary>
    public UiNode DimText() => TextColor(UiPaint.Role(UiPaint.Slot.TextDim));

    /// <summary>Text in the theme's bad colour, for what failed.</summary>
    public UiNode BadText() => TextColor(UiPaint.Role(UiPaint.Slot.Bad));

    private UiNode Tone(UiPaint.Slot fill, UiPaint.Slot on) => Tone(UiPaint.Role(fill), UiPaint.Role(on));

    /// <summary>Fills with a tone and colours the text on it.</summary>
    private UiNode Tone(Color fill, Color on)
    {
        if (IsNull)
            return this;

        Fill(fill);
        TextColor(on);
        return this;
    }
}
