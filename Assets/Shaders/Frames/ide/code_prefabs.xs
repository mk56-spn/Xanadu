module ide.code_prefabs;
use ui.ui2d as ui;
use ui.theme;
use ide.code_components;

// The parts of the code's chrome. Each is hidden until what the host sends shows it (ide.code_tabs).

/// One view of the code: its strip of tabs over its text.
public prefab CodeColumn : ui.Column { ViewSlot; ui.Grow(1.0); ui.Hidden; }
/// A view's strip: its tabs, each with its cross, then the note on the shown text, SPLIT and CLOSE.
public prefab CodeStrip : ui.Row { ViewSlot; ui.Box(float2(0.0, 32.0), 4.0); ui.Stack(ui.Across, 4.0); ui.Style(ThemeInset, ThemeText, 0.0); ui.Hidden; }
public prefab CodeTab : ui.Button { ViewSlot; ui.Hidden; }
public prefab TabCross : ui.Button { ViewSlot; ui.Hidden; }
public prefab StripNote : ui.Label { ViewSlot; ui.Box(float2(0.0, 0.0), 8.0); ui.Style(ThemeOwn, ThemeTextDim, 0.0); ui.Grow(1.0); ui.Hidden; }
public prefab SplitButton : ui.Button { ViewSlot; ui.Hidden; }
public prefab CloseButton : ui.Button { ViewSlot; ui.Hidden; }
