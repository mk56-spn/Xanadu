# Overnight work

Working through `~/.cache/xanadu/scratch/overnight/tasks.md` on `claude/rate-mods`, going on from 729025ec. This section is for
resuming from cold.

> **From the user, 2026-12-24 06:30:** commit straight onto `claude/rate-mods` and make no other branches. Still no pushing and no
> merging into main. The task about behaviour and finding the way is dropped as too game dependent, so the list ends at 10, "If there
> is night left". Keep the engine parts general: a game's own needs belong in the game.

## Where it stands

- **Task 1, the fixed step: all built and checked**, on WIP commits: `learn.physics` and `repeat.grows` are the same in every condition (table below).
  `repeat.churn` runs at 0.8 s (it outgrows the 4.2 million relation rows by 1.5 s); its result is in `overnight-work/far.repeat.churn.<1|2>.out`,
  for the capitals in the table. Left: the full sweep (`sweep.sh`, `XSlang/Tests`, `Tests/`), shared with tasks 2 and 3.
- **Bug found and fixed:** `repeat.churn` lost the device (Xid 13, MMU fault). A stream's dropped events were still counted, so when it grew while its
  frame was held for relation room, the reader followed keys nobody had written. Dropped rows are taken off the count now (`SpineEvents.LostFn`), a
  stream grows to 524,288 rows, not 16,384, and `AStreamThatGrowsInAHeldFrameHoldsOnlyWhatItKept` fails without the fix. **Left:** the long
  `far.sh 0.8 21 repeat.churn` (running), for the capitals in the table.
- **Task 2, states: built**, on WIP commits: compiler (`XSlang/Frames/FrameStates.cs`), 14 tests plus `APausedWorldStandsStill`, `frame-lists.md` §7.2,
  the demo `learn/states`, the launcher on `state Screen` (all four screens seen in hidden shots, autoplay, no sound device). Left: its cost
  in `Tools/Bench` (`"stack": "learn/states"`), the sweep it shares with task 1.
- **Task 3, places: built, being checked.** `Slang/Tests/PlacesGpuTests` (6) pass, `isAlive(e)` is new in the language, and touch, physics, particles, shapes,
  lights and the demos are converted and compile. Render, physics and shapes looked the same before and after; the demo `learn/places` and `frame-lists.md` §7.3
  are done. Touch and particles look right too. Next: measure the cost with nothing else on the GPU (first numbers, disturbed: 14 M,
  140 M and 1.8 G thread-cycles for 1,000, 10,000 and 100,000 children, still or moving alike), make `CarryChildren` read less, then the sweep. The gizmo code
  in `SpinePreview.cs` answers a library that is gone: dead before tonight, left alone. The design: new library `engine.place` with `Position`, `Rotation` (quaternion) and `Scale`, always **in the world**, the
  only place components: `touch.Position/Rotation` and `mesh.Transform` go, every user is converted. A child follows its parent
  when it has `Local { position, scale, rotation }`: `place.Follow()` walks up from each such child (one dispatch, no order between
  levels, since roots and `Local`s are only read) and writes its world place. So readers never care about parents, and a world with no `Local`
  dispatches nothing. Physics: a body with `Local` is moved by its parent, one without moves freely. Changing parent keeps the `Local`;
  `place.keep` works out one that leaves it where it is. Blend: `place.Smooth` keeps the last step's place, and drawing reads `place.shown(e)`.
  Measure at 1,000, 10,000 and 100,000, still and moving, then decide whether unchanged ones need skipping.
- **Task 4, scenes at runtime: designed, not begun.** What exists (spine.md §9.4i): the generated step `xanaduScene` streams `.xscene` files in and out over many
  frames (`Slang/Spine/SpineScene*.cs`), the host serves it (`HostCore/SceneHostSession.cs`), a field is matched by name and type, and a system may call
  `sceneSave/sceneLoad/sceneInstance(file, id[, parent])`, but only with an indexed `SceneId`, whose library is gone, and nothing tells
  the game when it is done. Not checked yet: whether a frame-list file may declare `scene Cave = "levels/cave";` (frame lists use the word
  `scene` for a tree of values). To build: (1) library `engine.scene`: `SceneId`, load, unload, save, instance; the step sends `Loaded`, `Saved`
  and `Failed` as events and shows progress in a singleton. (2) Scenes in scenes through `instance`, with values given per use. (3) Saved games: numbered slots
  in the player's data folder through Storage, a version the game writes, `[Saved]` singletons too; a broken file is a `Failed` event. (4) Maps: cells of a
  grid, each a scene file; the GPU asks for those near a point and unloads those well behind it.

## Task 1: a game plays the same each time

`void FixedStep()` holds a game's rules and runs 240 times a second of game time, whatever the frame rate. How to use it is in
`Docs/xslang/frame-lists.md` §7.1. Demos: `learn/physics`, `learn/touch`, `learn/particles`, all on the step now.

**Measured on `learn/physics`** (a crate grabbed and thrown, two balls thrown, the bridge, 4 seconds), against one run at 240 fps:

| | Before | Now |
|---|---|---|
| 240, 60, 30, uneven fps, 0.4 s stalls, 3 frames in flight | 0 of 13 the same | 126 of 126 |
| three copies at once | 0 of 3 | 63 of 63 |
| a scene that spawns from many threads, all conditions | | CHURN |
| a scene that outgrows its tables, all conditions | | 147 of 147; 63 of 63 with three copies |

**What stood in the way, in the order found:** frame times decided how many contacts were searched for; input landed a frame at a time; ids
and rows went to whichever thread was first; a table that filled up dropped a step's work halfway; event counters began with whatever was
in memory; and last, **NVIDIA's driver compiles a program again some seconds into a run and then rounds differently**. That one parted
about half of all long runs. Step programs now forbid it the choice (`Slang/SpirvExact.cs`), which costs nothing measurable: 9.860
against 9.859 thousand million cycles a frame, summed over threads.

**The rope bridge** tore because of frame times: since every run ends as the same run does, it stands in all of them.

**Also tested:** a world put back from a snapshot plays on as it did the first time (`WorldRepeatGpuTests`), which is what rewind in the IDE and
tapes rest on. A snapshot that caught a world halfway through a held frame is taken again.

**Decisions:** 240 steps a second, up to 16 a frame, more than a second behind is dropped and counted. `time` and `dt` are the step's in a step.
`gameTime` is new, for looks that start from something a step wrote. Presses while the clock is paused are only the frame's.

**Slower than before:** physics and touch search for contacts every step, not every frame: the same at 240 fps, four times the work at 60 fps.

**Not done:** two things resting on one frame's last step are drawn where that step left them, not between steps (part of task 3). Other
GPUs. A loop that sends events counts as 4 a thread when room is asked for. A `float` sum over many threads rounds in the order they come.
