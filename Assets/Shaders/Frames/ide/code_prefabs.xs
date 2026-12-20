module ide.code_prefabs;
using ui.ui2d as ui;
using ui.theme;
using ide.code_components;

// The parts of the code's chrome. Each is hidden until what the host sends shows it (ide.code_tabs).

/// One view of the code: its strip of tabs over its text.
public prefab CodeColumn : ui.Column { ViewSlot; ui.Grow(1); ui.Hidden; }
/// A view's strip: its tabs, each with its cross, then the note on the shown text, SPLIT and CLOSE.
public prefab CodeStrip : ui.Row { ViewSlot; ui.Box(float2(0, 32), 4); ui.Stack(ui.Across, 4); ui.Style(ThemeInset, ThemeText, 0); ui.Hidden; }
public prefab CodeTab : ui.Button { ViewSlot; ui.Hidden; }
public prefab TabCross : ui.Button { ViewSlot; ui.Hidden; }
public prefab StripNote : ui.Label { ViewSlot; ui.Box(float2(0, 0), 8); ui.Style(ThemeOwn, ThemeTextDim, 0); ui.Grow(1); ui.Hidden; }
public prefab SplitButton : ui.Button { ViewSlot; ui.Hidden; }
public prefab CloseButton : ui.Button { ViewSlot; ui.Hidden; }
