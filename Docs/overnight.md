# Overnight work

Working through `~/.cache/xanadu/scratch/overnight/tasks.md` on `claude/rate-mods`, going on from 729025ec. The list is
finished; **the report is at the end**, and what comes before it is the notes made on the way.

> **From the user, 2026-12-24 06:30:** commit straight onto `claude/rate-mods` and make no other branches. Still no pushing and no
> merging into main. The task about behaviour and finding the way is dropped as too game dependent, so the list ends at 10, "If there
> is night left". Keep the engine parts general: a game's own needs belong in the game.

## Where it stands

**Task 7 is finished**: at 11:48 `Slang/Tests` (1,147), `XSlang/Tests` (411) and `Tests/` (255) passed on it. **Task 8 (sound) is done**; the full sweep passes (Slang 1,155, XSlang 411, Tests 255, Audio 55). **Task 9 (changes and switches) is done**; the full sweep passes (Slang 1,189, XSlang 411, Tests 255). **Task 10** is as far as it goes tonight; the full sweep passes on the last commit (Slang 1,172, XSlang 381, Tests 254, UI 437, Core 35, GpuBridge 9; there are fewer because tests of deleted syntax went with it).

**Task 6 is finished**: at 11:24 `Slang/Tests` (1,138), `XSlang/Tests` (401) and `Tests/` (255) passed on it.

**Task 5 is finished** too: at 11:00 `Slang/Tests` (1,131), `XSlang/Tests` (401) and `Tests/` (255) passed on it.

**Tasks 1 to 4 are finished**: on 24 December at 10:50 all of `Slang/Tests` (1,110), `XSlang/Tests` (393), `Tests/` (255), `UI/Tests` (437), `Core/Tests` (35), `Audio/Tests` (42) and
`GpuBridge/Tests` (9) passed on their code.

- **Task 1, the fixed step: all built and checked**, on WIP commits: `learn.physics` and `repeat.grows` are the same in every condition (table below).
  `repeat.churn` runs at 0.8 s (it outgrows the 4.2 million relation rows by 1.5 s); its result is in `overnight-work/far.repeat.churn.<1|2>.out`,
  for the capitals in the table. The full sweep passes (below).
- **Bug found and fixed:** `repeat.churn` lost the device (Xid 13, MMU fault). A stream's dropped events were still counted, so when it grew while its
  frame was held for relation room, the reader followed keys nobody had written. Dropped rows are taken off the count now (`SpineEvents.LostFn`), a
  stream grows to 524,288 rows, not 16,384, and `AStreamThatGrowsInAHeldFrameHoldsOnlyWhatItKept` fails without the fix. The long check
  passes in every condition.
- **Task 2, states: built**, on WIP commits: compiler (`XSlang/Frames/FrameStates.cs`), 14 tests plus `APausedWorldStandsStill`, `frame-lists.md` §7.2,
  the demo `learn/states`, the launcher on `state Screen` (all four screens seen in hidden shots, autoplay, no sound device). The demo's whole frame is
  564 M thread-cycles, nearly all of it drawing.
- **Task 3, places: built, being checked.** `Slang/Tests/PlacesGpuTests` (6) pass, `isAlive(e)` is new in the language, and touch, physics, particles, shapes,
  lights and the demos are converted and compile. Render, physics and shapes looked the same before and after; the demo `learn/places` and `frame-lists.md` §7.3
  are done. Touch and particles look right too. Cost of `Follow`, alone on the GPU (RTX 4060 Laptop), thread-cycles a frame: 1,000 children 12.7 M,
  10,000 98.6 M, 100,000 2.08 G; the same still or moving (12.6 M, 96.0 M, 2.02 G); 100,000 entities without a `Local` cost nothing measurable.
  **Not done as asked:** unchanged children are worked out again. Reading a child's and its parent's places is the cost, so testing whether they moved costs what it
  would save; it needs to know what changed, which is task 9. Come back to it there. The gizmo code
  in `SpinePreview.cs` answers a library that is gone: dead before tonight, left alone. The design: new library `engine.place` with `Position`, `Rotation` (quaternion) and `Scale`, always **in the world**, the
  only place components: `touch.Position/Rotation` and `mesh.Transform` go, every user is converted. A child follows its parent
  when it has `Local { position, scale, rotation }`: `place.Follow()` walks up from each such child (one dispatch, no order between
  levels, since roots and `Local`s are only read) and writes its world place. So readers never care about parents, and a world with no `Local`
  dispatches nothing. Physics: a body with `Local` is moved by its parent, one without moves freely. Changing parent keeps the `Local`;
  `place.keep` works out one that leaves it where it is. Blend: `place.Smooth` keeps the last step's place, and drawing reads `place.shown(e)`.
  Measure at 1,000, 10,000 and 100,000, still and moving, then decide whether unchanged ones need skipping.
- **Task 4, scenes at runtime.** Done (`ScenesGpuTests`, with the host's own session): library `engine.scene` (`SceneId`, `load`, `loadUnder`, `unload`, `save`,
  `saveGame`, `loadGame`, `deleteGame`; events `Loaded`, `Saved`, `Unloaded`, `Failed`; singletons `Loading`, `Slots`). All asks go through one queue in the host
  (`HostCore/SceneHostSession.cs`) in the order asked; files are read and written off the frame (`SceneFileWork`); the host answers through inboxes
  (`SceneAnswers`). One word in the language, `sceneAsk(op, file, scene, value)`, replaces three. The file has a version of the game's own (format version 2).
  A stack's first scene file isn't loaded by itself any more: a game asks in `Start`. Slots are `user://saves/<stack>/slot<n>.xscene`, 32 a game.
  Decided: what a save keeps is entities with a `SceneId`; a singleton's values go in a component on such an entity.
  Scenes inside scenes with values per use (`XSlang/Frames/SceneUses.cs`; same file only; in the UI tab values can be changed, new uses are written in the code).
  Maps in cells: `engine.map`. Crossing one, the worst whole frame of 1,200 was 1.7 ms (2,000 things a cell) and 3.2 ms (10,000 a cell). On the way: the test harness
  leaked a fence a frame, which made a slow frame at every doubling and every GPU test slower (fixed; the game released its own). Demo `learn/saves` (looked at: right; saving and loading
  in it by hand not tried). Docs `frame-lists.md` §7.4. Closed.
- **Task 5, motions: built.** Library `engine.anim` and the `motion` block (`XSlang/Frames/FrameMotions.cs`, `MotionWriter.cs`), docs `frame-lists.md` §7.5, tests `MotionsGpuTests` (11), `MotionTests` (8).
  The winged character's idle is a motion and her own pose code is gone (before and after pictures match). Demo `learn/character`: the design's orbs that snap into a silhouette (four pictures
  looked at: run, dash, two strikes). `engine.songs` has `beatAt` and `rowToSeconds` now (`SongBeatsGpuTests`), for motions in beats. Cost: 1,000 players of 8 parts 123 M thread-cycles, 162 M
  all blending, about 80 M at rest. **For the user:** how the character moves (`./run.sh game --stack=learn/character`), as only still pictures were judged. Not done: motions of one player in
  two files don't go over one another; motions that add to what is there.
- **Task 6, cameras and skipping: built.** Library `engine.camera`, docs `frame-lists.md` §7.6, tests `CamerasGpuTests` (7), demo `learn/camera` (all three cameras looked at in pictures). `new_project/frame.xs` and
  `learn/places.xs` use it, and the winged character's own camera code is gone. **What was missing:** rectangles off the target were skipped already; meshes weren't and are now (800 spheres round the eye: 1.55 to 0.14 ms a frame;
  all in the picture: no difference that can be measured). **Decided:** shadows aren't skipped, as they come from rays through the shapes, so one out of view still throws a shadow into it. `Tools/Bench` can't
  time mesh stages, so those two numbers are whole frames of a temporary test. Not done: skipping the parts of a shape that is half in view. The path is there, but the song's route isn't put on it (that is the game's).
  **For the user:** how the cameras feel (`./run.sh game --stack=learn/camera`, keys 1 to 3, space shakes): only still pictures were judged, and the 3D ones only standing still.
- **Task 7, actions and choosing keys: built.** The `actions` block (`XSlang/Frames/FrameActions.cs`, `ActionWriter.cs`), libraries `engine.actions`, `engine.settings` (kept settings) and `ui.key_rows` (the screen), docs
  `frame-lists.md` §7.7, tests `ActionsGpuTests` (8), `SettingsGpuTests` (1), `ActionTests` (10), demo `learn/controls`. The launcher (F1 opens its keys) and AR Infinity use actions only; both, and their key lists, looked at in pictures.
  Cost: too little to measure; an open key screen about 1.6 M thread-cycles. **Bug found and fixed:** `[Saved]` on a field was accepted and saved nothing; it is an error now. **For the user:** choose keys by hand in `./run.sh game --stack=learn/controls`,
  start it again, and try a real pad (tests feed made-up pad values). Not done: key names on other keyboards than a US one, Escape as a choice, the UI library's own keys.
- **Task 8, sound: done.** Groups with volume, mute, filter and giving way (`lowerUnder`), sounds at an exact song time, crossfades (`engine.sound`), sounds that go on, with places and an ear (`engine.sources`); docs `frame-lists.md` §7.8.
  The native library gained voices by id, loops, fades, starts on a track's time and ducking. In the host `SpineSounds` is four types now (`SpineSounds`, `SpineMusic`, `SoundMixer`, `SourceVoices`), and song and effects share one engine.
  **Proof:** `Audio/Tests/MixerTests` (13) mixes without a device: levels, pan, fades and starts to the sample. `Slang/Tests/SoundsGpuTests` (8) runs whole worlds with up to 3 readbacks missed in a row: 190 sounds, each heard once, and song-time sounds
  on their exact sample. **Decided:** what goes on is an entity, not a number to keep: deleting it stops the sound, a motion fades it. **Changed for the ear:** the limiter now works on song and effects together; before, each had its own.
  **For the user (nothing was played out loud):** `./run.sh game --stack=learn/sounds`; then a song in the launcher and AR Infinity, whether hits and song are as loud as they were. Not done: a sound's pitch by speed (Doppler), echo.
- **Task 9, only what changed, and switching off: done.** `[Changed]` on a parameter, `[CanSwitch]` on a component or tag with `switchOff<T>(e)`, `switchOn<T>(e)`, `isOff<T>(e)`, and the same for an entity whole; docs `frame-lists.md` §7.9, demo `learn/changes`.
  **How:** a word a row beside the components (`SpineRowNotes`): when it was last written, or that it is off. A program that uses neither has no such words. `SpineWatchers` makes a watcher's test and row checks; `XSlang/Frames/FrameChanges` reads them from the code.
  **Proof:** `ChangesGpuTests` (30) and a third world in `WorldRepeatGpuTests`: the same on every run, at every frame time, side by side, and after a rewind.
  **Numbers** (M thread-cycles a frame at 100,000 things): work on all 1,215, on the 1 % written 180, on none 0. Turning 1 % on or off costs 1,690 by switch, 1,970 by tag with its playback; 10 %, 2,100 against 7,500. At 1,000 things 2.8 against 71.
  **Slower:** a system that writes a watched component costs twice as much at 1,000 things (4.6 against 2.2) and less at 100,000. `Tools/Bench` times playback now, which it left out before, so totals with it are higher than older ones.
  **Not used for transforms or the UI:** tried on children following their parents, slower up to 10,000 parents, so taken out again. The UI's layout is about 1 to 3 % of a frame.
  **Not done:** a save doesn't keep what is off.
- **Task 10a, marks for debugging: done.** `engine.debug` (`frame-lists.md` §7.10): lines, arrows, boxes, rings, dots, words and numbers from any system, in 2D and 3D, for a frame, a step or some
  seconds. Demo `learn/debug`, looked at in 2D and 3D pictures; 4 tests (`DebugMarksGpuTests`). Off, a call is one test, which doubled a system that does next to nothing (45 against 23 M cycles for 10,000
  things); behind `if (debug.Drawing.on)` in the list it costs nothing.
- **Task 10b, the old Spine syntax: gone.** All runtime and front-end tests are frame lists or deleted with what they tested (`after`, packages in
  the compiler, `list` storage, `where … between`, `[Stencil]`, `repeat`). `SpineBackend.Compile`, `SpineModules.CompileWithImports`, the package layer of
  `Analysis`, the Spine half of `SystemParser` and the lints only it reached are deleted, about 2,200 lines. The back end
  lost `repeat` rounds, ranges and stencil modes.
  **Found on the way:** (1) frame lists took a relation keyed by a field it doesn't have, an indexed component of an unusable type, and events named like
  the change events (`Added`, …): now errors. (2) The IDE's value map couldn't show a look's own variable; it now holds what the line sets,
  in a look or any function it calls (`ValueMap.Held`; compiled by a test, not looked at in the IDE).
- **Task 10c, limits of `frame-lists.md` §3: part done.** Shift and the wheel scroll sideways, and Page Up, Page Down, Home and End scroll what the
  pointer is over (`ui.ui2d`, `FrameScrollGpuTests`). Code that calls a `[Threads]` system gets an error that says why. The rest of the list stands.

## Task 1: a game plays the same each time

`void FixedStep()` holds a game's rules and runs 240 times a second of game time, whatever the frame rate. How to use it is in
`Docs/xslang/frame-lists.md` §7.1. Demos: `learn/physics`, `learn/touch`, `learn/particles`, all on the step now.

**Measured on `learn/physics`** (a crate grabbed and thrown, two balls thrown, the bridge, 4 seconds), against one run at 240 fps:

| | Before | Now |
|---|---|---|
| 240, 60, 30, uneven fps, 0.4 s stalls, 3 frames in flight | 0 of 13 the same | 126 of 126 |
| three copies at once | 0 of 3 | 63 of 63 |
| a scene that spawns from many threads, 0.8 s, all conditions | | 21 of 21 in each; 63 of 63 with three copies |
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

## Report, 24 December 2026

Everything is on `claude/rate-mods`, not pushed and not merged.

| Task | State | What it left out |
|---|---|---|
| 1. Fixed step, the same game each time | done | other GPUs and drivers not tried |
| 2. States and pause | done | |
| 3. Places (parents, 3D turning, scale) | done | children that didn't move are worked out again: testing for it cost more than it saved |
| 4. Scenes, saves, big maps | done | a save doesn't keep what is switched off |
| 5. Motions | done | motions that add to what is there; one player's motions in two files going over one another |
| 6. Cameras, skipping what is out of view | done | skipping parts of a shape half in view |
| 7. Actions, choosing keys | done | key names of other keyboards, Escape as a choice |
| 8. Sound | done, **never heard** | Doppler, echo; only the Linux library was rebuilt |
| 9. Only what changed, switching off | done | |
| Behaviour and finding the way | dropped at your word | |
| 10a. Marks for debugging | done | |
| 10b. Tests as frame lists, old syntax deleted | done | |
| 10c. The other limits (`frame-lists.md` §3) | **part done**: 2 limits, and the IDE's value map | the rest of that list, first of all events lost while their stream grows |

### Look at, listen to, play: most important first

All of it was judged from still pictures and tests. Nothing was played by hand and nothing was heard.

1. **Sound:** `./run.sh game --stack=learn/sounds`, then a song in the launcher and one in AR Infinity. Are hits and song as loud as they were? They share one limiter now.
2. **Keys:** `./run.sh game --stack=learn/controls`. Choose keys, start it again, and try a real pad. Then the launcher's key screen (F1) and AR Infinity's.
3. **Movement:** `--stack=learn/character` (run, dash, strikes) and `--stack=learn/camera` (keys 1 to 3, space shakes).
4. **Saving:** `--stack=learn/saves`: save, move things, load.
5. **The launcher's four screens,** and a song played through, as it runs on `state Screen` now.
6. **Smaller:** `learn/places`, `learn/states`, `learn/changes`, `learn/debug` (space turns the marks on and off), `learn/list` (Shift and the wheel, Page Up and Down), and the
   value map on a line inside a look in the shader IDE.

### Numbers

Million thread-cycles a frame on the RTX 4060 Laptop, unless it says otherwise.

| What | Cost |
|---|---|
| Children following parents: 1,000 / 10,000 / 100,000 | 12.7 / 98.6 / 2,080 |
| 1,000 players of 8 moving parts: playing / blending / at rest | 123 / 162 / about 80 |
| 100,000 things: work on all / on the 1 % written / on none | 1,215 / 180 / 0 |
| Turning 10 % of 100,000 on or off: switch / tag | 2,100 / 7,500 |
| 10,000 debug lines: made / placed / coloured | 165 / 107 / 383 |
| Crossing a map, the worst whole frame: 2,000 / 10,000 things a cell | 1.7 ms / 3.2 ms |
| 800 spheres round the eye, before and after skipping (whole frame) | 1.55 ms / 0.14 ms |

### What got slower

- A system that writes a watched component costs twice as much at 1,000 things (4.6 against 2.2), and less at 100,000.
- A debug mark's call in a system costs a test even when marks are off (45 against 23 for 10,000 things); behind `if (debug.Drawing.on)` in the list it is free.
- `Tools/Bench` totals are higher than older ones because it counts playback now. The work itself isn't slower.

### Decisions

- A game's own needs stay in the game: the song's camera route and combat rules aren't in the engine.
- `engine.place` holds the only place components, always in the world; a child has a `Local`.
- A save keeps entities with a `SceneId`. A singleton's values go in a component on such an entity.
- A sound that goes on is an entity: deleting it stops the sound.
- Shadows aren't skipped for what is out of view, since it still throws them into the picture.
- **Deleted with the old syntax, with no frame-list form:** `[Stencil]` draws, `where` over a range, `repeat … until`, and `after`. Nothing shipped used them.
- The names of the change events (`Added`, `Removed`, …) can't be used for anything of your own now.

### Found and fixed on the way

- A stream that grew in a held frame lost the device (`repeat.churn`).
- `[Saved]` on a field was accepted and saved nothing. It is an error now.
- The test harness leaked a fence a frame.
- Frame lists took a relation keyed by a field it doesn't have, and indexed components of types that can't be looked up. Both are errors now.

### Known and left

- `HostCore/Tools/ShaderEditing/SpinePreview.cs` still has gizmo code for a library that is gone.
- `ui/side_popup.xs` opens on the raw Tab key, not an action.
