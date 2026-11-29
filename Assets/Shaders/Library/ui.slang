// ui: what building a UI on the GPU takes (`import ui;`), kept apart from the drawing library (`xanadu`) so the two
// never fight over a name: import either or both. Boxes (Rect; rect), the mouse and keyboard (cursor., keyboard.,
// buttons., KeyCode; input), words in the UI's fonts (Glyph, glyphs.; glyphs) and a game's own units on its item (Screen; screen).
module ui;

__exported import ui.rect;
__exported import ui.input;
__exported import ui.glyphs;
__exported import ui.screen;
