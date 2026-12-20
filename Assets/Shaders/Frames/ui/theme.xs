module ui.theme;

// The colours widgets paint with, as data: a Style names them by these numbers, and the host's own theme replaces the
// defaults below (the tools send theirs, so a Spine panel looks like the rest of the window).

/// No colour of the theme's: what the widget was given stays.
public const uint ThemeOwn = 255u;
/// A panel's ground, an inset well, a control at rest, under the pointer, pressed, lit (picked, on), the primary action.
public const uint ThemeSurface = 0u, ThemeInset = 1u, ThemeButton = 2u, ThemeHover = 3u, ThemePressed = 4u, ThemeLit = 5u, ThemePrimary = 6u;
/// Words, dimmed words, words on a lit fill, an accent, an edge, good, a warning, bad.
public const uint ThemeText = 7u, ThemeTextDim = 8u, ThemeTextLit = 9u, ThemeAccent = 10u, ThemeEdge = 11u, ThemeGood = 12u, ThemeWarn = 13u, ThemeBad = 14u;
/// Under a panel, behind everything, a hairline, a popup's ground, muted words, bright words, a chosen row.
public const uint ThemeBacking = 15u, ThemeBackdrop = 16u, ThemeHairline = 17u, ThemeRaised = 18u, ThemeTextMuted = 19u, ThemeTextBright = 20u, ThemeChosen = 21u;
public const uint ThemeColours = 22u;

public singleton Theme {
    float4 colours[22] = {
        float4(0.085, 0.095, 0.135, 0.98), float4(0.065, 0.072, 0.105, 0.98), float4(0.13, 0.145, 0.20, 1.0),
        float4(0.18, 0.24, 0.36, 1.0), float4(0.26, 0.42, 0.72, 1.0), float4(0.24, 0.38, 0.66, 1.0),
        float4(0.22, 0.34, 0.58, 1.0), float4(0.86, 0.88, 0.95, 1.0), float4(0.55, 0.58, 0.66, 1.0),
        float4(1.0, 1.0, 1.0, 1.0), float4(1.0, 0.83, 0.42, 1.0), float4(0.28, 0.31, 0.40, 1.0),
        float4(0.45, 0.85, 0.55, 1.0), float4(1.0, 0.72, 0.3, 1.0), float4(1.0, 0.42, 0.42, 1.0),
        float4(0.0, 0.0, 0.0, 0.3), float4(0.05, 0.055, 0.08, 1.0), float4(0.18, 0.20, 0.27, 1.0),
        float4(0.115, 0.128, 0.175, 1.0), float4(0.45, 0.48, 0.56, 1.0), float4(0.96, 0.97, 1.0, 1.0),
        float4(0.18, 0.28, 0.48, 1.0)
    };
}

/// The host's colours, one a row in the order above; those it doesn't send keep their defaults.
inbox float4 uiTheme[24];

/// The theme is the host's, where it sent one.
public void takeTheme(inout Theme theme)
{
    for (uint i = 0u; i < min(uiTheme.count, ThemeColours); i++) theme.colours[i] = uiTheme[i];
}
