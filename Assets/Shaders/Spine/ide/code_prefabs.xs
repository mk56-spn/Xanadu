module ide.code_prefabs;
using ui.ui2d as ui;
using ui.theme;
using ide.code_components;

// Widgets of the code panel. They start hidden; ide.code_tabs shows the ones the host sends data for.

/// A code view: the tab strip above the code.
public prefab CodeView : ui.Column { ViewSlot; ui.Grow(1); ui.Hidden; }
/// A view's tab strip: the tabs with their close buttons, the note, and the SPLIT and CLOSE buttons.
public prefab CodeTabStrip : ui.Row { ViewSlot; ui.Box(float2(0, 32), 0); ui.Stack(ui.Horizontal, 2); ui.Border(ThemeEdge, ui.Bottom); ui.Hidden; }
public prefab CodeTab : ui.Button { ViewSlot; ui.Style(ThemeClear, ThemeText, 0); ui.Hidden; }
public prefab TabCloseButton : ui.Button { ViewSlot; ui.Style(ThemeClear, ThemeTextDim, 0); ui.buttonText("×"); ui.Hidden; }
public prefab TabStripNote : ui.Label { ViewSlot; ui.Box(float2(0, 0), 8); ui.Style(ThemeNone, ThemeTextDim, 0); ui.Grow(1); ui.Hidden; }
public prefab SplitButton : ui.Button { ViewSlot; ui.Style(ThemeClear, ThemeTextDim, 0); ui.buttonText("Split"); ui.Hidden; }
public prefab CloseButton : ui.Button { ViewSlot; ui.Style(ThemeClear, ThemeTextDim, 0); ui.buttonText("Close"); ui.Hidden; }
