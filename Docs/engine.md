# The shader IDE as a game engine (written 2026-12-17)

The shader IDE (`Tools/Shaders`, `HostCore/Tools/ShaderEditing`) already runs whole games on the Spine
(Docs/xslang/spine.md §12). This is the plan to make it feel like a game engine rather than a shader editor with a
game in its preview. spine.md §12 keeps the list of what is done; this file is the order and the rules.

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

## 2. The order

1. **Fix what's broken** (done 2026-12-17, §3).
2. **Events, relations and the entity tree on the Spine.** Lifts spine.md §10.7's "note, don't build". Typed events:
   a system emits them, systems consume them with `each event` in the same frame, in a deterministic emit order.
   Component and tag changes, spawns, despawns and collisions raise them. `IRelation`, `ILinkRelation` and `TreeNode`
   mirrored from Friflo's files, as the rest of the world was. This comes first because the GPU UI stands on it:
   ui2d's `parentId` becomes the tree, and a control's press becomes an event. **Done 2026-12-18**: typed events (spine.md §9.4d), the entity tree with ui2d on it (§9.4e),
   relations and link relations (§9.4f), structural-change events (§9.4g), and link and indexed components on a GPU
   index rebuilt each frame (§9.4h), link relations included. Relation changes raise change events (§9.4g); a despawn
   strips link components aimed at it too, raising `Removed<L>` (§9.4h); the tree's, the index's and relations' cap
   errors trip loudly on the GPU and are tested on it. The inspector shows relations and the entity tree (§12.4).
   Collisions too (`engine.collide`, spine.md §9.4m): 2D and 3D contacts raised as events.
3. **The IDE's Spine world, and the game freed from the text editor.** The IDE runs its own Spine world of UI
   (§1.4). Its first panel is the game: the running game is its own thing with its own transport (pause, step, run,
   seek, back, replay, snapshots), not the preview of whichever file is open; the code is one panel beside it.
   **Done 2026-12-18 as a first slice** (spine.md §12.1): the game is the IDE's (`IdeGame`), not the open file's; a
   second Spine stack opened waits for PLAY, a canvas stack covers the game, which holds hushed. Its transport is the
   game's bar, `ide/game_bar.xs` on the IDE's own Spine world (`IdeWorld`): ui2d buttons and a seek track, each press
   an `ideAsks` outbox row the host carries out once, the bar's readout fed by the `ideGame` inbox; the header's CPU
   run buttons are gone. `ui.ui2d_press` gained presses as events (`UiClicked`, `UiDragged` on `UiDrags` nodes). The
   tape records tuned values (version 3). Checked by shot, through a scripted pointer on the IDE's world
   (`--then=tap:x:y`, `drag:x0:y:x1`): PLAY, STEP, SNAP then BACK, -1 s, a drag seeking to the middle, PLAY on a waiting
   stack, and a canvas stack (PREVIEW, the ways back dimmed). **Second slice done 2026-12-18:** the game is a panel of
   the IDE's world (`ide/game_panel.xs`): its look bar (TRIANGLES … COMPARE, FIT/1080/540/270), the viewport's place
   (an `IdeSlot` the world lays out and reports in the `idePlaces` outbox, where the host puts the game's picture),
   the transport, NODE < > and FIXTURE when they apply, and the seek track and readout. The 17 buttons regroup into
   the transport plus SCENE and WORLD dropdowns (`ui.ui2d_menu`). Every way of asking goes through one list
   (`ide/asks.xs`): presses, menu choices, the shortcut table (`IdeKey`, F8 pause, Shift+F8 back a second, F10 step,
   Shift+F10 back a frame; a row per key, so Ctrl+Z plugs in the same way), and asks the host passes on (the command
   palette, `--then`) through the `ideSays` inbox; the world drops what the game can't take (`ideCan`). The theme's
   colours are data (`ui.ui2d_theme`'s `uiTheme` inbox, filled from the tools' theme by `IdeTheme`); the menu paints
   from it. The CPU look bar, the header's NODE/FIXTURE and the direct run calls are gone. Left: the code isn't yet a
   panel the IDE's world lays out.
4. **World editing and undo, built on those events.** Spawn, delete, duplicate, tag and move are GPU events the IDE
   sends like any other input; the undo journal is on the GPU, a list of those events and what they replaced. The
   inspector's edits (`SpineEdit`) become events of the same kind. **Done 2026-12-18** (spine.md §12.4): the IDE's
   builds carry a generated edit step (`SpineEdits`, first among the systems, one workgroup) that carries out rows of
   the `spineEditIn` inbox, one a round with a playback after each: spawn, delete with the subtree, duplicate with the
   subtree (links inside the copy remapped), tags and components added and removed, a field set or moved, reparent
   (a cycle refused). Each goes on a bounded GPU journal (512 entries, a 1 MB ring arena of what they replaced); undo
   and redo are rows of the same inbox. The journal is a list, so snapshots, the frame ring, world files, STOP and
   replays put it back with the world. Edits are `SpineEdit` records on the tape and in world files (tape v4, XWB4).
   The inspector's field edits are sets, a burst on one field grouped into one undo step (drags coalesce on the GPU).
   Ctrl+Z, Ctrl+Shift+Z/Ctrl+Y, Delete and Ctrl+D (the picked entity) are `IdeKey` rows of `ide/asks.xs` while the
   code doesn't have the keys; the palette and `--then=undo|redo|delete|duplicate` ask the same. A refused edit says
   why on the bar. GPU tests: `SpineEditGpuTests`. With packages phase 2 the step's entry stays cached across code edits (`EditStepStaysCachedAcrossAPackageConstantEdit`).
5. **Scenes, prefabs and saving.** What a scene saves is said in the code (for example `[Saved] component Health`);
   a `SceneId` on what belongs to one; edit, play and stop, play starting from a snapshot of the edited scene and
   stop putting it back. Saving is an outbox ask; the host writes the bytes. **Done 2026-12-18** (spine.md §9.4i):
   `[Saved]` on components, tags and relations (`SpineIr` flags; the plan lists the saved kinds and their field
   layouts); the indexed `SceneId { uint scene; }` component (`engine/scene.xs`) turns on a generated 1024-thread GPU
   scene step with a host-sized scratch buffer, a chunked inbox (`spineSceneIn`), a chunked outbox (`spineSceneOut`)
   and a gameplay ask outbox (`spineSceneAsk`); save computes the offset table once (parallel prefix sums in the
   offset table of the version 2 `.xscene` format in `Serialisation/Scenes/SceneBinary.cs`), captures the whole file
   image (header, offsets and every record) into scratch in the start frame (the 100,000-entity, 1,700,007-word file
   needs 1,800,071 words ≈ 7.2 MB with its ids) and streams 8,188-word chunks from that one frame's picture across
   frames, so structural changes while streaming cannot corrupt it; load streams chunks into the scratch across
   frames, validates every record in parallel, and spawns/applies entities in batches bounded by the world's command
   and value caps, so 100,000-entity scenes round
   trip (measured in `Tools/Bench`: about 8.5e9 cycles summed over threads for each operation); a held (paused/EDIT)
   world commits the frames a load applies so its batches accumulate, while STOP still restores the snapshot PLAY
   took (including a load that was part of the edit); an explicit restore cancels a scene operation in flight and
   clears the GPU scene state with `OpReset`, saying so on the bar; unknown components
   and fields are skipped and reported, malformed or oversized files and every GPU error are reported naming the file
   (the IDE bar and the game exe's stderr) rather than ignored; `scene Name = "path";` declarations name a stack's
   scene files and the XSlang intrinsics `sceneSave`, `sceneLoad` and `sceneInstance` let a game ask the host to save,
   load or instance a prefab under a parent; Storage owns `Assets/Scenes/<name>.xscene`; a load spawns fresh entities
   at playback, so change events fire as gameplay and a prefab is just a scene file instanced under a parent (its own
   ids); the stack's first declared scene file is read when it starts; the game bar has EDIT, PLAY, STOP and SAVE
   SCENE (ideAsks rows: EDIT holds the world, PLAY snapshots the edited scene through `ISpineWorld.Snapshot`, STOP
   restores it, SAVE SCENE asks for the scene and holds frames until its chunks are written). Demo: `learn/scene.xs`
   + `Assets/Scenes/learn/scene.xscene`. Left: no entity editing UI for scenes yet (the inspector's field edit already
   works through `WorldRun.Edit`); saved fields are numbers, 2–4 vectors, bool or Entity; SceneId is not saved per
   entity (the target scene is assigned on load), and a scene's roots are whatever entities have no saved parent; the
   SceneId index rebuild's one-workgroup sort dominates a 100k-entity frame.
6. **IDE backups and long rewind.** The RAM copy of a world is an IDE-time backup (§1.3): snapshots spilled from VRAM
   to RAM, a ring reaching minutes back, a world written to disk on request. **Done 2026-12-18** (spine.md §12.3): a
   snapshot slot can spill asynchronously (a download transfer buffer in the snapshot's frame, mapped once its fence
   signals; never a GPU wait) to zlib-compressed host RAM and free its VRAM, and restore uploads the bytes and carries
   as a device snapshot would (by name when the plan changed). `FrameRing` keeps a spilled snapshot every 240 frames of
   the tape, bounded by `XANADU_SPINE_RAM_BUDGET_MB` (default 1024 MB); measured on gameplay_v6: 96,967,148 raw bytes →
   ~225 KB per snapshot packed on a worker thread in ~23 ms (restore materialization ~117 ms), so 5 minutes at 240 Hz
   is ~300 snapshots ≈ 68 MB. `-1 s` walks back to the oldest kept snapshot; `-1 f` steps one frame back (nearest
   snapshot + tape replay); the game bar's seek track scrubs over the ring's reach; SAVE WORLD and LOAD WORLD ask the
   host's native file dialog (`HostFileDialog`, defaulting to `user://spine-worlds/<stack>.world`) and pass the picked
   path to `Storage` (`Serialisation`'s `XWB3` bytes + `WorldBackupStore`), carrying by name when the plan changed. A
   world file also carries the tape up to the saved frame, so a loaded world resumes its run: REPLAY, `-1 s`, `-1 f`
   and the track's reach work from the loaded frame on (a rewind before the ring's new snapshots restarts from RESET
   and replays the loaded tape). Snapshots keep the clock too. Kept surfaces (`pool Surface` with `life: multi_frame`
   or `history: true`: every slot, both History halves, every mip) are snapshotted with the world and History parity is
   put back; measured on `misc/walk` (its exposure feedback keeps `frameBright` 64×36 rgba16f, 18,432 raw bytes):
   98,344,772 raw bytes → 235–348 KB packed, the surface section 132–4,196 bytes. Surfaces still existing by name,
   format and declaration restore across code changes; others start clear, including a screen-sized surface whose
   resolved size differs at restore, and the bar says so (`RestoreNote`). Transient one-frame surfaces are not
   snapshotted. Checked by GPU tests (`SpineSurfaceSnapshotTests`, `SpineBackupTests`: surface bytes through device,
   RAM and file; a changed format or screen size reported clear) and by eye on `misc/walk` and `gameplay_v6` (save,
   reset, load: tape restored; `-1 s` replays the loaded tape; tape straight to frame 280 vs pause at 300 then `-1 s`
   to frame 280: preview pixel-identical). Left: a direct keyboard shortcut for `-1 f` (it has an action entry); the
   ring's reach shown as numbers in the readout.
7. **The engine layout.** The game in the centre; the world and the assets on the left; the inspector on the
   right; the console and the timeline below. All of it Spine UI, with the library pieces it needs (approved
   2026-12-17, built as they are needed): dockable tabs, drag and drop between panels, a sortable virtualised table,
   a thumbnail grid, a dropdown menu and a 3D move/rotate gizmo. **Built 2026-12-18:** the dropdown menu
   (`ui/ui2d_menu.xs`), sortable virtualised table (`ui/ui2d_table.xs`) and thumbnail grid (`ui/ui2d_grid.xs`);
   demo `Spine/learn/ui_widgets`; docs spine.md §9.4i (bench: `Tools/Bench/Spine/widgets_table.json`). Also
   built 2026-12-18: the 3D move/rotate gizmo (`ui.ui3d_gizmo`, §9.4k; IDE drags are grouped `SpineEdit.Move`s) and
   dockable tabs with drag and drop (`ui.ui2d_dock`, `ui.ui2d_dragdrop`, §9.4l). **Laid out 2026-12-18 (first
   slice):** the body under the header is one dock on the IDE's world (`ide/layout.xs`): EXPLORER and RESOURCES on the
   left, GAME over INSPECT, OUTPUT, DATA and PERF in the middle, CODE on the right; tabs press forward, drag to any
   stack or edge, and splitters resize. The game panel is the GAME tab's content. Panels still on the CPU are tabs
   whose content is an `IdeSlot`: the world reports each in `idePlaces` (nothing while its tab is behind) and
   `GameBarSystem` boxes the host's panel there or hides it, giving the world the pointer everywhere else, and all of
   it while the world holds the pointer (a menu, a press, a drag: `ideHeard.y`). The shell keeps only its header; the
   tool strip is gone (BROWSE moved to the header), and a panel's command (palette, `--perf`, `--output`, INSPECT's
   jump to RESOURCES, WATCH's to DATA) is `IdeAskShow`, which brings its tab forward. Checked by shot: tab presses, a
   splitter drag, OUTPUT dragged onto the code stack's left edge (a new split), F5, a canvas stack in GRAPH. The dock
   is kept between runs (2026-12-18): `ide_layout_report` sends it each frame as preorder rows in the `ideDock` outbox
   (splits with their ratio, stacks, tabs with their slot and whether in front), `IdeDockKeep` writes them to
   `user://shader-ide/dock` when they change and the world holds no drag, and at start sends them back in `ideDockWas`;
   `ide_layout_build` builds from them when they make a whole dock with every tab once, else from the first layout (the
   same rows). Checked by shot: OUTPUT dragged beside CODE and RESOURCES brought forward come back so after a restart;
   a cut-short file gives the first layout. Left: the CPU panels move onto the Spine one by one (ASSETS, the inspector, a
   console and a timeline are new panels to add).
   **The WORLD tree (2026-12-18, paged 2026-12-19):** a GPU panel (`ide/world.xs`, the WORLD tab, under
   EXPLORER/RESOURCES on the left) shows the running game's entities as their entity tree (`#id Component, … [Tag]`),
   folding, selecting, scrolling and filtering on `ui.ui2d_tree` (spine.md §9.4n). It holds any number of entities: the
   panel says what it wants (`ideWorldWant`: where its page starts, the filter, the open branches), the game's world
   works its tree out on the GPU (`SpineWorldList`, IDE builds only, spine.md §12.4) and only a page of 128 rows comes
   over (`SpineListings`, `WorldTreeRows`, `IdeWorldTree`), when the panel wants another or every 0.25 s; nothing is
   run or copied in the game's world while the tab is hidden. ARCHETYPES in its head opens a table of every component
   and tag set with how many entities wear it, the fullest first; picking one keeps the tree to its entities. A click
   picks the entity for INSPECT (`IdeAskPickEntity` → `SpineInspection.Choose`) and INSPECT's viewport pick turns to its
   row's page and reveals it. A kept dock lacking a tab (one kept before WORLD) gets it added behind the explorer's
   stack. Measured on 100,000 entities and checked by shot (that stack: End, Page Down, Left and filter picks across
   pages, an archetype picked, paused; gameplay_v6; learn/scene): numbers in spine.md §12.4. GPU tests:
   `SpineWorldListGpuTests`.
   **INSPECT and RESOURCES on the Spine (2026-12-19, in progress):** both are GPU panels on `ui.ui2d_tree`
   (`ide/inspect.xs`, `ide/resources.xs`); the host only sends rows (`IdePanelRows`, made by `IdeResourceRows`,
   `PlanInspectRows`, `EntityPanel`) and carries out their asks (`IdeAskPickPlan` … `IdeAskSetField`, `PlanPanels.Ask`).
   RESOURCES: the world's gauges (warn/bad colours near/at a cap), resources, passes; a click picks for INSPECT, WATCH
   (or a right/middle click) toggles a DATA watch. INSPECT: the plan pick (words, writers/readers, perf, WATCH, RUN TO)
   and the picked entity (tags, components and fields, tree, relations; entity rows inspect), over a slot where the
   host still draws the code's problems and values. A selected field row edits in `ui.ui2d_field` (new: 1–4 numbers,
   scrub or click-to-type) as `SpineEdit.Set`; the entity bar adds (+ ADD picker of the world's kinds) and removes
   components/tags, spawns a child, duplicates, deletes, PARENT… (next pick becomes its parent), UNPARENT — all
   SpineEdits. Checked by shot: an entity picked from WORLD, its rows, the field strip. **Left:** the field slots
   don't reliably get hover/presses and their words sometimes lose their DrawRect (scrub/typing unverified; suspect a
   capacity limit — the dock's 1024-node walk in `ui2d_dock_visibility`/marking, or the mesh heap; the IDE pool was
   raised to 128 MB while bisecting); hidden containers don't hide their children in ui2d (each part is hidden by
   hand); RESOURCES/picker/editing actions not yet checked by shot; the code's problems and values still CPU.
   **One look (2026-12-18):** every Spine panel reads the theme's type, control metrics and states (spine.md §9.4l2):
   tabs, buttons, menus and tree rows at 14 px like the CPU header, controls one height, tabs as wide as their label,
   buttons that can't act flat, an open menu's button lit, menu lists framed; the dock's splitters, drop preview and
   drag ghost in the theme's colours; the CPU panels' section headings all `UiType.Small`, dimmed. Checked by shot
   (before and after): every tab, the explorer opened and its menu, the project card, PERF, a tab dragged to a split.
   **Projects (2026-12-18):** the IDE opens one project at a time, as Rider opens a solution: a top-level package with
   the packages under it (its own) and every package they use (its dependencies), from the `package.xsp` manifests
   (`Slang/ShaderProjects.cs`; the canvas folders outside the Spine are one more project). At launch a card on the IDE's
   world (`ide/projects.xs`) lists them with what each holds, the one opened last lit (Enter opens it; kept in
   `user://shader-ide/project`); `--project=<name>` or `--open=` (its owner) skip it, and PROJECT in the header (or the
   palette) asks again. While it shows the host hides its panels. The explorer then shows only the project: its own
   package folders at the top as `[name]`, then DEPENDENCIES with the packages it uses.
   **The explorer on the Spine (2026-12-18):** the EXPLORER tab is a GPU panel (`ide/explorer.xs`) on a new library
   tree, `ui.ui2d_tree` (spine.md §9.4n). The host only sends rows (`ExplorerRows` in HostCore: the project scoping, the
   open stack's files, unsaved marks; `ideFiles` plus `ideFilesAt`, resent until `ideFilesHeard` says the world took
   them) and carries out the asks, each carrying the row's key (IdeAskExplore … IdeAskRemoveFile; the CPU
   `WorkspaceExplorer` is deleted). Folds, selection, scroll, speed-search filter and keys are the GPU's. A right click
   opens a ui2d menu (DELETE and REMOVE ask again in a submenu); RENAME edits the name in its row, sent back in
   `ideNamed`. While the tree has the keys (`ideHeard.z`) the game and the world's shortcuts don't get them, and the
   host blurs the code editor. `--then=rtap:x:y` presses the right button, `--then=type:text` and `key:Name` (a
   `ScanCode`) the world's keys. Checked by shot: the open stack revealed and selected, folding by click (folder rows
   and DEPENDENCIES), the menu at the pointer, DELETE's confirm submenu, and each leaf with one tap: NEW FOLDER makes
   it, NEW FILE opens ADD A FILE, RENAME edits in the row and Enter renames the stack on disk (`clouds` to `clouds2`).
   **Fixed 2026-12-18:** a leaf seemed to do nothing because the first press with the menu open came on the frame
   whose playback first ran the IDE world's heap pool full; `input_ingest` had taken the
   press, the steps after the playback stood still, and after the grow the replay never finished that frame, so the
   press was lost. The runtime now finishes a frame cut short by a full pool (spine.md §10.6). The
   head's + STACK, + FOLDER and + FILE buttons ask directly, for the selected row's folder (a file row of the open
   stack: the stack's folder).
   **New Spine stacks (2026-12-18):** NEW STACK on a package folder, or + STACK with a row of it selected, asks the
   store (`IShaderStackStore.MakeStack`, Storage the only layer writing) for a module file in that folder under a free
   name (`new_stack`, `new_stack_2`, …, free of folders and modules both): its `module` line is its path under the
   Spine, dotted (`learn.new_stack_2`), checked to be the folder's package's (the nearest `package.xsp` up; outside
   a package it is refused on the bar), and its body (`SpineNewStack` in Slang) runs on its own: a `once` system
   spawns one entity over the screen wearing the module's tag (`NewStack2`), a look paints it. Outside the Spine it
   makes a canvas stack's folder as before. The shelf marks it `JustMade`; when its session opens, `IdeGame.Claim`
   has its first plan become the game, fresh and playing, as PLAY would. A module renamed or moved (RENAME in its
   row) gets its `module` line rewritten to its new path, and a module's name must start with a letter or `_` (no
   `-`); when the game's own stack is renamed, moved or deleted, the next one shown takes over the game (its world
   kept). Deleting the open stack opens the first left in its folder, not the shelf's first. REMOVE on a file row
   asks only in its submenu now (`ShaderCodeEditor.RemoveFile`; the CPU question over the code is gone): the file
   leaves the stack as an unsaved edit, so SAVE deletes it and REVERT brings it back. Checked by shot (files made
   for the check, then removed): NEW STACK on `[learn]` made, opened and ran `learn/new_stack` as the game; + STACK
   then made `learn/new_stack_2` (module `learn.new_stack_2`), which took the game; RENAME to `orbit` moved the
   file, wrote `module learn.orbit;`, compiled and the game followed it (GAME learn/orbit, world kept); DELETE's
   submenu (YES, DO IT) deleted `orbit.xs`; on a throwaway two-file canvas stack, REMOVE's submenu took `part.xs` out
   (shade.xs then reports `extra` undefined), and DELETE of that stack opened its neighbour `Misc/ShaderBackground`.
   **Renames that follow (2026-12-19):** a Spine module renamed or moved (or a folder of them) is a `SpineMove`
   (`Slang/Spine/SpineMove.cs`): its `module` line, every `use` of it (`as` aliases kept, comments and other names left)
   and, while they still carry its first name, a NEW STACK's generated tag and `_start`/`_look` systems (in a user, the
   tag) take the new name, unless that name is taken in the file. Storage rewrites every module on disk
   (`ShaderStackStore.Follow`); the shelf rewrites every Spine stack's unsaved edits the same way (a moved file under
   its new name), so the moved module's own edits keep their text under the new `module` line, and the open stack's
   editor opens again on its rewritten files when they changed. A row just made (NEW STACK, + STACK, + FOLDER, + FILE)
   is sent once with the tree's `TreeRename` (`NameNew` → `ExplorerRows.Name`): it arrives selected, scrolled to and
   editing its name, the whole name chosen so the first key replaces it (RENAME starts the same way). The header's
   SAVE is `UiNode.Accented()`: the theme's accent with the surface's words (the Tools theme's primary tone stays muted
   for the many default buttons). Checked by shot (`--then`, files made for the check then removed; `preset:N` picks
   + FILE's kind in a script): + STACK on `[learn]` showed `new_stack.xs_` selected and editing; typing `orbit` and
   Enter wrote `learn/orbit.xs` with `module learn.orbit;`, `tag Orbit`, `orbit_start`, `orbit_look`; with a user
   `rn_user.xs` (`use learn.orbit;`, `with Orbit`) open with unsaved edits in both files, RENAME of `orbit` to `ring`
   rewrote both on disk and the open edits kept their text with `use learn.ring;` and `with Ring`; RENAME of the open,
   edited `ring` to `halo` kept its edit under `module learn.halo;` (tag `Halo`, `halo_start`); + FOLDER scrolled to
   `new_folder/_` editing; + FILE on `Misc/ShaderBackground` showed `part.xs_` editing. Plan tests:
   `SpineNewStackTests` (module lines, users, aliases, folders, first-name parts, names changed or taken left),
   `ExplorerRowsTests`. Left: a renamed package folder's `package.xsp` isn't rewritten; an old world kept across a
   rename keeps the entity the old `_start` system made (it lost its tag). Left: the hover picture of a stack (the CPU
   tree's tooltip thumbnail); typing is US-layout scancodes with no key repeat.

## 3. Step 1: what was fixed

- **First frame.** The driver's pipeline cache is kept on disk (`Spine/SpinePipelineCache.cs`, roots from
  `HostRoots.KeepPipelines`): gameplay_v6's first frame went from 30 s to 4.8 s once warm.
- **Fences.** `SpineStage` counts its own runs and checks them against the renderer's finished frames, so a readback
  is read once its frame is done on the GPU, not a guessed number of frames later. `ISpineWorld.Listen` drains them
  without running a frame (a paused world still hears back).
- **The world's transport** (`WorldRun`, behind `IPreviewRun` beside the canvas stacks' `PreviewRun`). Paused, no
  frame runs: the world stands still. The world before the held frame is a snapshot, so an edit to an entity, a tuned
  value, a recompile, a new size or a stop after another step puts it back and runs the same frame again: the picture
  follows and the clock doesn't move. STEP, RUN 10 s (as fast as the GPU goes), a seek on the timeline, -1 s, REPLAY,
  SNAP and BACK all go through it; every frame and every edit goes on the tape (`InputTape`, version 2: input, clock,
  edits). Checked by shot: going back a second and a straight replay to the same frame are pixel-identical on
  gameplay_v6 and on swarm; a recompile, a size change and an entity edit while paused each show on the held frame;
  RUN 10 s lands 2 400 frames on; a seek back lands on its frame.
- **The song's clock.** `engine/sound.xs` asks for music (`musicPlay`) and reads where it is (`musicTime()`,
  `musicPlaying()`), sent each frame as `musicNow`; gameplay_v5 and v6 run on it. Paused and off the clock the
  world is hushed.
- **Carry and data files.** A keeping reload refills a `pool Buffer` from its file only when the file changed
  (`SpineDataFiles`, by hash); a snapshot put back refills the ones whose file changed since it was taken.
- **Seeing a GPU world.** RESOURCES, the graph and run-to-node read the plan's systems and looks
  (`SpineUses`, `SpineGraph`): what each reads and writes, from its columns and body. Helpers' accesses aren't seen.
- **Edits are safe.** Each running IDE keeps its own locked journal folder (`user://shader-journals/<checkout>`); an
  ended one's is taken over. SAVE writes only the edited files, atomically, and refuses when a file changed on disk
  since it was read.
- **The shader cache.** Spine compiles are filed under the stack that owns them; loose entries older than 14 days
  are tidied off thread.

## 4. Found and not yet fixed

Reported by the survey of 2026-12-17; not each verified:

- ~~One flat namespace across modules; a change to the shared header recompiles every shader.~~
  Fixed 2026-12-18 in two phases (`Docs/xslang/spine.md` §2.1): packages with `package.xsp` manifests, visibility,
  qualification and readable mangled names, then each unit precompiled to its own content-keyed Slang module with
  plan-wide numbers as link constants (`SpineUnitModules`, `SpineLink`), so an edit rebuilds only its unit and the units
  using it. One-line edit recompile: gameplay_v6 2.4 s → 0.67 s, misc/text_input 3.3 s → 1.33 s, misc/ui_wall 2.6 s →
  1.05 s.
- ~~COMPARE never runs a Spine stack's saved world.~~ Fixed 2026-12-18: a Spine stack's saved side is its own
  second world (`CompareSpineWorld`, muted so it loads and plays no sounds), compiled from the saved files through
  the normal Spine plan cache and fed the edited run's frames at the same frame index and clock, catching up from
  the tape when compare starts part way through and mirroring snapshots, restores and tuned values. It exists only
  while COMPARE is on (and the edits differ) and is disposed with the compare or when the stack changes; a compile
  error or runtime fault in the saved stack shows as a saved-stack problem on the session rather than crashing.
- ~~The DATA panel shows nothing for a GPU world's pools and lists.~~ Fixed 2026-12-18: a `pool Buffer` or system-local
  list watched in RESOURCES (○, or `--watch=<name>`; a list by its source name `system.name`) shows in DATA's table
  from the running world. `SpineDataRead` (on `SpinePreview`) asks the world for it through `IGpuBridge.AskBuffer`,
  which now hands back lists too (`SpineBuffers.Readable`, by the list's generated `system__name`): copied after a frame,
  taken once its fence is done, never a GPU wait, one ask out at a time, again once the answer is in while the world runs
  (at most every 50 ms) and once per held frame while it is paused (the world runs its held frame again for it, as
  INSPECT's pick does; a step, an edit or a seek asks again). The plan knows each list's and pool's row leaves (read from
  the layout probe's SPIR-V, nested structs flattened to `a.b`, a type that is no struct one leaf: `SpineListSlot.Fields`,
  `SpineBufferSlot.Fields`), which `SpineRows` turns into DATA's columns, so the existing table (paging, HEX, PLOT,
  changed rows lit, the code's inline value) serves both kinds; its line says the row type, rows, row bytes and `live` or
  `frame N (held)`. Kept on the CPU panel, not moved onto the Spine: DATA is one dock for canvas stacks and Spine worlds
  with the watch state, tabs and RESOURCES' ○ still CPU, and `ui.ui2d_table` has four fixed columns (`uint` id and three
  floats), not a row type's named, typed fields; DATA moves when the table can show those. Checked by GPU test
  (`SpineAskBufferGpuTests`: a list and a pool asked back as the frame left them) and plan tests (`SpineRowsTests`), and
  by shot: `gameplay_v6` with `gameplay_v6_start.clock` live and `songPick` (`MusicTrack`) held at frame 201;
  `misc/walk` with `exposure_adapt.adapted` live and `walkBinds` (`Bind`, 16 rows, signed `push`) paused then stepped to
  frame 156; a canvas stack (`Misc/ghost_trail`, `placed`) unchanged.
  Images, components and tags added 2026-12-19. **Images:** a watched `pool Surface` shows in DATA's image view.
  `SpineDataRead` asks through `IGpuBridge.AskSurface` (`SpineSurfaceReads`: copied after the frame, scaled down first
  when over 1280×720, taken once the fence is done; one ask out at a time, at most every 100 ms, once per held frame),
  and `image_view/view.xs` decodes the texels in the pool's own format; ◀ ▶ turn through a pool's images.
  **Components and tags:** IDE builds carry a step, `SpineKindRows`, that writes the asked window of a component's rows
  (entity id, then its words) into a list read back like any other; `SpineRows` gives them an `entity` column before the
  fields, a tag the `entity` column alone. ○ and WATCH now show for a Spine world's resources (before, only `--watch`
  worked). **Moving:** the table is a pooled list: the wheel moves by rows, ◀ ▶ by what fits, START and END to the ends,
  and each field is a column of its own width. Fixed on the way: a canvas stack's watched image showed blank (`measure`
  took the frame's number before `latch` compared it). Checked by GPU test (`SpineAskSurfaceGpuTests`,
  `SpineKindRowsGpuTests`), `SpineRowsTests`, `ScrollSystemTests`, and by shot: `misc/walk` with `frameLight` held,
  `sunShadow` (4 images, 2048×2048) and `frameBright` live, `envCube` turned to its second, `Transform` (75 entities)
  paged, to the end, wheeled, HEX and PLOT, `BoxSurface` (a tag); `misc/ui_wall`'s `WallLeaf` at the end of 284,449;
  `gameplay_v6` (it has no Surface pool) with `KeyBits`, and `DrawRect` through ○; canvas stacks `Misc/ghost_trail`
  (`placed`, `shown`) and `Misc/patterns` (`hi`). `XANADU_WHEEL=<frame>:<notches>` turns the wheel for such shots. Left:
  events and relations are not read; a component's rows follow the archetypes' order, not the ids' (seen to differ from run to run).
- ~~Not checked yet: the level editor running a stack.~~ Checked 2026-12-18: `Tools/LevelEditor` takes
  `--stack=<path>` (or module name; `HostStacks` in HostCore, shared with the game exe's `HostStack`, strips `Spine/`
  and `.xs` and compiles the module) and starts playing it in the viewport; `learn/scene` (scene file loaded with its
  boxes and links), `game/gameplay_v6` and `misc/walk` all render correctly. Found and fixed: resizing the viewport
  made SDL's texture allocator defragment memory and move pool textures to new Vulkan images, which left
  `SpineSurfaces`' bindless table pointing at destroyed images (walk crashed with device lost in `exposure_adapt`);
  `SpineSurfaces` now re-asks the bindless slots for every pool each frame, as `ListAddresses` already did for canvas
  textures.
- Not checked yet: the music's hush and resume by ear.
