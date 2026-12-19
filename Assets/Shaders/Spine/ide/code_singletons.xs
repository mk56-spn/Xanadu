module ide.code_singletons;
use ui.ui2d as ui;

/// The code panel: its views side by side over the status bar. The IDE's dock puts it in the code's slot.
public singleton CodePanel : ui.Column { ui.Grow(1.0); }
public singleton CodeViews : ui.Row { ui.Grow(1.0); }
/// The status bar under the code: the compile's words, then where the caret is.
public singleton StatusBar : ui.Row { }
public singleton StatusWords : ui.Label { ui.Grow(1.0); }
public singleton CaretPlace : ui.Label { }
