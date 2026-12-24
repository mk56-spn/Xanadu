module ui.theme;

// The UI's colours. Style refers to them by these indices. The host can replace the defaults below through `uiTheme`; the
// tools do, so that Spine panels match the rest of the window.

/// Use no theme colour: the widget keeps the colour set on it.
public const uint ThemeNone = 255;
/// No background: a control with it shows one only while it is hovered or pressed.
public const uint ThemeClear = 254;
/// Backgrounds: a panel, an inset area, a control, a hovered control, a pressed control, a selected control, the primary action.
public const uint ThemeSurface = 0, ThemeInset = 1, ThemeButton = 2, ThemeHover = 3, ThemePressed = 4, ThemeSelected = 5, ThemePrimary = 6;
/// Text, dim text, text on a selected control, accent, edges, good, warning, bad.
public const uint ThemeText = 7, ThemeTextDim = 8, ThemeTextSelected = 9, ThemeAccent = 10, ThemeEdge = 11, ThemeGood = 12, ThemeWarn = 13, ThemeBad = 14;
/// Behind a panel, behind the whole window, thin lines, popup background, muted text, bright text, selected row.
public const uint ThemeBacking = 15, ThemeBackdrop = 16, ThemeHairline = 17, ThemeRaised = 18, ThemeTextMuted = 19, ThemeTextBright = 20, ThemeSelectedRow = 21;
public const uint ThemeColours = 22;

/// The colours a world has until something sets them.
public static const float4 DefaultColours[22] = {
    float4(0.085, 0.095, 0.135, 0.98), float4(0.065, 0.072, 0.105, 0.98), float4(0.13, 0.145, 0.20, 1),
    float4(0.18, 0.24, 0.36, 1), float4(0.26, 0.42, 0.72, 1), float4(0.24, 0.38, 0.66, 1),
    float4(0.22, 0.34, 0.58, 1), float4(0.86, 0.88, 0.95, 1), float4(0.55, 0.58, 0.66, 1),
    float4(1, 1, 1, 1), float4(1, 0.83, 0.42, 1), float4(0.28, 0.31, 0.40, 1),
    float4(0.45, 0.85, 0.55, 1), float4(1, 0.72, 0.3, 1), float4(1, 0.42, 0.42, 1),
    float4(0, 0, 0, 0.3), float4(0.05, 0.055, 0.08, 1), float4(0.18, 0.20, 0.27, 1),
    float4(0.115, 0.128, 0.175, 1), float4(0.45, 0.48, 0.56, 1), float4(0.96, 0.97, 1, 1),
    float4(0.18, 0.28, 0.48, 1)
};

public singleton Theme { float4 colours[22] = DefaultColours; }

/// The host's colours in the order above. Colours it doesn't send keep their defaults.
inbox float4 uiTheme[24];

/// Copies the colours the host sent into the theme.
public void updateTheme()
{
    for (uint i = 0; i < min(uiTheme.count, ThemeColours); i++) Theme.colours[i] = uiTheme[i];
}
