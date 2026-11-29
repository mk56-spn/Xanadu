// ui: what building a UI on the GPU takes (`import ui;`), kept apart from the drawing library (`xanadu`) so the two
// never fight over a name: import either or both. Boxes (Rect; rect), the mouse and keyboard (cursor., keyboard.,
// buttons., KeyCode; input) and words in the UI's fonts (Glyph, glyphs.; glyphs).
module ui;

__exported import ui.rect;
__exported import ui.input;
__exported import ui.glyphs;
