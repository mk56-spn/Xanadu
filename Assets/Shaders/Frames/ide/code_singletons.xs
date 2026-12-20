module ide.code_singletons;
using ui.ui2d as ui;
using ui.theme;

/// The code panel: the code views side by side, above the status bar.
public singleton CodePanel : ui.Column { ui.Grow(1); ui.Style(ThemeSurface, ThemeText, 0); }
public singleton CodeViews : ui.Row { ui.Grow(1); ui.Stack(ui.Horizontal, 4); }
/// The status bar: the compile status, and the caret's line and column.
public singleton StatusBar : ui.Row { ui.Box(float2(0, 28), 8); ui.Style(ThemeInset, ThemeText, 0); }
/// The compile status. The host sends its colour, so it doesn't use a theme colour.
public singleton StatusText : ui.Label { ui.Grow(1); ui.Style(ThemeNone, ThemeNone, 0); }
public singleton CaretPosition : ui.Label { ui.Style(ThemeNone, ThemeTextDim, 0); }
