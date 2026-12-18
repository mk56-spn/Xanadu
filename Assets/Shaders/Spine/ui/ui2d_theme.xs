module ui.ui2d_theme;

// A ui2d world's colours as data: the host sends its theme in the `uiTheme` inbox, one colour a row in the UiTheme*
// order, and widgets paint from `uiColour(slot)` rather than colours of their own. A world whose host sends none (or
// fewer rows) keeps the defaults below for the rest, so a demo stack looks the same with no host behind it. The tools'
// host fills it from its interface theme (Xanadu.Ui's UiThemes.Tools, as restyled by LOOK), so the IDE's Spine panels
// follow the CPU UI's look.

/// The theme's colours, one row each: a panel's ground, an inset well (a track, a submenu), a button or item at rest,
/// hovered, pressed, lit (chosen, toggled on, highlighted), the primary action (a menu open), text, dimmed text, text
/// on a lit fill, an accent, an edge, good, warning and bad, and the backing under a panel.
public const uint UiThemeSurface = 0u, UiThemeInset = 1u, UiThemeButton = 2u, UiThemeHover = 3u, UiThemePressed = 4u,
    UiThemeLit = 5u, UiThemePrimary = 6u, UiThemeText = 7u, UiThemeTextDim = 8u, UiThemeTextLit = 9u,
    UiThemeAccent = 10u, UiThemeEdge = 11u, UiThemeGood = 12u, UiThemeWarn = 13u, UiThemeBad = 14u,
    UiThemeBacking = 15u;
public const uint UiThemeSlots = 16u;

/// The host's theme: row k is slot k's colour (straight RGBA).
inbox float4 uiTheme[16];

/// This frame's colours: the host's where it sent them, the defaults past them.
pool Buffer uiThemeNow[1] { type: float4, rows: 16 };

/// The colour the theme gives `slot` (one of UiTheme*) this frame.
public float4 uiColour(uint slot)
{
    return uiThemeNow[min(slot, UiThemeSlots - 1u)];
}

float4 uiThemeDefault(uint slot)
{
    float4 colours[16] = {
        float4(0.085, 0.095, 0.135, 0.98), float4(0.075, 0.085, 0.125, 0.98), float4(0.13, 0.145, 0.20, 1.0),
        float4(0.18, 0.24, 0.36, 1.0), float4(0.26, 0.42, 0.72, 1.0), float4(0.24, 0.38, 0.66, 1.0),
        float4(0.22, 0.34, 0.58, 1.0), float4(0.86, 0.88, 0.95, 1.0), float4(0.45, 0.47, 0.55, 1.0),
        float4(1.0, 1.0, 1.0, 1.0), float4(1.0, 0.83, 0.42, 1.0), float4(0.25, 0.28, 0.36, 1.0),
        float4(0.45, 0.85, 0.55, 1.0), float4(1.0, 0.72, 0.3, 1.0), float4(1.0, 0.42, 0.42, 1.0),
        float4(0.0, 0.0, 0.0, 0.3) };
    return colours[min(slot, UiThemeSlots - 1u)];
}

/// Before any widget paints: the host's colours, or the defaults where it sent none.
public system ui2d_theme_take
    each slot < UiThemeSlots
{
    uiThemeNow[slot] = slot < uiTheme.count ? uiTheme[slot] : uiThemeDefault(slot);
}
