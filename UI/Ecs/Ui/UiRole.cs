namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// The theme's roles as paints (<see cref="UiPaint.Role"/>), for any colour field: the GPU resolves each against the
/// theme in force where it is drawn. Plain colours are for data (swatches, judgement colours, level paint), never
/// for chrome. <see cref="UiCodeRole"/> has the code editor's.
/// </summary>
public static class UiRole
{
    public static readonly Color Primary = UiPaint.Role(UiPaint.Slot.PrimaryFill);
    public static readonly Color OnPrimary = UiPaint.Role(UiPaint.Slot.PrimaryOn);
    public static readonly Color Secondary = UiPaint.Role(UiPaint.Slot.SecondaryFill);
    public static readonly Color OnSecondary = UiPaint.Role(UiPaint.Slot.SecondaryOn);
    public static readonly Color Chosen = UiPaint.Role(UiPaint.Slot.ChosenFill);
    public static readonly Color OnChosen = UiPaint.Role(UiPaint.Slot.ChosenOn);
    public static readonly Color Danger = UiPaint.Role(UiPaint.Slot.DangerFill);
    public static readonly Color Surface = UiPaint.Role(UiPaint.Slot.Surface);
    public static readonly Color Raised = UiPaint.Role(UiPaint.Slot.Raised);
    public static readonly Color Selected = UiPaint.Role(UiPaint.Slot.Selected);
    public static readonly Color Backing = UiPaint.Role(UiPaint.Slot.Backing);
    public static readonly Color Backdrop = UiPaint.Role(UiPaint.Slot.Backdrop);
    public static readonly Color Inset = UiPaint.Role(UiPaint.Slot.Inset);
    public static readonly Color Greyed = UiPaint.Role(UiPaint.Slot.Greyed);
    public static readonly Color Field = UiPaint.Role(UiPaint.Slot.Field);
    public static readonly Color Edge = UiPaint.Role(UiPaint.Slot.Edge);
    public static readonly Color EdgeSubtle = UiPaint.Role(UiPaint.Slot.EdgeSubtle);
    public static readonly Color GridLine = UiPaint.Role(UiPaint.Slot.GridLine);
    public static readonly Color Focus = UiPaint.Role(UiPaint.Slot.Focus);
    public static readonly Color Text = UiPaint.Role(UiPaint.Slot.Text);
    public static readonly Color TextDim = UiPaint.Role(UiPaint.Slot.TextDim);
    public static readonly Color TextMuted = UiPaint.Role(UiPaint.Slot.TextMuted);
    public static readonly Color TextBright = UiPaint.Role(UiPaint.Slot.TextBright);
    public static readonly Color Accent = UiPaint.Role(UiPaint.Slot.Accent);
    public static readonly Color Good = UiPaint.Role(UiPaint.Slot.Good);
    public static readonly Color Warn = UiPaint.Role(UiPaint.Slot.Warn);
    public static readonly Color Bad = UiPaint.Role(UiPaint.Slot.Bad);
}

/// <summary>The theme's code editor colours (<see cref="UiCodeColours"/>) as paints.</summary>
public static class UiCodeRole
{
    public static readonly Color Background = UiPaint.Role(UiPaint.Slot.CodeBackground);
    public static readonly Color Gutter = UiPaint.Role(UiPaint.Slot.CodeGutter);
    public static readonly Color Box = UiPaint.Role(UiPaint.Slot.CodeBox);
    public static readonly Color Inlay = UiPaint.Role(UiPaint.Slot.CodeInlay);
    public static readonly Color InlayPill = UiPaint.Role(UiPaint.Slot.CodeInlayPill);
    public static readonly Color CaretLine = UiPaint.Role(UiPaint.Slot.CodeCaretLine);
    public static readonly Color Selection = UiPaint.Role(UiPaint.Slot.CodeSelection);
    public static readonly Color SwatchRing = UiPaint.Role(UiPaint.Slot.CodeSwatchRing);
    public static readonly Color IndentGuide = UiPaint.Role(UiPaint.Slot.CodeIndentGuide);
    public static readonly Color StrayIndent = UiPaint.Role(UiPaint.Slot.CodeStrayIndent);
    public static readonly Color OpenChevron = UiPaint.Role(UiPaint.Slot.CodeOpenChevron);
    public static readonly Color Plain = UiPaint.Role(UiPaint.Slot.CodePlain);
    public static readonly Color Keyword = UiPaint.Role(UiPaint.Slot.CodeKeyword);
    public static readonly Color Type = UiPaint.Role(UiPaint.Slot.CodeType);
    public static readonly Color Type2 = UiPaint.Role(UiPaint.Slot.CodeType2);
    public static readonly Color Type3 = UiPaint.Role(UiPaint.Slot.CodeType3);
    public static readonly Color Type4 = UiPaint.Role(UiPaint.Slot.CodeType4);
    public static readonly Color LibraryType = UiPaint.Role(UiPaint.Slot.CodeLibraryType);
    public static readonly Color OwnType = UiPaint.Role(UiPaint.Slot.CodeOwnType);
    public static readonly Color Namespace = UiPaint.Role(UiPaint.Slot.CodeNamespace);
    public static readonly Color Function = UiPaint.Role(UiPaint.Slot.CodeFunction);
    public static readonly Color System = UiPaint.Role(UiPaint.Slot.CodeSystem);
    public static readonly Color Fragment = UiPaint.Role(UiPaint.Slot.CodeFragment);
    public static readonly Color Number = UiPaint.Role(UiPaint.Slot.CodeNumber);
    public static readonly Color String = UiPaint.Role(UiPaint.Slot.CodeString);
    public static readonly Color Attribute = UiPaint.Role(UiPaint.Slot.CodeAttribute);
    public static readonly Color LibraryAttribute = UiPaint.Role(UiPaint.Slot.CodeLibraryAttribute);
    public static readonly Color Comment = UiPaint.Role(UiPaint.Slot.CodeComment);
    public static readonly Color LibraryConstant = UiPaint.Role(UiPaint.Slot.CodeLibraryConstant);
    public static readonly Color Variable = UiPaint.Role(UiPaint.Slot.CodeVariable);
    public static readonly Color Member = UiPaint.Role(UiPaint.Slot.CodeMember);
    public static readonly Color ChannelR = UiPaint.Role(UiPaint.Slot.CodeChannelR);
    public static readonly Color ChannelG = UiPaint.Role(UiPaint.Slot.CodeChannelG);
    public static readonly Color ChannelB = UiPaint.Role(UiPaint.Slot.CodeChannelB);
    public static readonly Color ChannelA = UiPaint.Role(UiPaint.Slot.CodeChannelA);
    public static readonly Color LoopIndex1 = UiPaint.Role(UiPaint.Slot.CodeLoopIndex1);
    public static readonly Color LoopIndex2 = UiPaint.Role(UiPaint.Slot.CodeLoopIndex2);
    public static readonly Color LoopIndex3 = UiPaint.Role(UiPaint.Slot.CodeLoopIndex3);
    public static readonly Color ErrorLine = UiPaint.Role(UiPaint.Slot.CodeErrorLine);
    public static readonly Color WarningLine = UiPaint.Role(UiPaint.Slot.CodeWarningLine);
    public static readonly Color Usage = UiPaint.Role(UiPaint.Slot.CodeUsage);
    public static readonly Color WriteUsage = UiPaint.Role(UiPaint.Slot.CodeWriteUsage);
    public static readonly Color Match = UiPaint.Role(UiPaint.Slot.CodeMatch);
    public static readonly Color CurrentMatch = UiPaint.Role(UiPaint.Slot.CodeCurrentMatch);
}
