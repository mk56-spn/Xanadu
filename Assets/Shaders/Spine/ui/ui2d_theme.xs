module ui.ui2d_theme;

// A ui2d world's colours as data: the host sends its theme in the `uiTheme` inbox, one colour a row in the UiTheme*
// order, and widgets paint from `uiColour(slot)` rather than colours of their own. A world whose host sends none (or
// fewer rows) keeps the defaults below for the rest, so a demo stack looks the same with no host behind it. The tools'
// host fills it from its interface theme (Xanadu.Ui's UiThemes.Tools, as restyled by LOOK), so the IDE's Spine panels
// follow the CPU UI's look.

/// The theme's colours, one row each: a panel's ground, an inset well (a track, a submenu), a button or item at rest,
/// hovered, pressed, lit (chosen, toggled on, highlighted), the primary action (a menu open), text, dimmed text, text
/// on a lit fill, an accent, an edge, good, warning and bad, the backing under a panel, the window backdrop, a subtle
/// hairline edge, a raised surface (popups, cards), muted text, bright text, and a selected row fill.
public const uint UiThemeSurface = 0u, UiThemeInset = 1u, UiThemeButton = 2u, UiThemeHover = 3u, UiThemePressed = 4u,
    UiThemeLit = 5u, UiThemePrimary = 6u, UiThemeText = 7u, UiThemeTextDim = 8u, UiThemeTextLit = 9u,
    UiThemeAccent = 10u, UiThemeEdge = 11u, UiThemeGood = 12u, UiThemeWarn = 13u, UiThemeBad = 14u,
    UiThemeBacking = 15u, UiThemeBackdrop = 16u, UiThemeEdgeSubtle = 17u, UiThemeRaised = 18u,
    UiThemeTextMuted = 19u, UiThemeTextBright = 20u, UiThemeSelected = 21u;
public const uint UiThemeSlots = 22u;

// The look's sizes, as data beside its colours, so every panel's buttons, tabs, rows and words come out the same. In
// stage pixels (1920x1080), the type matching the CPU UI's (Core/Theme/UiType: Small 14, Caption 12, Body 16).

/// The type: a control's or a row's words (buttons, tabs, menu items, tree rows, section headings); a readout's, a
/// note's or a hint's; a card's names.
public const float UiEmLabel = 14.0, UiEmCaption = 12.0, UiEmTitle = 16.0;
/// A control (a button, a menu item, a toggle): its height, the room each side of its words, its corners.
public const float UiControlHeight = 24.0, UiControlPad = 8.0, UiControlRadius = 4.0;
/// Between controls in a row, between groups of them, and a panel's padding.
public const float UiControlGap = 4.0, UiGroupGap = 10.0, UiPanelPad = 8.0;
/// A tree's or a list's row.
public const float UiRowHeight = 24.0;

/// The host's theme: row k is slot k's colour (straight RGBA).
inbox float4 uiTheme[24];

/// This frame's colours: the host's where it sent them, the defaults past them.
pool Buffer uiThemeNow[1] { type: float4, rows: 24 };

/// The colour the theme gives `slot` (one of UiTheme*) this frame.
public float4 uiColour(uint slot)
{
    return uiThemeNow[min(slot, UiThemeSlots - 1u)];
}

float4 uiThemeDefault(uint slot)
{
    float4 colours[22] = {
        float4(0.085, 0.095, 0.135, 0.98), float4(0.065, 0.072, 0.105, 0.98), float4(0.13, 0.145, 0.20, 1.0),
        float4(0.18, 0.24, 0.36, 1.0), float4(0.26, 0.42, 0.72, 1.0), float4(0.24, 0.38, 0.66, 1.0),
        float4(0.22, 0.34, 0.58, 1.0), float4(0.86, 0.88, 0.95, 1.0), float4(0.55, 0.58, 0.66, 1.0),
        float4(1.0, 1.0, 1.0, 1.0), float4(1.0, 0.83, 0.42, 1.0), float4(0.28, 0.31, 0.40, 1.0),
        float4(0.45, 0.85, 0.55, 1.0), float4(1.0, 0.72, 0.3, 1.0), float4(1.0, 0.42, 0.42, 1.0),
        float4(0.0, 0.0, 0.0, 0.3), float4(0.05, 0.055, 0.08, 1.0), float4(0.18, 0.20, 0.27, 1.0),
        float4(0.115, 0.128, 0.175, 1.0), float4(0.45, 0.48, 0.56, 1.0), float4(0.96, 0.97, 1.0, 1.0),
        float4(0.18, 0.28, 0.48, 1.0) };
    return colours[min(slot, UiThemeSlots - 1u)];
}

/// A control's fill by its state, the same everywhere: pressed, hovered, lit (chosen, on, in front), at rest; one that
/// can't act now is flat (its rest colour, half seen) whatever the pointer does.
public float4 uiControlColour(bool pressed, bool hovered, bool lit, bool can)
{
    if (!can) return uiColour(UiThemeButton) * float4(1.0, 1.0, 1.0, 0.35);
    if (pressed) return uiColour(UiThemePressed);
    if (lit) return uiColour(hovered ? UiThemePressed : UiThemeLit);
    if (hovered) return uiColour(UiThemeHover);
    return uiColour(UiThemeButton);
}

/// A quiet control's fill (toolbar toggles, menu items, flat action chips): clear at rest so rows don't turn into walls
/// of filled boxes, subtly lit on hover, and filled when toggled on or pressed.
public float4 uiQuietColour(bool pressed, bool hovered, bool lit, bool can)
{
    if (!can) return float4(0.0, 0.0, 0.0, 0.0);
    if (pressed) return uiColour(UiThemePressed);
    if (lit) return uiColour(hovered ? UiThemePressed : UiThemeLit);
    if (hovered) return float4(uiColour(UiThemeHover).rgb, 0.75);
    return float4(0.0, 0.0, 0.0, 0.0);
}

/// A control's words by its state: on a lit fill, at rest, or dimmed when it can't act.
public float4 uiControlTextColour(bool lit, bool can)
{
    if (!can) return uiColour(UiThemeTextMuted);
    return uiColour(lit ? UiThemeTextLit : UiThemeText);
}

/// Before any widget paints: the host's colours, or the defaults where it sent none.
public system ui2d_theme_take
    each slot < UiThemeSlots
{
    uiThemeNow[slot] = slot < uiTheme.count ? uiTheme[slot] : uiThemeDefault(slot);
}
