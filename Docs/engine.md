# The shader IDE as a game engine

The shader IDE (`Tools/Shaders`, `HostCore/Tools/ShaderEditing`) runs whole games on the Spine. This file holds the
rules and what is left to make it feel like a game engine; what is built is in the code (the IDE's own world is
`Assets/Shaders/Spine/ide/`). Smaller open items per area are in Docs/xslang/spine.md §12.

## 1. The rules

### 1.1 The game lives on the GPU

**Everything a running game is, and everything it does, is on the Spine:** its entities, components, tags, lists,
pools, events, relations and entity tree, and every decision about them. VRAM is where the game's state lives,
RAM is fast storage for the IDE, and disk is the last resort.

### 1.2 What may cross the bridge while a game runs

Only these go **in**: the frame's input, the clock, the music's position (`musicNow`), and asset bytes the GPU asked
for. Only these come **out**: sounds to play, music to start, and save requests. The GPU decides; the CPU carries
it out and never decides for it. A CPU system that reads the world to decide something is the mistake, whatever it
saves.

### 1.3 What the IDE may do across it

At IDE time the bridge is free for the tools: backups (snapshots, the tape, the frame ring), saving files and
data, asset storage, and reading the world back to show it (INSPECT, RESOURCES, the graph). None of it is part of
the game: a game run in the game exe has none of it, and plays the same.

### 1.4 The IDE's own UI is on the GPU too

From 2026-12-17 every UI made is a Spine UI (agents.md, "UI lives on the GPU"): entities laid out, hit and drawn
by `ui.ui2d` / `ui.ui3d`, signals crossing the Spine, and anything only the CPU has asked for through an outbox and
answered through an inbox. Complex text shaping is the one CPU part allowed. So the IDE's new panels, the transport
included, run in **a Spine world of the IDE's own**, beside the game's world and never inside it: the game is
rewound, reset and recompiled; the IDE's world isn't. Asking the game's world to pause, step, rewind or take an
edit is an outbox row of the IDE's world that the host carries out. The existing CPU UI (the code editor, the
header, the docks) stays until each piece is reworked, and then moves.

## 2. What is left, in order

1. **The CPU panels move onto the IDE's Spine world**, one by one, each a GPU panel as `ide/explorer.xs`,
   `ide/world.xs`, `ide/inspect.xs`, `ide/resources.xs`, `ide/data.xs`, `ide/output.xs`, `ide/perf.xs` and `ide/code.xs` are (the
   host sends rows and carries out asks; the CPU panel is deleted once replaced):
   - The **code**'s text is drawn, scrolled and hit-tested by the world (`ui/ui2d_code.xs`, `ui/ui2d_code_view.xs`); the
     host keeps the text, its undo, the keys and Slang's colouring (`TextEditorCells`, `IdeCodeLink`). Still CPU UI over
     it: the tabs, the find bar, the status bar, the completion, hover, signature and usage boxes, the right-click menu
     and the graph view.
   - The **tabs** and the **status bar** are written for the IDE's world in the frame-list syntax
     (Docs/xslang/frame-lists.md; `Assets/Shaders/Frames/ide/`: `frame.xs`, `code_tabs.xs`, `code_status.xs` and their
     `code_*.xs` components, prefabs and singletons, `requests.xs`), in the dock of `layout.xs` (`ui/dock.xs`; demo
     `learn/dock`). The host sends each view's strip and tabs and the status
     bar's text every frame (`IdeCodeChromeLink`, `EditorTabs.Row`); the world decides what is visible
     and selected, and a click is a `Request` (ShowTab, CloseTab, Split, CloseView) on `ideRequests`. They run on the fresh
     `ui.ui2d` and `engine.text`, seen by shot with sent rows and a pressed tab; they join the IDE's world, and the CPU
     strip (`EditorTabs`) and bar (`EditorChrome`) go, once the IDE opens a frame-list world (frame-lists.md §1).
     Not carried out yet: the requests on the host
     (`EditorGroup` is at the line cap: its CPU strip code goes first), the code's text view in the new syntax, and the
     dock slot the code panel sits in. The docs' pages have no IDE world, so their editor still draws on the canvas
     (`TextEditorDrawSystem`), which goes once they have one.
   - New panels: **ASSETS**, a **console** and a **timeline**.
2. **The explorer:** no hover picture of a stack (the old CPU tree's tooltip thumbnail); typing is US-layout scancodes. The
   frame-list explorer (`Frames/ide/explorer.xs` on `ui/tree.xs`) types through `engine.typing`, so the layout is the host's
   there.

## 3. Found and not yet fixed

- Not checked yet: the music's hush and resume by ear; Shift+wheel over DATA by hand (a shot can't turn the wheel).
