using System.Linq;
using Xanadu.Core.Maths;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The tool's interface theme as <c>ui.ui2d_theme</c>'s rows: plain colours, in its <c>UiTheme*</c> order.</summary>
internal static class IdeTheme
{
    public static Vector4[] Rows()
    {
        UiThemeRoles theme = UiThemes.All[UiThemes.IndexOf(UiThemes.Tools)];
        Color Of(UiPaint.Slot slot) => UiPaint.Resolve(UiPaint.Role(slot), theme);
        Color button = Of(UiPaint.Slot.SecondaryFill), lit = Of(UiPaint.Slot.ChosenFill);
        Color[] rows =
        [
            Of(UiPaint.Slot.Surface), Of(UiPaint.Slot.Inset), button, button.Lerp(new Color(1f, 1f, 1f, 1f), theme.HoverLift),
            lit.Lerp(new Color(1f, 1f, 1f, 1f), theme.HoverLift), lit, Of(UiPaint.Slot.PrimaryFill), Of(UiPaint.Slot.Text),
            Of(UiPaint.Slot.TextDim), Of(UiPaint.Slot.ChosenOn), Of(UiPaint.Slot.Accent), Of(UiPaint.Slot.Edge),
            Of(UiPaint.Slot.Good), Of(UiPaint.Slot.Warn), Of(UiPaint.Slot.Bad), Of(UiPaint.Slot.Backing),
            Of(UiPaint.Slot.Backdrop), Of(UiPaint.Slot.EdgeSubtle), Of(UiPaint.Slot.Raised),
            Of(UiPaint.Slot.TextMuted), Of(UiPaint.Slot.TextBright), Of(UiPaint.Slot.Selected),
        ];
        return [.. rows.Select(c => new Vector4(c.R, c.G, c.B, c.A))];
    }
}
