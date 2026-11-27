namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// The theme's roles as paints (<see cref="UiPaint.Role"/>), for any colour field: the GPU resolves each against the
/// theme in force where it is drawn. Plain colours are for data (swatches, judgement colours, level paint), never
/// for chrome.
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
    public static readonly Color Edge = UiPaint.Role(UiPaint.Slot.Edge);
    public static readonly Color Focus = UiPaint.Role(UiPaint.Slot.Focus);
    public static readonly Color Text = UiPaint.Role(UiPaint.Slot.Text);
    public static readonly Color TextDim = UiPaint.Role(UiPaint.Slot.TextDim);
    public static readonly Color Accent = UiPaint.Role(UiPaint.Slot.Accent);
    public static readonly Color Good = UiPaint.Role(UiPaint.Slot.Good);
    public static readonly Color Warn = UiPaint.Role(UiPaint.Slot.Warn);
    public static readonly Color Bad = UiPaint.Role(UiPaint.Slot.Bad);
}
