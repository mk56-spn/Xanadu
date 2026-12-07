using System.Collections.Generic;
using Slot = Xanadu.Ui.Ecs.Ui.UiPaint.Slot;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>Which part of a theme a slot belongs to, for listing them in groups.</summary>
public enum UiThemeGroup { Interface, Code, Categories }

/// <summary>One colour of a theme a person can change: its slot, the group it is listed under and its name there.</summary>
public readonly record struct UiThemeSlot(Slot Slot, UiThemeGroup Group, string Name);

/// <summary>
/// The theme's colours a person can set one by one, over a preset: every slot of the interface, the code editor and
/// the categories. Derived slots (the category tones) and the debug views' fixed colours aren't here.
/// </summary>
public static class UiThemeSlots
{
    public static readonly IReadOnlyList<UiThemeSlot> All =
    [
        new(Slot.Backdrop, UiThemeGroup.Interface, "Backdrop"),
        new(Slot.Surface, UiThemeGroup.Interface, "Panel"),
        new(Slot.Raised, UiThemeGroup.Interface, "Raised row"),
        new(Slot.Inset, UiThemeGroup.Interface, "Inset well"),
        new(Slot.Selected, UiThemeGroup.Interface, "Selected row"),
        new(Slot.Backing, UiThemeGroup.Interface, "Backing"),
        new(Slot.Edge, UiThemeGroup.Interface, "Edge"),
        new(Slot.EdgeSubtle, UiThemeGroup.Interface, "Faint edge"),
        new(Slot.GridLine, UiThemeGroup.Interface, "Grid line"),
        new(Slot.Focus, UiThemeGroup.Interface, "Focus ring"),
        new(Slot.Text, UiThemeGroup.Interface, "Text"),
        new(Slot.TextBright, UiThemeGroup.Interface, "Bright text"),
        new(Slot.TextDim, UiThemeGroup.Interface, "Dim text"),
        new(Slot.TextMuted, UiThemeGroup.Interface, "Muted text"),
        new(Slot.Accent, UiThemeGroup.Interface, "Accent"),
        new(Slot.PrimaryFill, UiThemeGroup.Interface, "Main action"),
        new(Slot.PrimaryOn, UiThemeGroup.Interface, "Main action text"),
        new(Slot.SecondaryFill, UiThemeGroup.Interface, "Button"),
        new(Slot.SecondaryOn, UiThemeGroup.Interface, "Button text"),
        new(Slot.QuietOn, UiThemeGroup.Interface, "Quiet button text"),
        new(Slot.ChosenFill, UiThemeGroup.Interface, "Toggled on"),
        new(Slot.ChosenOn, UiThemeGroup.Interface, "Toggled on text"),
        new(Slot.DangerFill, UiThemeGroup.Interface, "Danger"),
        new(Slot.DangerOn, UiThemeGroup.Interface, "Danger text"),
        new(Slot.Field, UiThemeGroup.Interface, "Field"),
        new(Slot.Greyed, UiThemeGroup.Interface, "Greyed field"),
        new(Slot.Good, UiThemeGroup.Interface, "Good"),
        new(Slot.Warn, UiThemeGroup.Interface, "Warning"),
        new(Slot.Bad, UiThemeGroup.Interface, "Error"),

        new(Slot.CodeBackground, UiThemeGroup.Code, "Background"),
        new(Slot.CodeCaretLine, UiThemeGroup.Code, "Caret line"),
        new(Slot.CodeSelection, UiThemeGroup.Code, "Selection"),
        new(Slot.CodeGutter, UiThemeGroup.Code, "Line numbers"),
        new(Slot.CodeIndentGuide, UiThemeGroup.Code, "Indent guide"),
        new(Slot.CodeStrayIndent, UiThemeGroup.Code, "Stray indent"),
        new(Slot.CodeOpenChevron, UiThemeGroup.Code, "Fold chevron"),
        new(Slot.CodeBox, UiThemeGroup.Code, "Bracket box"),
        new(Slot.CodeSwatchRing, UiThemeGroup.Code, "Swatch ring"),
        new(Slot.CodeInlay, UiThemeGroup.Code, "Inlay hint"),
        new(Slot.CodeInlayPill, UiThemeGroup.Code, "Inlay hint pill"),
        new(Slot.CodePlain, UiThemeGroup.Code, "Plain"),
        new(Slot.CodeKeyword, UiThemeGroup.Code, "Keyword"),
        new(Slot.CodeType, UiThemeGroup.Code, "Type"),
        new(Slot.CodeType2, UiThemeGroup.Code, "Type, 2 wide"),
        new(Slot.CodeType3, UiThemeGroup.Code, "Type, 3 wide"),
        new(Slot.CodeType4, UiThemeGroup.Code, "Type, 4 wide"),
        new(Slot.CodeLibraryType, UiThemeGroup.Code, "Library type"),
        new(Slot.CodeOwnType, UiThemeGroup.Code, "Own type"),
        new(Slot.CodeNamespace, UiThemeGroup.Code, "Namespace"),
        new(Slot.CodeFunction, UiThemeGroup.Code, "Function"),
        new(Slot.CodeSystem, UiThemeGroup.Code, "System"),
        new(Slot.CodeFragment, UiThemeGroup.Code, "Fragment"),
        new(Slot.CodeMember, UiThemeGroup.Code, "Member"),
        new(Slot.CodeVariable, UiThemeGroup.Code, "Variable"),
        new(Slot.CodeLibraryConstant, UiThemeGroup.Code, "Library constant"),
        new(Slot.CodeNumber, UiThemeGroup.Code, "Number"),
        new(Slot.CodeString, UiThemeGroup.Code, "String"),
        new(Slot.CodeAttribute, UiThemeGroup.Code, "Attribute"),
        new(Slot.CodeLibraryAttribute, UiThemeGroup.Code, "Library attribute"),
        new(Slot.CodeComment, UiThemeGroup.Code, "Comment"),
        new(Slot.CodeChannelR, UiThemeGroup.Code, "Swizzle r"),
        new(Slot.CodeChannelG, UiThemeGroup.Code, "Swizzle g"),
        new(Slot.CodeChannelB, UiThemeGroup.Code, "Swizzle b"),
        new(Slot.CodeChannelA, UiThemeGroup.Code, "Swizzle a"),
        new(Slot.CodeLoopIndex1, UiThemeGroup.Code, "Loop index"),
        new(Slot.CodeLoopIndex2, UiThemeGroup.Code, "Loop index, nested"),
        new(Slot.CodeLoopIndex3, UiThemeGroup.Code, "Loop index, nested twice"),
        new(Slot.CodeErrorLine, UiThemeGroup.Code, "Error line"),
        new(Slot.CodeWarningLine, UiThemeGroup.Code, "Warning line"),
        new(Slot.CodeUsage, UiThemeGroup.Code, "Usage at caret"),
        new(Slot.CodeWriteUsage, UiThemeGroup.Code, "Usage at caret, written"),
        new(Slot.CodeMatch, UiThemeGroup.Code, "Find match"),
        new(Slot.CodeCurrentMatch, UiThemeGroup.Code, "Find match, selected"),

        .. Categories(),
    ];

    private static IEnumerable<UiThemeSlot> Categories()
    {
        for (int i = 0; i < UiPaint.Categories; i++)
            yield return new(Slot.Category0 + i, UiThemeGroup.Categories, $"Category {i + 1}");
    }

    /// <summary>The settable slot named <paramref name="name"/> (its <see cref="Slot"/> name), if there is one.</summary>
    public static bool TryParse(string name, out Slot slot)
    {
        foreach (UiThemeSlot each in All)
        {
            if (each.Slot.ToString() == name)
            {
                slot = each.Slot;
                return true;
            }
        }

        slot = default;
        return false;
    }

    /// <summary>What <paramref name="slot"/> shows under <paramref name="theme"/> at rest.</summary>
    public static Color Get(UiThemeRoles theme, Slot slot) => UiPaint.Rest(theme, slot);

    /// <summary><paramref name="theme"/> with <paramref name="slot"/> set to <paramref name="colour"/>.</summary>
    public static UiThemeRoles With(UiThemeRoles theme, Slot slot, Color colour) => slot switch
    {
        Slot.PrimaryFill => theme with { Primary = theme.Primary with { Fill = colour } },
        Slot.PrimaryOn => theme with { Primary = theme.Primary with { On = colour } },
        Slot.SecondaryFill => theme with { Secondary = theme.Secondary with { Fill = colour } },
        Slot.SecondaryOn => theme with { Secondary = theme.Secondary with { On = colour } },
        Slot.QuietFill => theme with { Quiet = theme.Quiet with { Fill = colour } },
        Slot.QuietOn => theme with { Quiet = theme.Quiet with { On = colour } },
        Slot.DangerFill => theme with { Danger = theme.Danger with { Fill = colour } },
        Slot.DangerOn => theme with { Danger = theme.Danger with { On = colour } },
        Slot.ChosenFill => theme with { Chosen = theme.Chosen with { Fill = colour } },
        Slot.ChosenOn => theme with { Chosen = theme.Chosen with { On = colour } },
        Slot.Surface => theme with { Surface = colour },
        Slot.Backing => theme with { Backing = colour },
        Slot.Edge => theme with { Edge = colour },
        Slot.Text => theme with { Text = colour },
        Slot.TextDim => theme with { TextDim = colour },
        Slot.Accent => theme with { Accent = colour },
        Slot.Inset => theme with { Inset = colour },
        Slot.Good => theme with { Good = colour },
        Slot.Warn => theme with { Warn = colour },
        Slot.Bad => theme with { Bad = colour },
        Slot.Raised => theme with { Raised = colour },
        Slot.Selected => theme with { Selected = colour },
        Slot.Focus => theme with { Focus = colour },
        Slot.Backdrop => theme with { Backdrop = colour },
        Slot.Greyed => theme with { Greyed = colour },
        Slot.TextBright => theme with { TextBright = colour },
        Slot.TextMuted => theme with { TextMuted = colour },
        Slot.EdgeSubtle => theme with { EdgeSubtle = colour },
        Slot.GridLine => theme with { GridLine = colour },
        Slot.Field => theme with { Field = colour },
        >= Slot.CodeBackground and <= Slot.CodeCurrentMatch => theme with { Code = WithCode(theme.Code, slot, colour) },
        >= Slot.Category0 and < Slot.CategoryTone0 => theme with { Categories = WithCategory(theme.Categories, slot - Slot.Category0, colour) },
        _ => throw new ArgumentException($"{slot} can't be set on its own", nameof(slot)),
    };

    private static Color[] WithCategory(Color[] categories, int index, Color colour)
    {
        // A theme's categories wrap round to fill the table's; setting one past its end widens the list to the table's.
        var widened = new Color[Math.Max(categories.Length, UiPaint.Categories)];
        for (int i = 0; i < widened.Length; i++)
            widened[i] = categories[i % categories.Length];
        widened[index] = colour;
        return widened;
    }

    private static UiCodeColours WithCode(UiCodeColours code, Slot slot, Color colour) => slot switch
    {
        Slot.CodeBackground => code with { Background = colour },
        Slot.CodeGutter => code with { Gutter = colour },
        Slot.CodeBox => code with { Box = colour },
        Slot.CodeInlay => code with { Inlay = colour },
        Slot.CodeInlayPill => code with { InlayPill = colour },
        Slot.CodeCaretLine => code with { CaretLine = colour },
        Slot.CodeSelection => code with { Selection = colour },
        Slot.CodeSwatchRing => code with { SwatchRing = colour },
        Slot.CodeIndentGuide => code with { IndentGuide = colour },
        Slot.CodeStrayIndent => code with { StrayIndent = colour },
        Slot.CodeOpenChevron => code with { OpenChevron = colour },
        Slot.CodePlain => code with { Plain = colour },
        Slot.CodeKeyword => code with { Keyword = colour },
        Slot.CodeType => code with { Type = colour },
        Slot.CodeType2 => code with { Type2 = colour },
        Slot.CodeType3 => code with { Type3 = colour },
        Slot.CodeType4 => code with { Type4 = colour },
        Slot.CodeLibraryType => code with { LibraryType = colour },
        Slot.CodeOwnType => code with { OwnType = colour },
        Slot.CodeNamespace => code with { Namespace = colour },
        Slot.CodeFunction => code with { Function = colour },
        Slot.CodeSystem => code with { System = colour },
        Slot.CodeFragment => code with { Fragment = colour },
        Slot.CodeNumber => code with { Number = colour },
        Slot.CodeString => code with { String = colour },
        Slot.CodeAttribute => code with { Attribute = colour },
        Slot.CodeLibraryAttribute => code with { LibraryAttribute = colour },
        Slot.CodeComment => code with { Comment = colour },
        Slot.CodeLibraryConstant => code with { LibraryConstant = colour },
        Slot.CodeVariable => code with { Variable = colour },
        Slot.CodeMember => code with { Member = colour },
        Slot.CodeChannelR => code with { ChannelR = colour },
        Slot.CodeChannelG => code with { ChannelG = colour },
        Slot.CodeChannelB => code with { ChannelB = colour },
        Slot.CodeChannelA => code with { ChannelA = colour },
        Slot.CodeLoopIndex1 => code with { LoopIndex1 = colour },
        Slot.CodeLoopIndex2 => code with { LoopIndex2 = colour },
        Slot.CodeLoopIndex3 => code with { LoopIndex3 = colour },
        Slot.CodeErrorLine => code with { ErrorLine = colour },
        Slot.CodeWarningLine => code with { WarningLine = colour },
        Slot.CodeUsage => code with { Usage = colour },
        Slot.CodeWriteUsage => code with { WriteUsage = colour },
        Slot.CodeMatch => code with { Match = colour },
        _ => code with { CurrentMatch = colour },
    };
}
