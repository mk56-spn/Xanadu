using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>A fill and the colour of whatever sits on it, such as a button's label.</summary>
public readonly record struct UiTone(Color Fill, Color On);

/// <summary>
/// What colours mean on a screen, by job rather than by hue: the main action,
/// a secondary one, a panel, the backing behind controls over a busy view, and
/// the text colours. Controls ask for a role through a variant such as
/// <see cref="UiNode.Primary"/>, never for a colour, so restyling a screen is
/// changing its theme rather than every control on it.
/// </summary>
public sealed record UiThemeRoles
{
    public required string Name { get; init; }

    /// <summary>The main action of a screen or group.</summary>
    public required UiTone Primary { get; init; }

    /// <summary>Every other action.</summary>
    public required UiTone Secondary { get; init; }

    /// <summary>An action that should not draw the eye: no fill, dim text.</summary>
    public required UiTone Quiet { get; init; }

    /// <summary>An action that destroys something.</summary>
    public required UiTone Danger { get; init; }

    /// <summary>The one choice of a group that is on: a toggled view, a chosen sort.</summary>
    public required UiTone Chosen { get; init; }

    /// <summary>An opaque panel.</summary>
    public required Color Surface { get; init; }

    /// <summary>A see-through panel behind controls that sit over a busy view, for contrast.</summary>
    public required Color Backing { get; init; }

    /// <summary>The line round a panel that has to stand apart from what is behind it.</summary>
    public required Color Edge { get; init; }

    public required Color Text { get; init; }
    public required Color TextDim { get; init; }

    /// <summary>Titles and highlighted text.</summary>
    public required Color Accent { get; init; }

    /// <summary>A recessed well, such as a meter's empty track.</summary>
    public required Color Inset { get; init; }

    /// <summary>A panel raised off the surface: rows, dropdown options, tooltips. A picked one shows <see cref="Selected"/>.</summary>
    public Color Raised { get; init; } = Palette.SurfaceAlt;

    /// <summary>A selected row or item.</summary>
    public Color Selected { get; init; } = Palette.Selected;

    /// <summary>The ring round the focused control.</summary>
    public Color Focus { get; init; } = Palette.TextBright;

    /// <summary>The whole screen behind everything.</summary>
    public Color Backdrop { get; init; } = Palette.Background;

    /// <summary>Text that has to stand out: a playhead's label, a pressed control's caption.</summary>
    public Color TextBright { get; init; } = Palette.TextBright;

    /// <summary>Text that reads but stays back: hints, statuses, counts.</summary>
    public Color TextMuted { get; init; } = Palette.TextMuted;

    /// <summary>A faint line: minor ticks, grid rules.</summary>
    public Color EdgeSubtle { get; init; } = Palette.BorderSubtle;

    /// <summary>A grid's rules, under what sits on it.</summary>
    public Color GridLine { get; init; } = Palette.GridLine;

    /// <summary>A field you type into, at rest.</summary>
    public Color Field { get; init; } = Palette.SurfaceInset;

    /// <summary>A field while it has the keyboard.</summary>
    public Color FieldFocused { get; init; } = new("#172554");

    /// <summary>A greyed-out field's fill.</summary>
    public Color Greyed { get; init; } = Palette.SurfaceDisabled;

    /// <summary>The code editor's chrome and syntax colours.</summary>
    public UiCodeColours Code { get; init; } = new();

    /// <summary>A reading that is fine, such as a meter well under its limit.</summary>
    public required Color Good { get; init; }

    /// <summary>A reading getting close to a limit.</summary>
    public required Color Warn { get; init; }

    /// <summary>A reading at or past a limit.</summary>
    public required Color Bad { get; init; }

    /// <summary>
    /// Colours that only tell things apart, such as kinds of item in a chart.
    /// They mean nothing on their own: whoever shows the categories decides
    /// which is which, and asks for them by index (<see cref="Category"/>).
    /// </summary>
    public required Color[] Categories { get; init; }

    /// <summary>How far a category tints a surface: enough to tell kinds apart, not so much the text on it stops reading.</summary>
    public float CategoryTint { get; init; } = 0.24f;

    /// <summary>Category <paramref name="index"/>'s colour; indices past the end wrap round.</summary>
    public Color Category(int index) => Categories[((index % Categories.Length) + Categories.Length) % Categories.Length];

    /// <summary>A surface tinted with category <paramref name="index"/>, and the text that reads on it.</summary>
    public UiTone CategoryTone(int index) => new(Surface.Lerp(Category(index), CategoryTint), Text);

    /// <summary>How far a hovered control's fill moves towards white.</summary>
    public float HoverLift { get; init; } = 0.16f;

    /// <summary>How much a greyed-out control's fill darkens.</summary>
    public float DisabledDarken { get; init; } = 0.55f;

    /// <summary>A whole hover fade, out to in; turning round mid-way takes its share.</summary>
    public float HoverSeconds { get; init; } = 1f / 12f;

    /// <summary>The white flash of a press, fading out.</summary>
    public float FlashSeconds { get; init; } = 0.12f;
}

/// <summary>
/// The built-in themes. A subtree takes one with <see cref="UiNode.Theme"/>;
/// everything built inside it resolves its roles from the nearest themed
/// ancestor, and anything with none uses <see cref="Default"/>.
/// </summary>
public static class UiThemes
{
    private static readonly Color Clear = new(0f, 0f, 0f, 0f);

    /// <summary>The tools' look: muted blue actions on slate panels; bright blue is kept for what is toggled on.</summary>
    public static readonly UiThemeRoles Tools = new()
    {
        Name = "Tools",
        Primary = new UiTone(Palette.PrimaryMuted, Palette.Text),
        Secondary = new UiTone(Palette.Muted, Palette.Text),
        Quiet = new UiTone(Clear, Palette.TextDim),
        Danger = new UiTone(Palette.Danger, Palette.TextBright),
        Chosen = new UiTone(Palette.Primary, Palette.TextBright),
        Surface = Palette.Surface,
        Backing = new Color(0f, 0f, 0f, 0.3f),
        Edge = Palette.BorderStrong,
        EdgeSubtle = new Color("#2f2f2f"),
        Text = Palette.Text,
        TextDim = Palette.TextDim,
        Accent = Palette.Accent,
        Inset = Palette.SurfaceDeep,
        Good = Palette.Success,
        Warn = Palette.Warning,
        Bad = Palette.DangerBright,
        Categories =
        [
            Palette.Gold, Palette.GoldLight, Palette.InfoSoft, Palette.Cyan,
            Palette.Violet, Palette.Lime, Palette.Pink, Palette.TextDim, Palette.BorderSubtle, Palette.Warning,
        ],
    };

    /// <summary>The menus, after song select: gold for the main action and titles, dark text on the gold.</summary>
    public static readonly UiThemeRoles Menu = Tools with
    {
        Name = "Menu",
        Primary = new UiTone(Palette.Gold, new Color("#141414")),
        Accent = Palette.Gold,
    };

    /// <summary>The play HUD: the menus' gold, with everything else on see-through black over the field.</summary>
    public static readonly UiThemeRoles Hud = Menu with
    {
        Name = "Hud",
        Secondary = new UiTone(Tools.Backing, Palette.Gold),
        Surface = Tools.Backing,
    };

    /// <summary>The debug overlays (F1, F3, F4, F6, terminal): the tools' dark slate look, independent of tool restyling.</summary>
    public static readonly UiThemeRoles Debug = Tools with { Name = "Debug" };

    /// <summary>The theme of row 0, as it looks now (<see cref="Restyle"/> may have changed it).</summary>
    public static UiThemeRoles Default => Live[0];

    /// <summary>The built-in themes, one per row of the GPU table (<see cref="UiPaint.Table"/>); a row is named by its built-in.</summary>
    private static readonly UiThemeRoles[] Rows = [Tools, Menu, Hud, Debug];

    /// <summary>What each row shows now: its built-in until restyled.</summary>
    private static readonly UiThemeRoles[] Live = [.. Rows];

    /// <summary>Every row as it looks now, in the GPU table's order; the first is the default.</summary>
    public static IReadOnlyList<UiThemeRoles> All => Live;

    /// <summary>Counts restyles, so whoever keeps the table knows to send it again.</summary>
    public static int Version { get; private set; }

    /// <summary>
    /// Shows <paramref name="row"/>'s row (named by its built-in) as <paramref name="look"/> from now on: every node
    /// under that theme restyles on the GPU, nothing is rebuilt. Colours a control took as plain values when built
    /// keep them.
    /// </summary>
    public static void Restyle(UiThemeRoles row, UiThemeRoles look)
    {
        int index = IndexOf(row);
        if (Live[index] == look)
            return;
        Live[index] = look;
        Version++;
    }

    /// <summary><paramref name="roles"/>' row in the GPU table: a built-in, or a row's look now.</summary>
    public static int IndexOf(UiThemeRoles roles)
    {
        for (int i = 0; i < Rows.Length; i++)
            if (ReferenceEquals(Rows[i], roles) || ReferenceEquals(Live[i], roles))
                return i;
        throw new ArgumentException($"theme {roles.Name} isn't a row of UiThemes", nameof(roles));
    }

    /// <summary>The theme in force at <paramref name="entity"/>: its own, else its nearest themed ancestor's.</summary>
    public static UiThemeRoles Of(Entity entity)
    {
        for (Entity node = entity; !node.IsNull; node = node.Parent)
        {
            if (node.TryGetComponent(out UiThemeScope scope))
                return Live[scope.Row];
        }

        return Default;
    }
}

/// <summary>Gives a node and everything under it a theme's row; see <see cref="UiThemes"/>.</summary>
public struct UiThemeScope(int row) : IComponent
{
    public int Row = row;
}
