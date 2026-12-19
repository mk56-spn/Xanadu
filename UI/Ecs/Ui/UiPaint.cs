using System.Numerics;
using Friflo.Engine.ECS;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// What a recorded colour can be: a plain colour, or a <b>paint</b> the canvas
/// stack resolves on the GPU (Assets/Shaders/Engine/canvas/expand.slang). A
/// <see cref="Role"/> names a slot of the theme in force at the drawn node, so a
/// theme switch or a node turning picked restyles nothing on the CPU; a
/// <see cref="Lit"/> colour takes the node's hover, press and greyed-out looks.
/// </summary>
/// <remarks>
/// A paint rides in the colour itself, so every canvas call carries it unchanged:
/// alpha −1 is a role (slot in red, alpha in green, lit in blue), alpha −2 − a is
/// a lit colour of alpha a, and alpha −4 is a mix of two roles (slots in red and
/// green, how far in blue). Nothing on the CPU mixes them: only plain colours take
/// arithmetic; roles go through <see cref="Faded"/> and <see cref="Mix"/>.
/// </remarks>
public static class UiPaint
{
    /// <summary>The theme's colours, as the GPU table holds them; a role names one.</summary>
    public enum Slot
    {
        PrimaryFill, PrimaryOn, SecondaryFill, SecondaryOn, QuietFill, QuietOn, DangerFill, DangerOn,
        ChosenFill, ChosenOn, Surface, Backing, Edge, Text, TextDim, Accent, Inset, Good, Warn, Bad, Raised, Selected, Focus, Backdrop, Greyed, TextBright, TextMuted, EdgeSubtle, GridLine, Field,

        /// <summary>The code editor's colours, CodeBackground to CodeCurrentMatch in <see cref="UiCodeColours.InOrder"/>'s order.</summary>
        CodeBackground, CodeGutter, CodeBox, CodeInlay, CodeInlayPill, CodeCaretLine, CodeSelection, CodeSwatchRing,
        CodeIndentGuide, CodeStrayIndent, CodeOpenChevron, CodePlain, CodeKeyword, CodeType, CodeType2, CodeType3, CodeType4,
        CodeLibraryType, CodeOwnType, CodeNamespace, CodeFunction, CodeSystem, CodeFragment, CodeNumber, CodeString, CodeAttribute,
        CodeLibraryAttribute, CodeComment, CodeLibraryConstant, CodeVariable, CodeMember,
        CodeChannelR, CodeChannelG, CodeChannelB, CodeChannelA, CodeLoopIndex1, CodeLoopIndex2, CodeLoopIndex3, CodeErrorLine, CodeWarningLine,
        CodeUsage, CodeWriteUsage, CodeMatch, CodeCurrentMatch,

        /// <summary>The debug views' colours (<see cref="DebugPalette"/>), the same under every theme.</summary>
        DebugPanel, DebugPanelBorder, DebugTitle, DebugHeader, DebugText, DebugTextDim, DebugSelection, DebugWarning, DebugFpsGreen, DebugFpsYellow, DebugFpsOrange, DebugFpsRed, DebugControl, DebugControlText, DebugButtonFill, DebugButtonBorder, DebugContainerFill, DebugContainerBorder, DebugSelectedFill, DebugSelectedBorder, DebugHoveredFill, DebugHoveredBorder, DebugPin, DebugPinOutline, DebugPlayerHitbox, DebugBlockHitbox, DebugSpikeHitbox, DebugNoteReach, DebugHitboxFill,
        Category0,

        /// <summary>The surface tinted with each category, as <see cref="UiThemeRoles.CategoryTone"/> gives.</summary>
        CategoryTone0 = Category0 + Categories,
    }

    /// <summary>Category slots after <see cref="Slot.Category0"/>; a theme's categories wrap round to fit.</summary>
    public const int Categories = 10;

    /// <summary>Paints per theme, the motion row included: the stride of the GPU table.</summary>
    public const int Stride = (int)Slot.CategoryTone0 + Categories + 1;

    /// <summary>The theme's <paramref name="slot"/>, at <paramref name="alpha"/>.</summary>
    public static Color Role(Slot slot, float alpha = 1f) => new((float)slot, alpha, 0f, -1f);

    /// <summary>Category <paramref name="index"/> (wrapping) of the theme in force.</summary>
    public static Color Category(int index) => Role(Slot.Category0 + Wrap(index));

    /// <summary>The surface tinted with category <paramref name="index"/> (wrapping).</summary>
    public static Color CategoryTone(int index) => Role(Slot.CategoryTone0 + Wrap(index));

    private static int Wrap(int index) => ((index % Categories) + Categories) % Categories;

    /// <summary><paramref name="paint"/>, taking the hover, press and greyed-out looks of the node it draws on.</summary>
    public static Color Lit(Color paint) =>
        IsRole(paint) ? new Color(paint.R, paint.G, 1f, -1f) : paint.A < 0f ? paint : new Color(paint.R, paint.G, paint.B, -2f - paint.A);

    /// <summary>
    /// Shows <paramref name="entity"/> as the chosen one of its group, or not: its roles turn on the GPU
    /// (<see cref="Picked"/>), so nothing is repainted. Through <paramref name="buffer"/> inside a query.
    /// </summary>
    public static void Pick(Entity entity, bool on, CommandBuffer? buffer = null)
    {
        if (entity.IsNull || entity.Tags.Has<Picked>() == on)
            return;

        if (buffer is not null)
        {
            if (on)
                buffer.AddTag<Picked>(entity.Id);
            else
                buffer.RemoveTag<Picked>(entity.Id);
        }
        else if (on)
            entity.AddTag<Picked>();
        else
            entity.RemoveTag<Picked>();
    }

    /// <summary><paramref name="paint"/> at <paramref name="alpha"/> of its own alpha: a role or a plain colour, faded over whatever is under it.</summary>
    public static Color Faded(Color paint, float alpha) =>
        IsMix(paint) ? throw new ArgumentException("a mix of roles can't fade", nameof(paint))
        : IsRole(paint) ? new Color(paint.R, paint.G * alpha, paint.B, -1f)
        : IsPaint(paint) ? new Color(paint.R, paint.G, paint.B, -2f - (-2f - paint.A) * alpha)
        : new Color(paint, paint.A * alpha);

    public static bool IsRole(Color c) => c.A is > -1.5f and < -0.5f;

    public static bool IsPaint(Color c) => c.A < -0.5f;

    public static bool IsMix(Color c) => c.A < -3.5f;

    /// <summary>
    /// <paramref name="from"/> towards <paramref name="to"/> by <paramref name="t"/>: plain colours lerp here, two
    /// whole roles mix on the GPU. A role with plain colour, or a faded or lit one, can't mix.
    /// </summary>
    public static Color Mix(Color from, Color to, float t)
    {
        if (!IsPaint(from) && !IsPaint(to))
            return from.Lerp(to, t);
        if (from == to || t <= 0f)
            return from;
        if (t >= 1f)
            return to;
        if (!Whole(from) || !Whole(to))
            throw new ArgumentException("only plain colours or two whole roles mix");
        return new Color(from.R, to.R, Math.Clamp(t, 0f, 1f), -4f);
    }

    private static bool Whole(Color c) => IsRole(c) && c.G == 1f && c.B == 0f;

    /// <summary><paramref name="paint"/> as plain colour under <paramref name="theme"/>, at rest: for CPU-drawn paths the GPU table doesn't reach.</summary>
    public static Color Resolve(Color paint, UiThemeRoles theme)
    {
        if (!IsPaint(paint))
            return paint;
        if (IsMix(paint))
            return Rest(theme, (Slot)(int)MathF.Round(paint.R)).Lerp(Rest(theme, (Slot)(int)MathF.Round(paint.G)), paint.B);
        if (!IsRole(paint))
            return new Color(paint.R, paint.G, paint.B, -2f - paint.A);

        Color c = Rest(theme, (Slot)(int)MathF.Round(paint.R));
        c.A *= paint.G;
        return c;
    }

    /// <summary>The table's colours per slot: at rest, on a picked (or focused) node, and on a greyed-out one.</summary>
    public const int Columns = 3;

    /// <summary>
    /// Every built-in theme's table, <see cref="Stride"/> rows each of <see cref="Columns"/> colours. The last row of a
    /// theme is its motion: hover lift, greyed-out darkening, hover seconds, flash seconds.
    /// </summary>
    public static Vector4[] Table()
    {
        var rows = new Vector4[UiThemes.All.Count * Stride * Columns];
        for (int t = 0; t < UiThemes.All.Count; t++)
        {
            UiThemeRoles theme = UiThemes.All[t];
            int at = t * Stride * Columns;
            for (int s = 0; s < Stride - 1; s++)
            {
                rows[at + s * Columns] = V(Rest(theme, (Slot)s));
                rows[at + s * Columns + 1] = V(Picked(theme, (Slot)s));
                rows[at + s * Columns + 2] = V(Greyed(theme, (Slot)s));
            }

            rows[at + (Stride - 1) * Columns] = new Vector4(theme.HoverLift, theme.DisabledDarken, theme.HoverSeconds, theme.FlashSeconds);
        }

        return rows;
    }

    /// <summary>What a slot shows on a greyed-out node, unless it is lit (lit paints darken instead): a field goes grey.</summary>
    private static Color Greyed(UiThemeRoles t, Slot slot) => slot == Slot.Field ? t.Greyed : Rest(t, slot);

    /// <summary>What <paramref name="slot"/> shows under <paramref name="t"/> at rest.</summary>
    internal static Color Rest(UiThemeRoles t, Slot slot) => slot switch
    {
        Slot.PrimaryFill => t.Primary.Fill,
        Slot.PrimaryOn => t.Primary.On,
        Slot.SecondaryFill => t.Secondary.Fill,
        Slot.SecondaryOn => t.Secondary.On,
        Slot.QuietFill => t.Quiet.Fill,
        Slot.QuietOn => t.Quiet.On,
        Slot.DangerFill => t.Danger.Fill,
        Slot.DangerOn => t.Danger.On,
        Slot.ChosenFill => t.Chosen.Fill,
        Slot.ChosenOn => t.Chosen.On,
        Slot.Surface => t.Surface,
        Slot.Backing => t.Backing,
        Slot.Edge => t.Edge,
        Slot.Text => t.Text,
        Slot.TextDim => t.TextDim,
        Slot.Accent => t.Accent,
        Slot.Inset => t.Inset,
        Slot.Good => t.Good,
        Slot.Warn => t.Warn,
        Slot.Bad => t.Bad,
        Slot.Raised => t.Raised,
        Slot.Selected => t.Selected,
        Slot.Focus => t.Focus,
        Slot.Backdrop => t.Backdrop,
        Slot.Greyed => t.Greyed,
        Slot.TextBright => t.TextBright,
        Slot.TextMuted => t.TextMuted,
        Slot.EdgeSubtle => t.EdgeSubtle,
        Slot.GridLine => t.GridLine,
        Slot.Field => t.Field,
        >= Slot.CodeBackground and <= Slot.CodeCurrentMatch => t.Code.InOrder()[slot - Slot.CodeBackground],
        >= Slot.DebugPanel and <= Slot.DebugHitboxFill => DebugColours.InOrder[slot - Slot.DebugPanel],
        >= Slot.CategoryTone0 => t.CategoryTone(slot - Slot.CategoryTone0).Fill,
        _ => t.Category(slot - Slot.Category0),
    };

    /// <summary>What a slot shows on a picked node: an action turns chosen, a raised row selected, the rest stay.</summary>
    private static Color Picked(UiThemeRoles t, Slot slot) => slot switch
    {
        Slot.PrimaryFill or Slot.SecondaryFill or Slot.QuietFill => t.Chosen.Fill,
        Slot.PrimaryOn or Slot.SecondaryOn or Slot.QuietOn => t.Chosen.On,
        Slot.Raised => t.Selected,
        Slot.Field => t.FieldFocused,
        _ => Rest(t, slot),
    };

    private static Vector4 V(Color c) => new(c.R, c.G, c.B, c.A);
}
