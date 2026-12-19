module ide.code_prefabs;
use ui.ui2d as ui;
use ide.code_components;

// The parts of the code's chrome. Each is hidden until what the host sends shows it (ide.code_tabs).

/// One view of the code: its strip of tabs over its text.
public prefab CodeColumn : ui.Column { ViewSlot; ui.Grow(1.0); ui.Hidden; }
/// A view's strip: its tabs, each with its cross, then the note on the shown text, SPLIT and CLOSE.
public prefab CodeStrip : ui.Row { ViewSlot; ui.Hidden; }
public prefab CodeTab : ui.Button { ViewSlot; ui.Hidden; }
public prefab TabCross : ui.Button { ViewSlot; ui.Hidden; }
public prefab StripNote : ui.Label { ViewSlot; ui.Grow(1.0); ui.Hidden; }
public prefab SplitButton : ui.Button { ViewSlot; ui.Hidden; }
public prefab CloseButton : ui.Button { ViewSlot; ui.Hidden; }
