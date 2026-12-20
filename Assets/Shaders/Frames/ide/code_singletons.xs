module ide.code_singletons;
using ui.ui2d as ui;
using ui.theme;

/// The code panel: its views side by side over the status bar. The IDE's dock puts it in the code's slot.
public singleton CodePanel : ui.Column { ui.Grow(1); ui.Style(ThemeSurface, ThemeText, 0); }
public singleton CodeViews : ui.Row { ui.Grow(1); ui.Stack(ui.Across, 4); }
/// The status bar under the code: the compile's words, then where the caret is.
public singleton StatusBar : ui.Row { ui.Box(float2(0, 28), 8); ui.Style(ThemeInset, ThemeText, 0); }
/// Their colour is the compile's, not the theme's.
public singleton StatusWords : ui.Label { ui.Grow(1); ui.Style(ThemeOwn, ThemeOwn, 0); }
public singleton CaretPlace : ui.Label { ui.Style(ThemeOwn, ThemeTextDim, 0); }
