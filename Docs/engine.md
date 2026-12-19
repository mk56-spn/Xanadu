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

1. **The CPU panels move onto the IDE's Spine world**, one by one, each a GPU panel as `ide/explorer.xs` and
   `ide/world.xs` are (the host sends rows and carries out asks; the CPU panel is deleted once replaced):
   - **INSPECT** and **RESOURCES** are on the Spine (`ide/inspect.xs`, `ide/resources.xs`, WIP): the field editor (`ui2d_field.xs`) gets no hover or presses yet (suspect: the dock's 1024-node walk), and the entity bar (+ ADD, REMOVE, + CHILD, DUPLICATE, DELETE, PARENT…, UNPARENT) is unchecked by shot.
   - Was: **INSPECT**, then **entity editing UI for scenes** on it (add and remove components and tags, spawn, delete,
     duplicate, reparent: all `SpineEdit` asks, so undo works and SAVE SCENE saves them).
   - **DATA** and **RESOURCES** (with the ○ watch toggles). DATA waits on `ui.ui2d_table` showing a row type's named,
     typed columns (today four fixed: a `uint` id and three floats).
   - **PERF**, **OUTPUT**, and the **code** (still a CPU panel boxed into its `IdeSlot`).
   - New panels: **ASSETS**, a **console** and a **timeline**.
2. **Scenes:** saved fields are only numbers, 2–4 vectors, bool or Entity; `SceneId` isn't saved per entity (the target
   scene is assigned on load); a scene's roots are whatever entities have no saved parent; the `SceneId` index
   rebuild's one-workgroup sort dominates a 100k-entity frame.
3. **The explorer:** no hover picture of a stack (the old CPU tree's tooltip thumbnail); typing is US-layout scancodes
   with no key repeat.

## 3. Found and not yet fixed

- **DATA:** events and relations aren't read; a component's rows follow the archetypes' order, not the ids' (seen to
  differ from run to run).
- Not checked yet: the music's hush and resume by ear.
