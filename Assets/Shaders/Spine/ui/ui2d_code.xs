module ui.ui2d_code;

// A view of code on ui2d: one node a view, its whole picture one look over cells, so a screen of text is one draw. The
// app places a node wearing `CodeView` (`which` selects its part of the pools), fills a window of the text's rows into
// `codeRows` / `codeCells` and describes the window in `codeHeads`. A row is a line of the text or a note under one; a cell
// is a character in its colour on its fill, so what the text is and how it is coloured stays the app's, and how it is
// scrolled, hit, dragged over and drawn is decided here:
// the wheel (Shift sideways), the ruler down the right edge (pressed or dragged, the text goes there), a drag past the top or bottom scrolling
// on, the headers of the blocks the top row sits in pinned over it, and the caret's blink. Presses, drags, folds and
// zooms are written to `codeEvents` for the app, numbered; where each view stands is `codeStates`. This module is what
// the app fills and reads; `ui.ui2d_code_view` holds the systems, and comes after the app's module in the plan's `use`s so
// a frame's window is in before it is scrolled and drawn.

public const uint CodeViews = 2u;
public const uint CodeMostRows = 272u;      // a window's rows, the pinned headers' after them
public const uint CodeMostCells = 24576u;   // a window's cells
public const uint CodeMostBands = 32u;
public const uint CodeMostCarets = 32u;
public const uint CodeMostMarks = 256u;
public const uint CodeMostEvents = 32u;

/// CodeRow.flags: a note under a line; its block folds, is folded.
public const uint CodeRowNote = 1u, CodeRowFolds = 2u, CodeRowFolded = 4u;

/// A row: its line, flags and cells (first in the view's, how many), its tint and its right-hand note's cells, the rows
/// pinned while it is on top (a window row + 1 each, 0 none), its indent guides and the bands behind it (a bit each).
public struct CodeRow {
    uint line;
    uint flags;
    uint first;
    uint count;
    uint tint;
    uint mark;
    uint noteFirst;
    uint noteCount;
    uint pinned0;
    uint pinned1;
    uint guides;
    uint bands;
};

/// CodeCell.glyph: the character's code in the low byte, then for a label's cell its place in the label and the label's
/// length (a byte each), then what it is.
public const uint CodeCellLabel = 1u << 24u, CodeCellSwatch = 1u << 25u, CodeCellLine = 1u << 26u, CodeCellDots = 1u << 27u,
    CodeCellBoxed = 1u << 28u, CodeCellFold = 1u << 29u, CodeCellStray = 1u << 30u;
public struct CodeCell {
    uint glyph;
    uint ink;
    uint fill;
};

/// Lines `first`..`last` (rows of the whole text) on a fill with an edge, `inset` pixels in from the text's sides.
public struct CodeBand {
    uint first;
    uint last;
    uint fill;
    uint edge;
    float inset;
};

/// CodeHead.flags: the view has the keys; it shows.
public const uint CodeHeadFocused = 1u, CodeHeadShows = 2u;

/// What a view's window holds: the first row (of the whole text), how many rows with the pinned ones after them, the text's
/// rows in all, where to go (a new `scrollNumber` takes `scrollRow` to the top and `scrollColumn` to the left), rows the top moves by when
/// the window numbered `number` comes in (rows came or scrollAck above), the em, how many carets, marks and bands, the widest
/// line's columns, the row the caret's line is, the ruler's width and the number that moves when the caret does.
public struct CodeHead {
    uint number;
    uint first;
    uint rows;
    uint pinned;
    uint total;
    uint scrollNumber;
    float scrollRow;
    float scrollColumn;
    int shift;
    float em;
    uint carets;
    uint marks;
    uint bands;
    uint widest;
    uint caretRow;
    uint caretMoved;
    float4 rect;
    float ruler;
    uint flags;
    uint pad0;
    uint pad1;
};

/// A view's state: the row and column at its top left, rows and columns that fit, the window taken + 1, the scroll request applied,
/// the cell under the pointer (its line + 1, the column; 0 off the text), whether a drag holds it and on what.
public struct CodeState {
    float top;
    float left;
    float fitRows;
    float fitColumns;
    uint number;
    uint scrollAck;
    uint hoverLine;
    uint hoverColumn;
    uint held;
    uint lastRow;
    uint lastColumn;
    uint caretMoved;
    float caretIdle;
    float hoverTop;
};

/// codeEvents: (number, what | view << 8 | mods << 16, the line | CodeEventNote, the column by its nearest edge).
public const uint CodeEventPress = 1u, CodeEventDrag = 2u, CodeEventRelease = 3u, CodeEventFold = 4u, CodeEventZoom = 5u, CodeEventSecondary = 6u;
public const uint CodeEventNote = 1u << 31u;
/// The mods of a codeEvents row: Alt beside UiModShift and UiModCtrl.
public const uint CodeModAlt = 4u;

/// The colours of codeColours.
public const uint CodeInkBack = 0u, CodeInkNumber = 1u, CodeInkPlain = 2u, CodeInkCaretLine = 3u, CodeInkLabel = 4u, CodeInkPill = 5u,
    CodeInkRing = 6u, CodeInkGuide = 7u, CodeInkStray = 8u, CodeInkChevron = 9u, CodeInkBox = 10u, CodeInkCaret = 11u, CodeInkEdge = 12u,
    CodeInks = 13u;

public pool Buffer codeHeads[1] { type: CodeHead, rows: 2 };
public pool Buffer codeStates[1] { type: CodeState, rows: 2 };
public pool Buffer codeRows[1] { type: CodeRow, rows: 544 };        // CodeViews * CodeMostRows
public pool Buffer codeCells[1] { type: CodeCell, rows: 49152 };    // CodeViews * CodeMostCells
public pool Buffer codeBands[1] { type: CodeBand, rows: 64 };
public pool Buffer codeCarets[1] { type: uint2, rows: 64 };         // (the row of the whole text, the column drawn at)
public pool Buffer codeMarks[1] { type: uint4, rows: 512 };         // (the row, its colour, its inset, its least height)
public pool Buffer codeColours[1] { type: float4, rows: 13 };
public pool Buffer codeEvents[1] { type: uint4, rows: 32 };
public pool Buffer codeEventCount[1] { type: uint, rows: 1 };

/// A view of code: which of the world's (0..CodeViews - 1).
public component CodeView { uint which; }
