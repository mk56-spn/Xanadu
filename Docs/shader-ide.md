# The shader IDE

Plan, 2026-11-30. The shader tool becomes a small IDE for render-graph stacks: compute first-class, the picture one
panel among several, shown when the stack has one. Nothing here is built yet.

## Why

The tool was shaped around one kind of stack: a `shade` on a 16:9 quad. Everything is arranged around that picture:

- **The preview always takes the right column**, and the clips, values and key guide hang under it
  (`ShaderToolApp.Build`, `ShaderCodeEditor` ctor). A compute-only stack (`Engine/canvas`, `Engine/timeline`,
  `Lab/flood_rounds`, `Lab/chess`, the sort and BVH schedules) gets a square that shows nothing useful, and no
  room for what it does have: lists, counters, timings.
- **What compute makes can't be seen.** A list's contents, a `Stored` value, a `Gathered` count or an image the graph
  keeps are only visible if the author writes a draw for them, or adds `[Reported]` and reads a log. `GraphReports`,
  the probe ring (`RecordProbes`) and `xanadu.cycles` laps exist, but nothing in the tool shows them as data.
- **No inputs for hosted stacks.** A `[Host]` list is empty in the tool, so `Engine/canvas` and `Engine/timeline`
  can't run there at all: they're edited blind and tested in the exe that hosts them.
- **No run control.** The clock is the clip timeline's. No pause of the graph, no single frame, no reset of kept
  state (`Stored`, `[History]`, `Lives`), no "run to this pass".
- **Perf lives elsewhere.** Per-pass GPU times, cycles and pipeline stats print to a log (`XANADU_GPU_TIMES=1`,
  `XANADU_GPU_STATS=1`, Docs/host.md §5.10); the code never sees them.
- **The code side is a text box, not an editor.** No find, no find-in-stack, no go-to-symbol, no outline, no split,
  no view of what `[Each]`, `[System]`, blocks and `present` lowered into.
- **GRAPH replaces the code** (`ShowsGraph` hides the text editor) instead of sitting beside it.
- **The shell breaks house rules.** The app reads the pointer outside UI (`#pragma warning disable RS0030`,
  `ToolFrame`), finds presses by diffing a `Pressed` tag into a `HashSet` (`Clicked`), and the editor is C# objects
  wired by events and delegates (`SaveRequested`, `Jump`, `Compiling`, `Func<Handle, IEditorPreview>`), not entities
  and signals. `ShaderCodeEditor` (559), `SlangEditorHost` (534) and `ClipTimeline` (432) are held over the line cap
  in `LineCap.txt`.

The rework fixes all of it in one move: an animator-style shell, every part an ECS entity, the graph's resources as
first-class things you can open, watch, feed and time.

## Principles

1. **The plan is the source of truth.** What the IDE shows (passes, resources, what reads and writes what) comes from
   `GraphPlan` / `StackGraph.Of`, the same plan the renderer runs (render-graph.md rule 1). No second parser.
2. **Editor-only features are graph features.** Watching a list, stepping to a pass, GPU print, fixtures: each is a
   lowering or a runner option, shown on the board like probes are. No side path around the graph
  , no CPU cheat.
3. **Custom-drawn views are stacks.** The data table, the image viewer, plots and the perf lanes are stacks under
   `Assets/Shaders/Editor/` fed by the IDE, as `probe_lanes` and `graph_board` already are
  .
4. **ECS all the way.** The workspace, documents, panels, resources and the selection are entities; intents are
   signals; "which one" is a link. The IDE is the first tool built that way from the start, not converted after.
5. **Containers only.** The shell is a spec tree; no `EditorShell.Compute` rects, no hand-placed boxes.
6. **The square shows when applicable.** It is a panel like the others, present when the stack draws something.

## The shell

Same bones as the animator so the hands know it (EditorShellMetrics: 44 header, 64 strip, 276 side panel):

```
┌ header ─────────────────────────────────────────────────────────────────────────────┐
│ [Lab/particles •] ↶ ↷   ▶ ❚❚ ⏭ ⟲  frame 1832 · 0.41 ms     FILE  VIEW  RUN  ⚙        │
├──┬──────────────┬──────────────────────────────────────────┬────────────────────────┤
│▣ │ EXPLORER     │ build.slang │ shade.slang │ xanadu/store  │  PREVIEW (16:9)        │
│⌕ │ ▾ particles  │──────────────────────────────────────────│  shown when it draws   │
│≡ │   build      │  [Pass(over: pool.n)]          0.031 ms  │                        │
│◇ │   shade      │  void blow(uint i) {          ◂ gutter   │────────────────────────│
│▦ │ ▾ resources  │      …                          timings  │  INSPECTOR             │
│⏱ │   pool  1832 │                                          │  what the selection is │
│✓ │   field r32f │                                          │  (pass, list, value)   │
│  │ ▸ library    │                                          │                        │
├──┴──────────────┴──────────────────────────────────────────┴────────────────────────┤
│ PROBLEMS · OUTPUT · DATA · CLIPS · PERF · TESTS                          footer dock │
└─────────────────────────────────────────────────────────────────────────────────────┘
```

- **Header:** the stack's name box (unsaved dot), undo/redo, the run controls (below), a live frame counter and the
  stack's GPU total, then FILE (new, open, save, save all, revert, rename, delete), VIEW (panels, overlays:
  TRIANGLES, UV), RUN (step, reset, run N frames, fixture, capture), settings.
- **Tool strip** (activity bar): EXPLORER, SEARCH, OUTLINE, GRAPH, RESOURCES, PERF, TESTS. Each opens its panel in
  the left side panel; the active one is bright blue.
- **Left panel:** the strip's pick; EXPLORER by default (below). The thumbnail grid stays as a FILE → BROWSE
  overlay.
- **Centre:** editor groups (below). GRAPH can open as a tab in any group (beside the code, not instead of it) or in
  the footer.
- **Right panel:** the PREVIEW on top when it applies, the INSPECTOR under it (or the whole height when there is no
  preview).
- **Footer dock:** tabbed bottom panels: PROBLEMS, OUTPUT (compile log, GPU prints, reports), DATA (watched
  resources), CLIPS (today's clip timeline), PERF, TESTS.

### When the square shows

From the last compile's plan:

| Stack | Right panel | Opens on |
|---|---|---|
| Draws onto `frame` (any exit, `present`, shade-only) | PREVIEW + INSPECTOR | code + preview, as today |
| Draws only into its own images | INSPECTOR; the images open in DATA | the first image in the image viewer |
| Compute only (no draw) | INSPECTOR full height | DATA on its first written list |
| Library module | INSPECTOR (who imports it) | code; the importing stack it was opened from keeps previewing |

A pin on the preview header keeps it shown regardless. A stack that gains a draw while typing grows the square on
the next good compile; one that loses it keeps the square, greyed, until the next pick (no flicker while typing).

### The explorer

Today's FILES column (`FileColumn`) is one stack's files. The explorer is the whole workspace in one tree, the side
menu every IDE has:

```
EXPLORER                    ⊕ ▤ ⌕
▾ Shaders
  ▾ Engine
    ▸ canvas            ⚠2
    ▾ timeline          ●       ← the open stack
        marks.slang
        pick.slang      •       ← unsaved
        fixture.slang
  ▸ Game
  ▸ Lab
  ▾ Learn
    ▸ fire
  ▸ Misc
▾ Library
  ▸ xanadu
  ▸ ui
  ▸ rhythm
▸ Docs shaders
```

- **Three kinds of row:** folders, stacks (a folder holding `.slang` files, `ShaderStack.IsStack`; expands to its
  files and their own folders, as today) and files. A stack's icon says what it is (draws, images, compute,
  hosted) from its last plan.
- **Roots:** `Assets/Shaders` (every stack, any depth), the library (its modules, read-only until asked as today),
  `Assets/DocShaders` (hidden unless asked).
- **Actions:** new folder, new stack (from a template list: shade, compute, pool, mesh, hosted with fixture),
  new file, rename (F2, in place), delete (asked), duplicate, drag to move a file between folders of its stack or a
  stack between folders, reveal the open stack. Right-click menu and header buttons for each. Moving or renaming a
  stack lists where it's named by path (materials, `CommonShaders`, other stacks' node calls) before doing it.
- **Marks:** unsaved dot per file, rolled up to its stack and folders; problem count per stack; the open stack lit;
  a stack's still on hover (from `ShaderStills`).
- **Filter** box at the top: types narrow the tree to matching names, folders opening as needed.
- **Open state is kept:** which folders are open, the scroll, per user.
- The disk side moves into Storage (`Storage/Shaders/ShaderStackFolders` grows into the store that lists, reads,
  writes, moves and deletes stacks); `Tools/Shaders/ShaderFiles` goes. The explorer never touches a path itself.

### Splits and drags

Like any IDE:

- **Editor groups:** the centre splits side by side (and top/bottom), up to three groups. Drag a tab to a group's
  edge to split, onto another group to move it; Ctrl+\ splits the current tab. Each group has its own tabs and
  caret; the same document in two groups shares one text.
- **Every boundary drags:** the left panel, the right panel, the footer, the preview/inspector line, between groups.
  Each has a minimum and snaps shut past it (the panel collapses; its strip button brings it back). Double-click a
  divider for its default.
- **Sizes are kept** per user with the open tabs and groups (the workspace file, stage A).
- The preview stays 16:9 inside whatever its panel is given.
- The animator and level editor get the same drags for free once they move onto the shell spec, if wanted.

## The model (ECS)

Components are data shapes named for the data; what they're about comes from tags and links.

- **Workspace** — one entity, tag `ShaderWorkspace`. Children (entity tree): the explorer's roots.
- **Folder** — `FilePath`, tag `Folder`, `Open` tag when unfolded. Children: folders and stacks. The explorer's tree
  is this entity tree drawn by the UI tree control; nothing else holds the hierarchy.
- **Stack** — `FilePath` (folder), `Open` tag on the one being edited, tag per kind from the plan (`DrawsFrame`, `DrawsImages`, `ComputeOnly`,
  `LibraryModule`, `Hosted` when it has `[Host]` lists), `Dirty` tag. Children: its documents and its resources.
- **Document** — a file's text: `FilePath`, the text buffer and history (today's `Tab` record), `ReadOnly` tag,
  `Dirty` tag, `Scroll`. A library module is a document whose stack is the library.
- **Resource** — one per planned list, stored value, block part and image, made from the plan after each good
  compile and kept by name across compiles (so a watch survives typing): `Name`, `ResourceShape` (format / element
  type and size), `Life` (kept, cached, history, shared), links to the passes that read and write it.
- **Pass** — one per plan node: `NodeKind`, threads/groups, the source place (`SourcePlace`: document link, line,
  column), its last GPU time (`GpuMs`, `Cycles`).
- **Selection** — one `Selected` link on the workspace pointing at a pass, resource, document place or uniform.
  Code, graph, explorer, DATA and INSPECTOR all follow it: caret into a `[Pass]` selects that pass; clicking a box
  on the board puts the caret on its declaration; clicking a list in RESOURCES shows it in DATA.
- **Panels** — a `Panel` per region with a `Hidden` driven through `UiLayout.SetHidden`; the strip's buttons are
  `Toggle`s.

Intents are signals on the workspace or the subject: `OpenStack`, `OpenDocument(place)`, `Save`, `SaveAll`,
`Revert`, `Run`, `Pause`, `Step(frames)`, `StepToPass(pass)`, `ResetState`, `Watch(resource)`, `Unwatch`,
`UseFixture(fixture)`, `Capture`, `RunTests`. Handled by the system that owns the subject (`AddSignalHandler`).

What stays objects: the compile worker (a `Task` off the frame), Slang analysis (`SlangHints`, completions, lint) and
the GPU side (materials, the runner). They hang off the entities, they don't own the flow.

`ShaderCodeEditor`'s pieces become systems in the order the frame needs them: follow layout → text editor events
(already signals, `SlangEditorSignals`) → compile settle → plan refresh (resources, passes) → reports in → views
(data, perf, clips) → chrome. `ToolFrame` and the pointer pragma go: every press is a UI control's.

**Where it lives (D5, agreed with "it will ship with the game"):** everything the IDE is (components, systems,
layouts) lives in one library folder the game can reference, `HostCore/Tools/ShaderEditing` today (moved to its own
`Ide/` folder under HostCore if it outgrows it). `Tools/Shaders` shrinks to a thin exe: make a window, put a workspace
in it. The docs overlay embeds a workspace with one stack and the shell switched off, not a second code path. One day
the game opens the same workspace in-game; nothing here is verified for that yet, but nothing assumes the tool exe
either: no `Tools/` reference from the IDE, disk only through Storage, input only through UI.
Reusable pieces (D4) go in `UI/`; only what knows shaders stays in the IDE.

## Feature areas

### 1. Run control

- ▶ / ❚❚ / ⏭ (one frame) / ⟲ (reset) in the header; `Space` with the code unfocused, `F5`, `F6`, `F10`.
- **Paused** means the graph doesn't run: the last frame's images stay up and the material keeps its kept state.
  Today the runner runs every frame; pausing is a runner option per material (`CanvasMaterial.Paused`, the exit draws
  still present the last images).
- **Reset** drops a material's kept state (`Stored`, histories, `Lives`, caches) as a new compile does, without
  compiling.
- **Run N frames** (RUN → 60 / 600 / custom) runs them as fast as the GPU goes with the clock stepped by the fixed
  delta, then pauses: for "what is the pool like after 10 s".
- The clip timeline's clock and the run clock become one: the header shows the frame, CLIPS scrubs it for stacks
  that read clips. Scrubbing a stack with kept state can't go backwards honestly; scrubbing back resets and re-runs
  to the time (cheap for small stacks; refused with a note past a cost).
- Seeded randomness: a workspace seed uniform the library's random reads by default, so a reset replays the same.

### 2. Resources: see what the GPU made

- **RESOURCES** panel: every list, stored value, block part and image of the plan with its shape and life, its
  live size or count (`Gathered`, `Lives` living, `Commands` used) and who writes it.
- **Watch** any of them (eye toggle, or `Watch` from the code's right-click on a name). Watching is a lowering, like
  probes: the editor's compile adds a `[Reported]` copy pass for each watched name at the end of `graph()`, sized to a
  window the DATA view asks for (rows `a..b`), so the stack's own code is untouched and the board shows the copy.
  Nothing is added for unwatched names. Reports arrive ~2 frames late (GraphReports); paused, they settle.
- **DATA** views, each a stack under `Assets/Shaders/Editor/` fed the reported bytes:
  - **table** for a list of structs: one column per field from Slang reflection, scrolled on the GPU (virtual rows),
    vectors split, `uint` as hex on request, changed cells lit for a frame; row index follows the selection.
  - **plot** for numbers: a `List<float>` as a line or histogram, `float2`/`float3` as points (with a box fit),
    a `Stored<T>` over time as a lane (the record ring is already there).
  - **image viewer** for images: channel isolate (R/G/B/A), range remap (auto min/max, read on the GPU), `uint` ids
    as false colour, depth as a ramp, zoom to texels with the value under the pointer in the inspector, history
    images side by side (this frame | last).
- **Inline values:** a declaration's live count or value as an inlay in the code (`Lives<Spark> sparks;  1832 alive`),
  for watched names.

### 3. Compute debugging

- **Run to pass:** on the board or the code's gutter, ⏭ on a pass runs the frame's plan up to and including it
  (a prefix of the lowered schedule; the runner takes a node limit), then pauses with every resource as it stood
  there. Step forward a node at a time; the board marks where the frame stopped.
- **Snapshots between nodes:** with a pass picked, DATA shows a watched resource before and after it (two report
  copies around that node) and the table marks what changed.
- **GPU print:** `print(fmt, values…)` in any pass or shade (a library function in a new `debug` library, so names
  don't fight,) writes into a reported ring with its source place; OUTPUT shows the lines,
  each a link back to its call. In the game the calls compile to nothing unless the game's debug switch is on
  (a terminal command), so the same stacks report in-game the day the IDE ships there. A thread filter
  (`print.only(i == 17)`, or "the thread under the pointer" for pixels) keeps it readable.
- **GPU checks:** `check(cond, "what went wrong")` reports the first failing thread per call site per frame (its
  `i` / pixel and the values given): out-of-range indices, NaNs, counts past a size. Shown as problems on their line
  while they fire. This is where the "no bounds checks yet" of gets a home: a checked build
  the IDE turns on.
- **Thread inspector (later):** pick a thread (`i`, or a pixel on the preview) and see that thread's prints and
  checks only.

### 4. Inputs: fixtures and captures

A hosted stack needs inputs. Two ways in:

- **Fixtures written in Slang.** A file `fixture.slang` in the stack (or several, `fixture_*.slang`) holds
  `[Fixture] void name()` schedules of `[Pass]`es that fill the `[Host]` lists, compiled only in the IDE. Picking
  a fixture (RUN → fixture) runs it once into the material's host lists, then the stack runs as in the exe. No C#,
  no data files to maintain: `Engine/timeline` gets a fixture laying out 40 marks; `Engine/canvas` a fixture building
  a small tree. **Decision D3.**
- **Captures from a running exe.** A key in any host exe (in the F-band of `DebugKeys`) writes every hosted list of
  every live material, with its values and textures named, into `user://captures/<stack>-<n>.xgc` (a versioned binary
  format,, owned by a Storage store). The IDE opens a capture as a fixture: the canvas stack
  exactly as the docs page fed it. That turns "it's wrong in the game" into a file you can open and step through.

### 5. Perf in place

- Every node is already a named GPU scope; the IDE reads `GpuTimes` for its own materials and puts each pass's ms
  and cycles **in the gutter** beside its declaration, and on its board box (heat-coloured). A total in the header.
- **PERF** dock: per-pass lanes over the last 256 frames (a stack, as probe lanes are), fragment / compute
  invocations, and the driver's pipeline stats per pass on hover (registers, local and shared memory, binary size).
- `xanadu.cycles` laps show as gutter marks on the line of each `Lap`, no log reading.
- Compare: pin a run's timings, edit, see the delta per pass (green / red). That's the loop the 11-29 perf push did
  by hand.

### 6. The editor proper

All of these are UI library features first; **permission needed, D4.**

- **Find / replace** in the open document (Ctrl+F, Ctrl+H), case and whole-word, regex later.
- **Find in stack / library** (Ctrl+Shift+F) into a results list in the SEARCH panel.
- **Go to symbol** (Ctrl+T) over the stack's passes, draws, lists, blocks, structs, functions and uniforms; **go to
  file** (Ctrl+P); one fuzzy **command palette** (Ctrl+Shift+P) over every command, which is also where the menus'
  items come from.
- **OUTLINE** panel: the stack's top-level declarations grouped by what they are (graph, passes, draws, resources,
  types, values), each coloured as the explorer colours roles today (`StackFileLooks`).
- **Split editor:** two documents side by side (`build.slang` | `shade.slang`), or a library module beside the code
  using it.
- **Peek** (Alt+F12): a library declaration in a box under the line instead of a new tab.
- **Lowered view:** a read-only tab showing the stack as compiled after every lowering (`[System]`, `[Each]`,
  blocks, `present`, probes, the IDE's own watches), lines mapped back to the source, so "what did `[Each]` turn into"
  has an answer.
- **Local history:** each good compile is kept (in memory, per stack); a dropdown on the status bar steps back to any
  of them, and a diff gutter marks lines changed since the file on disk.
- **Breadcrumbs** over the code: file › function / pass the caret is in.

### 7. Tests on the GPU

- `[Test] void name()` schedules in a `tests.slang` of a stack or a library module: run a fixture, run passes,
  `expect(...)` (the `debug` library's check, failing the test instead of reporting). A test is graph code like the
  rest, lowered into its own plan.
- **TESTS** panel: every test of the open stack and of the library modules it imports, run on demand (and on save,
  optionally), failures linked to the `expect` line with the values.
- `dotnet test Slang/Tests` gains one test that runs every `[Test]` it finds headless, so `xanadu.sort`,
  `xanadu.bvh`, `Pool`, `Lives` and the canvas layout get regression tests in their own language. Logic checks only,
  never pixels.

### 8. The unified view (added 11-30, not yet staged)

A stack alone on a quad is a material editor. A render graph aimed at total power is about many materials in one
frame: `[Shared]` lists and images between stacks, the post list, images drawn by one and sampled by another. The
unified view is a scene those stacks live in, seen and edited together.

- **The scene is a sandbox Xif** (decided 11-30): a small Xif saved with the stack, the way a fixture is, holding the
  items that use it and their neighbours. Not the real levels yet.
- **The square becomes a viewport onto it**, drawn the way the game draws Xifs (on the graph, `XifBatch`); the quad stays the
  default for a stack with no sandbox.
- **Selection crosses over:** a node picked in the viewport opens its stack in the code and its modules' values in
  the INSPECTOR; the explorer gets the scene tree as a second root.
- **A frame view beside GRAPH:** every material in the scene in the renderer's order, `[Shared]` resources as edges
  between stacks, from the plans the renderer already makes (`StackGraph` per material, `SharedUse`).
- **Later, the other way round:** the Xif / level editor docks the same IDE panels (D5: the IDE is a library).

**Settled 11-30: the Xif is the document, the graph is the engine.** In the user's words, the graph is "GPU programs
you can attach to a Xif". The Xif holds what exists, where, and what it carries, and is what is saved and opened; a
stack is a program a Xif node runs on the GPU, however much it does there. The sandbox Xif is the root of a
workspace; the IDE is a lens on it.

### 9. Live shape editing (added 11-30, stage K)

**Goal:** the preview is a canvas you draw on as much as a picture you look at. Everything a shader makes out of
`xanadu.shape`, `xanadu.prims` and the paint calls can be picked, dragged, created, combined and animated on the
preview, and every gesture lands in the code as the text a person would have written. The code stays the document;
the canvas is a second way of typing it.

**Where it stands (11-26 / 11-29):** handles from `/// @handle` tags (22 tags: radius, size, half, corner, point on
constructors; move, turn, scale on placement; MIRROR X/Y flags), the caret's shape shows its grips, any placed
shape's body can be pressed and moved, drags preview through the lifted variant (`SlangDragLift`, `DragPreview`) and
write on release. The limits that shape this plan:

- **Placement is worked out on the CPU** from the chain (`ShapePlacement`), assuming the shape is measured from the
  preview's centre: panel shaders, `anchor`, `canvas` offsets, `[Draw]` copies and anything after the camera put
  handles in the wrong place, and a placement the CPU can't evaluate gets none.
- **Only literals drag.** A worked-out value (`size * 2`, `base + float2(0, 40)`, `sin(time) * 30`) has no handle.
- **Only chains written in one expression are followed.** `let c = Circle(40); c.move(…);` across statements,
  shapes passed to functions, shapes made in loops: no handles.
- **Joins, combinators and most constructors carry no tags:** no blend grip, no repeat count, no arc gap, no star
  sharpness, no `Outline` / `Polyline` points.
- **No creation, no selection of more than one, no snapping, no numbers typed while dragging, no structure view.**
- Real mouse drags were never tried by hand (only unit tests and shots).

#### K1. The GPU says where a shape is (foundation)

Handles sit where the GPU drew the shape, not where the CPU guesses. A lowering, like watches and probes, gives
every shape expression the IDE found a **site id** (its source span) and, in the edit-time compile only, wraps the
draw call (`filled`, `stroked`, `paint`, …) to append `(site, placement, the shape's tagged parameters, the
pixel→preview transform at that call)` into a `[Reported]` list, once per site per frame (first thread wins; a
`[Draw]` copy or loop iteration reports per instance up to a cap). `PreviewHandles` reads that list instead of
`ShapePlacement`.

- Fixes in one go: panel shaders off-centre, anchors, `canvas` offsets, the camera, `deform`ed quads (the reported
  transform includes the vertex stage), item copies, shapes inside functions and loops.
- **Instances:** a shape drawn many times (a loop, `repeated`, `tiled`, a `[Draw]` with copies) reports each
  instance; one is the "live" instance (nearest the pointer), the others draw ghost outlines.
- **GPU picking:** a pick pass evaluates every reported site's distance at the pointer and writes the nearest leaf
  (inside a join, the operand, not the join) with its depth in the paint order. Hover outlines what a click would
  pick; Alt+click cycles through what's under the pointer.
- `ShapePlacement` stays only as the drag's predictor between reports (the lifted variant already draws the truth).

#### K2. Every shape and every step has handles

The tag vocabulary grows so each library shape and combinator says what it can be dragged by. New kinds, each a
grip look drawn by the handle stack (K9):

| Kind | Grip | Used by |
|---|---|---|
| `angle` | a dial arc round the centre, drag round | `Arc` gap, `Pie` angle, `swirled` turns, `rotated` (already `turn`) |
| `count` | − / + in the step strip (discrete, per the stepper rule) and a ring of dots to drag | `Polygon` sides, `Star` points, `repeated` count, `tiled` count |
| `width` | a band either side of the edge, drag across it | `hollowed`, `stroked`, `outlined`, `feathered`, `haloed`, `Line` width, `TaperedLine` ends |
| `blend` | a shaded seam where two operands meet, drag out of it | `melted`, `meltedAnd`, `meltedMinus` |
| `offset` (along an axis) | an arrow on the axis | `grown` / `shrunk`, `elongated`, `Moon` bite offset, `Vesica` offset, `Parallelogram` skew |
| `ratio` | a slider-like grip on an arm, 0..1 | `Star` sharpness, `Egg` tip, `Squircle` power |
| `ring` | a circle at the radius, drag in and out | `repeated` radius |
| `spacing` | a cell drawn beside the shape, drag its corner | `tiled` spacing |
| `points` | every point a dot; click an edge to add one, Delete to drop one | `Outline`, `Polyline` |
| `soft` | a faint outer band | `filled` soft, shadows |

Every constructor in §4 and every row of §6 gets its tag lines; `Docs/shaders.md` §16 lists the kinds. A
`SlangHandleTags` test fails for any public `IShape` or combinator with a tagged-able parameter and no tag.

#### K3. Dragging what isn't a literal

- **Solve for a literal.** For a worked-out value, the IDE finds the literals (and tuned uniforms) the value
  depends on, picks the one nearest the drag's meaning (the last literal of the innermost expression, or the one
  under the caret), and solves for it numerically on the lifted variant: the lift already makes every draggable
  number a hidden uniform, so a few finite-difference steps per pointer move find the value that puts the grip
  under the pointer. `size * 2` drags `size`'s literal; `base + float2(0, 40)` drags the `40`s. The hover says what
  will change ("drags 40 in `base + float2(0, 40)`").
- **Shapes across statements and functions.** `SlangShapeChains` follows a variable from its `let` / declaration
  through in-place steps (`c.move(…)`, `c = c.rotated(…)`) and into calls of the stack's own functions (the
  argument's span is the site). A drag on a step written in a later statement rewrites that statement.
- **Loops.** A shape inside `for (i …)` has one site and many instances (K1). Dragging an instance edits the
  expression in a way that moves *that* instance: the term that doesn't depend on `i` by default, the `i`
  coefficient with Shift (spacing the whole row out). The ghosts show the whole row moving live.
- **Time and clips.** A value that depends on `time` or a clip has two drags, each its own key binding (user,
  11-30: "make bindings for both"): **edit the base** (the motion keeps playing round it) and **write a key** on
  the clip at the playhead (`xanadu.anim`, shown on CLIPS); a value with no clip yet gets one made (`clip.at(…)` with
  two keys) on the first keyed drag. A KEY toggle in the strip swaps which of the two a plain drag does. The motion path draws as a dotted trail of the placement over the clip's length, and its key
  points drag in place.

#### K4. Selection and gestures

- **Many at once:** Shift+click adds, a drag on empty canvas box-selects; the selection is a tag on the shape
  entities (K8). Move / turn / scale act on all round their shared centre, one undo step, each shape's text
  rewritten.
- **Snapping** (on by default, Ctrl holds it off): whole pixels, the 15° turn steps, other shapes' centres, edges
  and bounding boxes (smart guides drawn while they hold), the preview's anchor points, a grid (VIEW → GRID, size in
  the strip). Snaps prefer values the code would read well (`40`, not `39.7`).
- **Constraints:** Shift locks a move to an axis or a size to its proportions; Alt sizes about the centre (as
  shapes are) or from the opposite edge (moving the centre to match).
- **Typed values, Blender's way:** while a grip is held, typing a number (`20`, `-4.5`, `*2`, `x 30`) sets it
  exactly; Enter keeps, Esc cancels the whole drag. With no drag, G / R / S start move / turn / scale from the
  pointer, X / Y lock an axis.
- **Nudge:** arrows move the selection a pixel, Shift+arrows ten.
- **Measure:** hold M over the canvas for distances between the selection's edges and the shape under the pointer.
- **Edit commands on the canvas:** Ctrl+D duplicates (the shape's declaration copied below with a new name, its
  draw call copied after), Delete removes the shape and its draw, `[` / `]` move its draw call earlier or later in
  the paint order, Ctrl+G joins the selection with `or`.

#### K5. Making shapes from the canvas

- **SHAPES palette:** a column along the preview's left edge (decided 11-30) of every library shape as an icon,
  drawn by a stack from the library's own SDFs, so a new library shape is in the palette with no icon to draw.
- **Draw to create:** pick a shape, drag on the preview: a box from corner to corner, a circle from centre out, a
  line end to end, a star by centre then radius. On release the code gains
  `let box2 = Box(float2(120, 80), 0).moved(float2(-40, 12));` and a draw call (`c.paint(box2, colour)` in a
  `paint` chain, else `filled` mixed in like its neighbours), placed after the caret's statement or at the end of the
  painting, following how the shader already draws (the IDE reads the nearest paint call's shape). Names are the kind
  plus a number, then renamable in place (F2, existing `InPlaceRename`).
- **Pen:** for `Outline`, `Polyline` and `Arch`: click points, drag for a curve's control, Enter closes. Each point
  is a `.added(…)` / `o.add(…)` line.
- **Boolean from the canvas:** with two selected, OR / AND / MINUS / MELT / XOR in the strip rewrite them into one
  join (`a.meltedMinus(b, 8)`), the second's draw call dropped. A join's operands can be pulled back out (UNJOIN).
- **Steps from the canvas:** the switch strip becomes a **step strip**: every step of the selected chain as a chip
  (MOVE, TURN, REPEAT ×8, MIRROR X, HOLLOW 6…) in chain order; drag chips to reorder, a chip's dot turns the step
  off (taken out of the text; the chip stays, greyed, and puts it back as written; decision 3), `+` adds any step from a
  list built from the tags. Flags keep their bright-blue-when-on look.

#### K6. Seeing what you edit

All drawn by the handle stack (K9), over the preview through the camera:

- The selection's **outline and bounding box**; other shapes' outlines faint while a shape is held (so alignment is
  visible on busy pictures); the hovered pick bright.
- **Operands of joins** ghosted: a `minus` shows the cut-away shape dashed, a `melt` shades its blend zone.
- **The distance field** of the selection on request (VIEW → FIELD: contour lines and the zero edge, `shown` from §7),
  for tuning `grown`, `haloed`, soft edges.
- **Isolate:** H hides the selection's draw, Shift+H shows only it (an edit-time lowering skipping draw calls, the
  text untouched); a SOLO badge on the preview while anything is isolated.
- **Onion skin** for animated shapes: N past and future placements over the clip, faint.
- A **readout** by the grip while dragging: the value being written (`radius 64`, `turn 0.52 (30°)`, `x 120 y -40`).

#### K7. The INSPECTOR and SHAPES panel

- **SHAPES** (tool strip): the shape tree of the open stack from its sites: each declared shape, its joins as nodes
  with operands under them, its steps as leaves; a draw call is a row too, in paint order. Click selects (caret
  follows), drag reorders paint order or drops a shape into a join, eye hides (the isolate lowering), F2 renames.
- **INSPECTOR, a shape picked:** its constructor parameters and steps as rows, sliders for continuous values and
  − / + for discrete ones (the stepper rule), angles in degrees shown, radians written; a paint's colour as a swatch
  opening the colour picker (writes the literal, or the theme role if it was one); the same "drags 40 in …" note for
  worked-out values. Every row edit is the same text rewrite as a grip.

#### K8. The model (ECS)

- **Site** entities, one per shape expression in the last compile (`SourceSpan`, a `ShapeKind` link to the tag set
  entity for its type), under the document in the tree; **step** entities as their children in chain order;
  **instance** data is the reported list, not entities.
- **Grip** entities (existing `UiGrip`) are children of the selected sites, made from the tags, one per kind; the
  drag is the grip's own signals. `Selected` and `Hovered` are tags; `Isolated` / `HiddenInPreview` tags drive the
  lowering.
- Gestures emit typed signals on the site (`MoveShape`, `SetShapeValue`, `JoinShapes`, `AddStep`, `CreateShape`,
  …); one handler owns the text rewrite and the undo step. No envelope command, no string ids: the site link is
  "which one".
- Sites survive recompiles by span when the text around them hasn't moved, else by name + kind, so the selection
  doesn't drop while typing.

#### K9. Drawn by stacks

Grips, outlines, guides, the field view, ghosts, onion skin and the palette icons are one stack under
`Assets/Shaders/Editor/shape_overlay/`, fed the reported sites and the selection, drawn over the preview through the
camera (principle 3; GPU special elements). Hits on the grips go through the UI's GPU hit path, so no pointer is read
outside UI.

#### K10. Beyond shapes

The same machinery, tags and sites, extended once K1–K9 stand:

- **Gradients and sprites** (`IPlaced`): start / end / centre grips, stops as dots along the gradient line with
  their colours, drag a stop off to delete.
- **Paint:** colour swatches by the shape (picker on the canvas), opacity as a `ratio` grip.
- **`deform`** (§15): the quad's corners as grips writing the deform offsets.
- **Text** (`xanadu.text`): position, size and box width.
- **Patterns and noise:** scale and offset as a cell grip (like `tiled`'s spacing).
- **Particles and graph draws:** an emitter's position and spread as grips (the reported instances already cover
  `[Draw]` copies).
- **3D (later):** `xanadu.mesh` and `xanadu.march` objects with a move / turn / scale gizmo in the scene's camera.

#### K: decisions (11-30)

1. **Created shapes go after the caret's statement** (the proposal, user said take it).
2. **Created names are kind + number** (`box2`), renamed afterwards with F2 (the proposal, user said take it).
3. **A step turned off leaves the code** (user's pick, 11-30): the text loses it (`Star(5, 60)`), the step's
   entity stays with an `Off` tag and keeps the removed text, so its chip in the step strip stays (greyed) and
   turning it on writes it back in place. Kept for the session only; closing the stack forgets it.
4. **Both drags for animated values, each its own key binding** (see K3, time and clips).
5. **The palette is a column** along the preview's left edge.

## Stages

A week of work, in order; each ends built, shot and committed. Sizes are guesses in sessions.

| # | Stage | What lands | Size |
|---|---|---|---|
| A | **Model and shell** | Workspace/folder/stack/document/panel entities and signals; the shell as a container spec (D1) with draggable boundaries; the explorer over every stack, folders and library; stack disk access moved into Storage; today's features moved into it (code, files, tabs, preview, values, clips, problems, graph as a tab); `ToolFrame`, the pointer pragma and `Clicked` gone; `ShaderCodeEditor`, `SlangEditorHost`, `ClipTimeline` split below 400 and out of `LineCap.txt`; docs embed on the same path | 2 |
| B | **Plan-driven layout** | Resource and pass entities from the plan; stack kind tags; the square shown when applicable; RESOURCES and INSPECTOR panels; selection shared by code, board, explorer | 1 |
| C | **Run control** | Pause, step, reset, run N, seed; one clock for run and clips | 1 |
| D | **Watch and DATA** | Watch lowering; table, plot and image-viewer stacks; inline values | 1.5 |
| E | **Perf in place** | Gutter and board timings, PERF lanes, pipeline stats on hover, pinned compare | 1 |
| F | **Debugging** | `debug` library: `print`, `check`; run to pass; before/after snapshots | 1.5 |
| G | **Inputs** | `[Fixture]` schedules; fixtures for `Engine/timeline` and `Engine/canvas`; capture key + `.xgc` store + open as fixture | 1.5 |
| H | **Editor proper** | Find/replace, find in stack, go to symbol/file, palette, outline, editor groups (split side by side, tab drags), peek, lowered view, local history, breadcrumbs | 2 |
| I | **GPU tests** | `[Test]`, `expect`, TESTS panel, the `Slang/Tests` runner; first tests for sort, bvh, store, canvas layout | 1 |
| J | **Taste pass and docs** | Look and feel pass; `Docs/shaders.md` §16 rewritten for the IDE; a docs chapter "debugging compute" with a walkthrough | 1 |
| K | **Live shape editing** (feature area 9) | K1 GPU-reported sites + GPU picking; K2 tags for every shape and step; K3 solve-for-literal, variables, loops, keys; K4 multi-select, snapping, typed values; K5 palette, draw to create, pen, booleans, step strip; K6 overlays; K7 SHAPES panel + inspector rows; K8 model; K9 overlay stack; K10 gradients, paint, deform, text | 4 |

A–C are the spine: after them the IDE is usable for compute already (pick a stack, see its resources, step it). D, E
and F are the payoff. G unlocks the engine stacks. H and I make it an editor you'd choose.

### Done when (per stage, by eye)

- **A:** `./run.sh shaders --open=Lab/particles --shot=…` looks like the mockup, everything the old tool did works,
  `LineCap.txt` lost three entries, no RS0030 pragma in `Tools/Shaders`.
- **B:** `--open=Lab/flood_rounds` shows no square and DATA open; `--open=Learn/fire` shows the square.
- **C:** a paused `Lab/fountain` holds still; ⏭ moves it one frame; ⟲ empties it.
- **D:** watching `Lab/particles`'s pool shows its rows changing; an image of `Lab/dual_kawase` opens in the viewer.
- **E:** `Engine/canvas` (with its fixture, so after G, or a drawing lab before) shows per-pass ms in the gutter
  matching `XANADU_GPU_TIMES=1`'s tree.
- **F:** a `print` in `Lab/flood_rounds` lists its rounds in OUTPUT; a deliberate out-of-range write is a problem
  on its line.
- **G:** `Engine/timeline` runs in the IDE from its fixture; a capture from the docs page opens and runs
  `Engine/canvas` with the same tree.
- **H, I:** shot of each panel; `dotnet test Slang/Tests` runs the shader tests.
- **K:** in order of the slices, each shot with `--caret=` / `XANADU_POINTER` and tried once with a real mouse:
  a panel shader's shapes show grips on the shapes, not the centre (K1); every §4 / §6 row has a grip and the tag
  test passes (K2); dragging `size * 2` moves the grip under the pointer and rewrites `size`'s literal, a shape in a
  loop moves its instance (K3); three shapes box-selected turn together, snapping to a neighbour's edge (K4); a star
  drawn on an empty `Learn/` copy adds two readable lines, two shapes melted from the strip (K5); FIELD and SOLO
  shown (K6); SHAPES lists `Learn/glow_badge`'s tree (K7); a gradient's stops drag (K10).

## Decisions

- **D1. Yes:** the shell is a container spec in `Xanadu.Ui.Tree`; the animator and level editor can move onto it
  later.
- **D2.** Every boundary drags, editor groups split side by side (see "Splits and drags").
- **D3. Fixtures** in Slang (`[Fixture]` schedules). Captures from the exe were explained; the user said "use a
  fixture", so build fixtures first and ask before building captures.
- **D4. Anything needed,** reusable in `UI/` unless it only makes sense for the IDE. Reusable: shell spec, footer dock,
  split pane and draggable dividers, editor groups with tab drags, explorer tree with drag to move and in-place
  rename, filter box, find bar on the text editor, fuzzy list (palette, go to), gutter marks and inlays from the
  owner, breadcrumb row, virtual-row table, image viewer, plot. IDE only: resources, perf lanes, the debug outputs,
  run controls.
- **D5.** The IDE is a library the game can host; the tool exe is a thin window (see "Where it lives").
- **D6.** The `debug` library is shaped for the game: compiled out unless the game's debug switch is on. Not verified
  in-game yet; just never made hard.

## Progress (2026-11-30)

**Stage A, done** (commits fc5feb69, 1d2681c6, 7a066294, e199c7a8), each built and shot:

- **Shell:** `UI/Ecs/Ui/Tree/Shell.cs` (spec: Header, Strip, Left, Centre, Right, Footer; `…Region` / `…Split`
  nodes). Splits: `UiSplit` + `UiSplitSystem` + `Split` spec (`UI/Ecs/Ui/SplitComponents.cs`, `UiNode.Split.cs`),
  tests `UI/Tests/UiSplitSystemTests.cs`. The animator and level editor still use the old rect `EditorShell.Compute`.
- **Tool layout:** `Tools/Shaders/ShaderToolLayout.cs` (header: path, saved note, GRAPH/TRIANGLES/UV/REVERT/SAVE;
  strip: EX explorer, BR browse grid; left: explorer; centre: code + status bar; right: preview + side column).
  The preview keeps 16:9 in `ShaderToolApp.FitPreview`. Tool buttons are `ToolCommand`s, the grid's `GridCommand`s.
- **Explorer:** `HostCore/Tools/ShaderEditing/WorkspaceExplorer.cs`, signals in `WorkspaceSignals.cs` (queued by the
  app, acted on in `Tick`). Disk: `IShaderStackStore` (`Slang/ShaderStacks.cs`) implemented by
  `Storage/Shaders/ShaderStackStore.cs`, installed by `GameFiles.Install`. `Tools/Shaders/StackShelf.cs` keeps
  stacks, grid cards and unsaved edits in step.
- **No pointer reading:** UI `PointerAt` (+ `PointerAtSystem`) for hover/preview; tabs, question box and problem rows
  are `UiCommand`s. No RS0030 pragma left in `Tools/Shaders` or `HostCore/Tools/ShaderEditing`.
- **Views side by side:** `EditorGroup` (one text view: editor, tabs, completion, hover, menu, question) and
  `EditorGroups` (one or two in a row with a split; SPLIT, Ctrl+\, `--split`, CLOSE). `ShaderCodeEditor` is the
  session (texts, compile, preview, values, clips, problems).
- **Line cap:** `ShaderCodeEditor`, `SlangEditorHost` (→ `InPlaceRename`, `BraceIndent`), `ClipTimeline`
  (→ `ClipClock`) all under 400, out of `LineCap.txt`.

**Stage A, left** (not done):

- Documents, folders and stacks as ECS entities (still C# objects: `Tab`, `StackShelf`); the explorer drives a
  string-id `UiBuilder.Tree`.
- Explorer: drag to move (`MovePlace` is handled by the app, nothing emits it yet), the library and DocShaders roots,
  a placeholder in the filter field, a right-click that targets the row under the pointer (menus sit on row labels).
- Kept per user: panel sizes, open stack and tabs (needs a Storage-owned binary file).
- Footer region unused; problems still under the preview.
- Presses (explorer rows and menus, tabs, problem rows, SPLIT/CLOSE) are on the standard `UiCommand` path but were
  never clicked through by eye; the visual-test harness only drives game scenes.

**Stage B, started** (8b9a8aad, seen 11-30): `StackGraph.DrawsFrame`; `ShaderCodeEditor.Shape` and
`SquareShown` hide the square, expand button, stale note and handles for stacks that draw nothing (first compile
decides, later ones only grow it back). Shot with a copy of `Lab/flood_rounds/build.slang` alone in a folder: no
square; `Learn/fire` keeps it. The clip timeline now hides when the code plays no clips (`TimelineColumn.Use`), so a
compute stack's column starts with PROBLEMS.

**Stage B, resources and inspector** (seen 11-30, `--open=Lab/flood_rounds --resources=spread`):

- `StackPlan` (HostCore/Tools/ShaderEditing): the last good compile's passes and resources as entities under one
  root, `Name` (new Core atom, indexed) + `PlanPass` or a kind tag (`BufferResource`, `ImageResource`, …), passes
  linked by `Writes` / `Reads` (`ILinkRelation`; a resource's incoming links are its writers and readers). Kept by
  name across compiles; same-named nodes (a loop's rounds) are one pass (`Runs` counts them). `Selected` (new Core
  tag) marks the picked one. The numbers stay on `StackGraph` (`ResourceOf`, `PassOf`).
- RESOURCES panel (strip RS, `ResourcesPanel`) and INSPECTOR under the preview (`PlanInspector`), rows from
  `PlanRows` (`PlanCommand.Pick` + `Subject`), owned by `PlanPanels` (picks heard in the press, applied in the tick).
  `--resources[=name]` opens the panel and picks a thing.

**Stage B, shared selection** (seen 11-30, `--open=Lab/flood_rounds --resources=spread --graph`, and `--resources
--caret=53:4`): `SlangOutline` (Slang/) lists a file's top declarations with their line spans; go to definition
(`StackTexts`) uses it too. Picking a plan row or a GRAPH box puts the caret on its declaration
(`ShaderCodeEditor.ShowDeclaration`); the caret moving into a pass or resource's declaration picks it
(`CaretDeclaration`, read by `PlanPanels`); the board lights every box of the pick (a resource's versions too). The
board learned to pick: a click on a read-only board selects the box under it and emits `BoardPicked` (a drag still
pans). The INSPECTOR stops at 320 px and scrolls.

**Stage B, left:** stack kind tags (`DrawsImages`, `ComputeOnly`, `Hosted` from `BuildBuffer.Host`) on a stack
entity, waiting on stacks becoming entities (stage A, left). Library passes (sort, bvh) have no declaration in the
stack's files, so picking one leaves the caret where it is; opening the library module there is the obvious next bit.

**Stage C, run control** (seen 11-30 on `Lab/particles`: `--pause=40` holds frame 41 at frame 100 and 200;
`--then=step:30` reaches frame 71, 0.5 s on; `--then=reset` shows frame 1 with the pool empty):

- `PreviewRun` (HostCore/Tools/ShaderEditing): PAUSE (lit while paused), STEP, RESET in the header with the clock as
  `frame N · t s` (`Tools/Shaders/RunStrip.cs`). Paused, the preview's subtree (backdrop, stack, overlays) is lifted
  onto an offscreen root drawn into a frame-sized target only on the frames asked for (`CanvasRenderer.AddOffscreen`
  by handle, `Shown` for the target); the square shows that target. Nothing of the stack runs in between, so kept
  lists, histories and images hold. Running costs nothing extra: the subtree is in the tree as before.
- One clock: `CanvasMaterial.Clock` (`MaterialClock`: time and dt) replaces the frame's for that material's graph
  passes, draws and shade (`GraphRunner.Time`, `DrawPass`). The run control drives it: real time while running (dt at
  most 0.1 s), 1/60 s a step, held while paused, 0 on RESET; the clip timeline follows it.
- RESET puts the last build in again as a new material (the effect rebuilt from the Slang cache), as a compile does.
- **RUN 10 s** (seen 11-30, `--pause=40 --then=run`: frame 641 · 12.01 s by host frame 120, then held): 600 frames of
  the fixed step as fast as the GPU goes. The host draws **burst frames** after the presented one while the exe asks
  (`HostApp.BurstFrame`, `HostBurst`): whole renderer frames into the frame target, never shown, at most 12 ms of wall
  time a host frame and two frames in flight (`CanvasRenderer.HoldFramesInFlight`). `PreviewRun` owns its material's
  clock now (`PreviewRun.Material`), so each burst frame steps it. A menu of counts (60 / 600 / custom) waits on a
  dropdown control.
- **CLIPS drives the run** (seen 11-30, `--open=Learn/tour_clips --pause=10 --seek=2.5`: frame 130 · 2.50 s, the
  playhead at 0.5 s of the 2 s turn; `Lab/particles --pause=40 --then=run --seek=3`: back from 12 s to frame 180 ·
  3.00 s). With run control the timeline's play button and scrubs act on `PreviewRun` (`ClipTimeline.Run`):
  `PreviewRun.Seek` pauses, runs forward as fast as the GPU goes, and backwards puts the build in again and runs up to
  the time (at most 3600 frames a seek). A scrub lands in the turn the run is in (`ClipClock.Lap`). `--seek=S` does
  the same once paused. The ruler scrub was not dragged by eye (the visual-test harness drives game scenes only).
- **The CLIPS timeline was dead since stage A:** the tool stopped being a `TabbedToolApp`, whose `TimelineSystemGroup`
  gave the timeline its GPU stack and read its presses, so it drew nothing. The tool runs the group itself now.
- **No seed:** the library's random numbers are hashes of an index, a frame counter the stack keeps and a salt, so a
  reset already replays. Two launches stepping `Lab/particles` 90 frames from frame 0 agree on the clock; 1.2 % of the
  square's pixels differ, all in the fountain spray, where atomics hand out pool places in a different order and
  overlapping blended particles draw in that order. A seed wouldn't change that; a "run it another way" seed can come
  if wanted.
- Not done: keys. The plan's `Space` / `F5` / `F6` / `F10` clash (every F-key is a debug key in `DebugKeys`; Space is
  a play key while the code is unfocused), so which keys is the user's call.

**SPIR-V view** (seen 11-30, `--open=Lab/flood_rounds --spirv`): the header's SPIR-V button opens a read-only tab
(`Tab.Generated`) with every stage of the last good compile disassembled (`Slang/SpirvText.cs`: SPIRV-Tools through
the `glslang_disassembleSPIRVWithResult` export of the glslang library Slang already ships), each under a banner
naming its pass and stage, re-indented to steps of four; it follows each good compile while open. Still coloured as
Slang; a SPIR-V colouring and links from `OpName`s / `OpLine`s back to the source are the obvious next bits.

**Tabs are open documents** (11-30, Rider's way): the strip of every stack file over the code is gone; each view's
tab bar holds only what is open there (stack files, library modules, SPIR-V), any tab closable while another stays.
The explorer opens files and has + FILE, and a file row's menu renames or removes it (`MakeStackFile`,
`RenameStackFile`, `RemoveStackFile`). The shell's tool strip is thinner, its buttons in a box of their own.

**Stage D, Watch and DATA** (seen 11-30 on `Lab/particles --resources=pool_items --watch=pool_items` and `Lab/dual_kawase --resources=down1 --watch=down1`):

- **Buffer layout reflection & watch lowering (`Slang/`):** `BufferLayout` (`Slang/BufferLayout.cs`) read from Slang's
  JSON reflection (`Slang/SlangReflection.cs`, also bringing `Slang/SlangShaders.cs` down to 647 lines) captures
  struct fields, nested structs, arrays, byte offsets and scalar kinds on `CompiledShader.BufferLayouts`.
  `WatchNodes` (`Slang/WatchNodes.cs`, in `StackLowering`) lowers `uniform float4 xanaduWatchBuf_<name>;` into a
  windowed `[Reported]` copy pass (64 rows for `List<T>`, 1 value for `Stored<T>`, including bundle buffers like
  `pool_items`) and `uniform float4 xanaduWatchImg_<name>;` into a copy into `[Shared] Image<float4> xanaduWatchImage`
  + `xanaduWatchImageInfo`, leaving unwatched stacks untouched and showing the copy pass on the GRAPH board. Tested in
  `Slang/Tests/WatchNodeTests.cs`.
- **Watch state & footer DATA dock:** `Watched` tag on `StackPlan` entities (surviving recompiles by name); `○`/`●`
  toggles on `RESOURCES` rows and `WATCH`/`WATCHING` in `INSPECTOR`; `--watch=<name>` CLI flag; footer region wired on
  `Shell` (`DA` strip toggle, `Shell`'s `body` given `Height(0).Clip()` so the footer holds its 260 px height).
- **DATA views (`HostCore/Tools/ShaderEditing/DataDock.cs`):**
  - **Table (`DataTableView`):** virtual-row paging (`◀`/`▶`, moves the GPU copy window without recompiling), Slang
    reflected columns, `HEX` toggle for `uint`, changed rows highlighted in accent.
  - **Plot (`DataPlotView` + `Assets/Shaders/Editor/data_plot/plot.slang`):** GPU line/bar chart of any numeric field
    with `FIELD` cycling.
  - **Image viewer (`DataImageView` + `Assets/Shaders/Editor/image_view/view.slang`):** reads `xanaduWatchImage`
    mid-frame, latches into `[Kept] held` so it stays frozen while paused, measures `[min..max]` and hovered texel,
    with `RGBA`/`R`/`G`/`B`/`A`/`FALSE`, `AUTO` range remap, and `FIT`/`2×`/`4×` zoom.
  - **Inline code inlays:** `SlangEditorHost.WatchInlays` displays live first-element summaries at the end of watched
    declarations' lines.

**Stage E, Perf in place** (seen 11-30 on `Lab/particles --perf --resources=simulate`, `Lab/dual_kawase --graph --perf --perf-pin`, `Lab/dual_kawase --perf --resources=first`, and `Learn/fire --perf --resources=shade`):

- **Per-stack GPU timings, invocations, laps & pipeline stats (`Rendering/` & `HostCore/Native/`):**
  - `GraphRunner` wraps each material's prelude, mid-frame and hosted passes in `GpuTimes.StackScope(material.Shader)`; `DrawPass` scopes exit draws and `shade` under `effect <shortPath>`.
  - `GpuTimes.FrameSampled` delivers per-frame timings and invocation counts (`XANADU_GPU_COUNTS=1` in `gpu_times_layer.c`) alongside `GpuTimes.MeanMHz`; `GpuLaps.Rates` exposes smoothed `xanadu.cycles` lap rates.
  - `pipeline_statistics.h` (`XANADU_GPU_STATS=ide` + `xdv_read_stats` in `DeviceLayer.ReadStats`) captures driver pipeline stats (registers, binary size, stack, local/shared memory) silently for the IDE.
- **In-place perf views (`HostCore/Tools/ShaderEditing/` & `UI/`):**
  - **Tracker (`PerfTracker`):** tracks smoothed ms, 600-frame history ring, invocations, pipeline stats, `xanadu.cycles` laps, heat colouring, and pinned before/after deltas.
  - **Code gutter (`TextLineDecor.RightNote` + `SlangEditorHost.PerfNotes`):** right-aligned pass `ms · cycles` (and green/red pinned deltas) beside pass declarations, and `lap N: Xk cyc` beside `add(laps, …)`.
  - **GRAPH board (`BoardBox.Heat` + `StackGraphView.ApplyPerf`):** live ms and heat bar on pass boxes.
  - **Header & INSPECTOR:** total GPU ms (with pinned delta) in `RunStrip`; per-pass `PERF` section with timing, invocations and driver pipeline stats in `PlanInspector`.
  - **PERF footer dock (`PerfDock` + `PerfLanesView` + `Assets/Shaders/Editor/perf_lanes/lanes.slang`):** `PF` strip toggle sharing the footer with `DA`, scrollable pass list with pipeline-stat hover tooltips, `PIN`/`UNPIN` compare, and GPU-rendered 600-frame sparkline lanes (`--perf`, `--perf-pin`).

**Stage F, debugging: print and check** (seen 11-30 on `Lab/flood_rounds --output`, with a deliberately failing check):

- **`debug` library (`Assets/Shaders/Library/debug.slang`, `import debug;`):** `print("…{}", values…)` and
  `check(cond, "…{}", values…)` from any pass or shade of a stack with a `graph()`; up to four float/int/uint/bool
  values, scalars or vectors. `Slang/DebugNodes.cs` (first in `StackLowering`) rewrites each call, keeping lines put:
  the format never reaches the GPU, only a site number and the values' bits. Prints go into a `[Reported]` ring
  (`xanaduPrints`, the first 256 a frame, all counted); a check counts its failing threads in its own slot of
  `xanaduChecks`, the first one leaving its values. A generated pass at the start of `graph()` empties both. Only the
  IDE's compile asks for it (`DebugNodes.Ask`, the `xanaduDebugOn` uniform); anywhere else each call is `debugSkip()`
  and its values aren't evaluated. Tested in `Slang/Tests/DebugNodeTests.cs`.
- **OUTPUT footer dock (`OutputDock`, `OU` on the strip, `--output`):** failing checks first (bad colour, thread
  count), then the frame's prints in GPU order, each with a `file:line` button opening its line; rows are a pool
  updated in place (rebuilt rows flickered for a frame or two). The footer's three docks are owned by
  `Tools/Shaders/FooterDocks.cs`.
- **Checks as problems:** `Tab.Problems` is now the checks failing now (`Tab.Firing`) then the compile's
  (`Tab.Compiled`); a failing check is an error on its line in PROBLEMS, the gutter and the explorer's count, open
  dock or not. Generated uniforms (`xanadu…`) no longer show in VALUES.

**Stage F, run to pass and snapshots** (seen 11-30 on `Lab/flood_rounds --pause=40 --run-to=spread:3 --watch=book`:
frame 41 stopped "after decide (6/643)", book's row lit as changed by it; `--run-to=spread:2 --watch=steps`: after
spread (5/643), the square empty since the shade is past the stop):

- **The cut:** `CanvasMaterial.Cut` is the last plan node to run this frame. `GraphCut` (Rendering/Passes) hands the
  runner the nodes that run (`GraphRunner.Running`, used by the prelude, mid-frame, hosted and exit loops): the stack's
  own nodes up to the cut, every generated one (`CompiledPass.Generated`: the debug clear, watch copies) so the cut
  frame still reports. A plan with no cut and no snapshots is handed back as it is.
- **Run control:** `PreviewRun.RunTo(node)` keeps the paused frame: it puts the build in again, runs the frames before
  it whole as fast as the GPU goes and that one cut (only the last frame asked for gets the cut, in `Stepped`). Moving
  the cut reruns it all; STEP, PLAY, RUN and a seek first rerun the cut frame whole (PLAY then plays), so nothing runs on
  from half a frame. A new compile drops the cut.
- **UI:** RUN TO on a pass in the INSPECTOR (again: its next run in the frame, a loop's next round); ◀ NODE / NODE ▶ in
  the header with the stop as `after spread (5/643)`, counting the stack's own nodes (`RunNodes`, null for generated
  ones). Where the frame stopped is the selection, so the board lights it and the inspector shows it. `--run-to=pass[:N]`.
- **Snapshots:** a watched list or stored value gets a second copy, `xanaduWatchBefore_<name>` by
  `xanaduWatchBeforeCopy_<name>` (`CompiledPass.Before`, `CompiledBuild.Snapshots`), which `GraphCut` leaves out of
  whole frames and runs just before the cut's node; the board doesn't show it. Stopped, DATA's table lights rows that
  differ from it, and BEFORE shows it. Lists and stored values only; images not yet.
- **Left in F:** the thread filter for pixels (`print.only`), the game's debug switch (D6: never made hard, not
  wired), snapshots of images, a gutter ⏭ on the code (the inspector's RUN TO is the way in for now).

**Stage G, fixtures** (seen 11-30 on `Engine/timeline`: every mark kind drawn from `fixture.slang`; with
`--watch=picked` the pick passes name key 5 under the fixture's pointer, 0.74 px off):

- **`[Fixture(list: n, …)] void name() { … }`** in a stack's `fixture.slang` / `fixture_*.slang`
  (`Slang/FixtureNodes.cs`, first in `StackLowering`). The body is a schedule: uniform assignments
  (`markCount = 40;`, `axis = float4(0, 4000, 20, 780);`) and calls of the file's own `[Pass]`es. Asked for (the IDE
  appends `uniform float4 xanaduFixture_<name>;`), every `[Host]` list turns `[Cached]`, sized by the fixture (its own
  `[Size]`, or 1, when the fixture doesn't say); a list the host only sizes (`List<T> placed;`) takes the fixture's
  size; the assignments become the uniforms' `[Default]`s (so VALUES shows them and can still change them); the calls go
  at the start of `graph()`, where the cache rule runs them only when stale. Naming a list the host neither fills nor
  sizes is a problem. Unasked, fixture files are blanked whole, so the game never compiles them. Lines stay put. Tested
  in `Slang/Tests/FixtureNodeTests.cs`.
- **IDE:** a stack with fixtures runs from its first by itself; FIXTURE in the header names the one running and moves to
  the next, then none (`StackFixtures`, `IEditorPreview.UseFixture`). `--fixture=name|none`.
- **`Engine/timeline/fixture.slang`** (`forty`): grid lines, keys of each shape (some outlined), four bands with speed
  curves (one running back), step bands, bars (one outlined, one edge grip), gradients, two polygons, a playhead, and
  the keys as pickables.
- **Draws the host decides** (`Slang/FixtureDraws.cs`): `ordered.copies = 9;` gives a draw its copies (the renderer's
  job ranges otherwise); `ordered.screen = float2(640, 360);` says the draw places in a screen that size, which the IDE
  fits onto the preview item by wrapping the draw's vertex function (`xanaduFixtured_<draw>`) and its shade (which
  sees `i.pixel` back in that screen, so clip rects and cuts made in it still hold). The stack's own code is untouched.
- **`Engine/canvas/fixture.slang`** (`smallTree`, seen 11-30): one resident tree of 8 rows as ResidentRows,
  ResidentLevels and LevelParents would send it: a clipping column panel holding a header row of three buttons, a
  gradient bar, a disc and a bar; level tables, child order, entries, one piece and one mount; the pointer on the middle
  button. Runs the fast layout path, resolve, expand and both draws; `hits` reads (rank 3 + 1) << 16 | slot 3.
- **Left in G:** captures (D3: ask first), and a canvas fixture taking the large path (more than 512 rows, grids).

**Run toggle** (11-30, the user's ask: "it should feel like a shader editor"): PAUSE is a square button whose face is a
stack, `Assets/Shaders/Ui/run_toggle`: a triangle SDF while paused, two bar SDFs while running, their distances
blended over 0.24 s (eased, giving a little halfway) from the moment the state changed on the shaders' clock. UI
library control `UiNode.RunToggle` / `.Running(on, seconds)`; neutral ink (the theme's text) for now.

**Fixes from the user's list** (11-30, each shot): the INSPECTOR and the PERF dock's pass list update their rows in
place (rebuilt on every timing change, they flickered); the explorer's tree stretches across its panel and never goes
under 220 px (`UiBuilder.Tree` stretches every tree, the width given is its least; `Shell(leftLeast:)` keeps the
panel from being dragged narrower); the header names the stack as `Lab / particles` (folders dim) with `• unsaved`
beside it; tab labels are no longer monospace; PERF lanes hold 600 frames (10 s); expanding (or moving) a paused
preview runs its frame again where the square now is (`PreviewRun.Redraw`; `--expand=N` expands on host frame N);
TRIANGLES / UV only rest for stacks with passes of their own: the IDE's generated `xanadu…` graph no longer counts
(`EffectPreview.Graphs`), and `--triangles` starts the overlay on.

**Preview pan and zoom** (11-30, seen on `Lab/particles` at 0.4, 0.6 and 3× panned, `Lab/test_card` at 3×, the user's ask: particles and vertex effects want zooming and panning; the user
picked a camera that re-renders, on every preview, fragment-only stacks too):

- **Camera, not magnifier:** `stage.slang`'s `camera` static, `(0, 0, 1)` unless set: `varyings()` places a corner at
  `p * zoom + offset` (`viewed`), `input()` hands the shade its pixel and canvases back where they were drawn
  (`unviewed`), so no stack's code sees it. Zoomed in, things stay sharp; zoomed out, whatever went past the item's box
  (sparks, a deform's overshoot) shows around it, the backdrop under. Images a stack renders at its box's size and
  shows by pixel (`present`, a field draw) show magnified, as a camera over them would.
- **Lowering (`Slang/PreviewCamera.cs`):** the IDE asks (`PreviewCamera.Ask`, the `xanaduCamera` uniform, identity by
  default); then each wrapper of what lands on the frame sets `camera` first: a plain item's vertex and fragment, a
  graph draw's both stages when every call of it is onto `frame` (`BuildDraw.Frame`), a mesh draw's mesh stage (its
  culling tests the viewed corners). Draws into images keep their pixels. A stack without a `deform` gets an identity one
  when asked, since the host's standard vertex stage knows nothing of the camera. Unasked, every wrapper is as it was.
- **UI:** `PanZoom` (UI library atom: pan, zoom, `ZoomAbout`, `Shown`/`Seen`) on a frame following the shown square
  (`PreviewView`, slot or expanded). The wheel over it zooms about the pointer, through `ScrollSystem` (still the one
  wheel reader); a middle or right drag pans (`PanZoomSystem`). Moved, a 1:1 button in the bottom-left corner puts it
  back. The shape handles draw and take the pointer through the same view. Paused, a view change runs the frame again
  once it settles (`PreviewRun.Viewed`). `--zoom=Z[,x,y]` starts zoomed (for shots).
- **Not covered yet:** the backdrop, `--beside` / `--under` companions and `--post` stay unzoomed; level copies
  (`SlangCopies`) never take it (not an IDE path); `[View]` mirrors are of the unzoomed backdrop.

**Graph `[Draw]` `sampleItem` bug (fixed 11-30):** in a graph `[Draw]`'s shade, `sampleItem` read (0,0,0,0), so
`i.colour` was clear (`Lab/fountain`, `Lab/bvh_sparks` empty; `Lab/swarm` black). Root cause: `e7792760` added the 6th
`[Global]` buffer (`fontGlyphs` in `xanadu/text.slang`), and every graphics stage unconditionally declared and bound all
`Globals.Count` storage buffers on both vertex and fragment even when reading none — pushing a draw's combined storage
buffer count past 10 (`6 + 6 = 12`; `5 + 5` and `6 + 4` worked, `6 + 5` and `5 + 6` failed on SDL3 3.2.17 Vulkan).
Fixed by tightening `SlangShaders.CheckDeclared` to return the highest global slot a stage's SPIR-V actually binds (0
when it reads none) and using that count for `StorageBuffers` on all graphics stages (`SlangShaders.cs`,
`SlangShaders.Draws.cs`). Verified on `Lab/bvh_sparks`, `Lab/fountain`, `Lab/swarm` and `Lab/TextParticles`.
`Learn/tour_clips` showing no clip rows was the dead timeline above.

**Stage K, K1 slice 1 (11-30): the GPU says where a shape is.** The IDE's compile marks the open file's shape chains
at the end of each first run of placement steps with `.xanaduShapeSite(n)` (`Slang/ShapeSites.cs`, n = place in
`SlangShapeChains.Find`; the drag's lifted variant is marked the same way). With `uniform float4 xanaduShapeCanvas`
(the preview's size, set each frame through `IEditorPreview.UseProbe`, which also carries the probe window now), a
generated `[Pass]` runs the stack's `shade` at an 8×8 grid of pixels with `probingShapes` on (`xanadu.shape`); each
marked shape drawn records its placement and the pixel's place on the canvas it was drawn on, into the `[Reported]`
`xanaduShapeSites`. `ShapeSites.Read` gives each site its instances (a `xanadu.steps` panel or a loop iteration each);
`PreviewHandles` places a chain by its last instance (a split's last panel) composed with the CPU's after-first-run
steps, falls back to `ShapePlacement` where nothing reported, and lets the CPU predict the first run while a grip is held.
What the marks break compiles unmarked (and a real problem is reworded at its real columns by that second compile).
Fixed by it, by eye: `time`-driven placements (`moved(float2(sin(time) * 200, …))`, glow_badge's star),
`anchored(anchor.bottom)`, and panel stacks (fire's base glow at `panel.canvas.size.y * 0.4`, in the last panel).
**K1 slice 2 (11-30): instances.** A site drawn several times (panels, loops) has one live instance, its last until
another is pressed: its handles show, the caret's shape's other instances draw as faint ghost outlines, and every
instance's body is a grip, so pressing a ghost makes it the live one and drags it from there (`PreviewHandles`). Seen
on `Learn/glow_badge` with the caret on the star: ghosts in panels 1–5, handles in 6. The live one is chosen by press,
not by hover (no pointer reading outside UI).
**K1 slice 3 (12-01): GPU picking.** The probe pass runs one more thread at the pointer's pixel
(`xanaduShapeCanvas.zw`, from the preview's `PointerAt` through the camera); the marker, now on `IShape` alone (chains only
start from shapes), reports each shape's distance from its pixel too. `ShapeSites.Picked` takes the shape painted
last among those the pointer is inside, else the nearest edge within 4 px. The picked instance is outlined (hover) and
one grip spanning the preview, shown only while something is picked, takes the press: the instance becomes its site's
live one, the caret goes onto it and it moves. The per-shape body grips (CPU-sized circles) are gone; the caret's
shape's handles, reaching less, are still taken first. Seen on `Learn/glow_badge`: the hole's `Circle(16)` in panel 3,
`Circle(38)` over the star in panel 2. A point in a `melted` fillet is in no leaf, so nothing picks there.
**Left in K1:** Alt+click cycling through what's under the pointer; picking a join's fillet (the join itself);
shapes only the CPU places (not reported) have no body to press, only the caret's handles; `[Draw]` shades, `deform` and item copies (only the stack's own `shade` is run); shapes
in other files of a stack; reporting tagged parameters (sizes still come from literals).

## Task list (added by the user, not yet planned into stages)

- **Un-hardcode the colours.** The IDE's own colours (syntax, chrome, explorer tints, file roles, lanes) come from
  one place the user can change, not constants in the code (`SlangEditorHost.Channels` / `LoopIndexes` /
  `ErrorLine` / `WarningLine`, `ClipTimeline.LaneColours`, `StackFileLooks` categories, …).
- **An IDE settings menu** listing each "thing" with its colour, editable there (the settings button in the
  shell's header; values kept per user through Storage). **Built 11-30 as the tools' shared LOOK window**
  (`Screens/Settings/LookSystem.cs`): LOOK in the IDE header, FILE → LOOK… in the animator, MENU → LOOK… in the
  editor. An interface preset and a code preset (`UiThemePresets`: Xanadu, Melon Dark after JetBrains' Rider Melon
  Dark, Frost) plus any colour set by hand (`UiThemeSlots`), worn by the tools' theme row (`UiThemes.Restyle`, the
  GPU paint table sent again) and kept in `user://look.xlk` (`LookBinary`, `Storage/Settings/LookSettings`).
  `XANADU_LOOK=<interface>|<code>` wears presets for one run, `XANADU_LOOK_OPEN=<row>` opens the window (shots).
  Since 11-30 the IDE's last literals follow it too: swizzle channels, loop indexes and the error / warning line tints
  are code slots (`UiCodeColours.ChannelR`…`WarningLine`, listed in LOOK), CLIPS lanes take the theme's categories
  (`UiPaint.Category`), and the explorer's file tints read the live theme (`UiThemes.Default`, rebuilt on
  `UiThemes.Version`). Still constants: the motion probe lanes (`ProbeLanes`, the panel is off) and the level editor's
  `SceneUi` / `Palette` chrome.
- **Hovering a stack in the explorer tree shows its cached image** (the grid's still / thumbnail) when it is an
  image (drawing) shader. **Built 11-30:** a stack row's tooltip is its path under a picture of the grid's thumbnail (the still's
  texture for a Lab stack, the live material otherwise): `UiTooltipPicture` (UI library, a link to the entity whose
  look the tooltip shows, `UiImage` or `UiMaterial`, 256 px wide at its proportions), `StackShelf.Looks` by path.
  Compute-only stacks show whatever their thumbnail shows. For hover shots, `XANADU_POINTER=x,y` holds the host's
  pointer at a design pixel.

## Out of scope for this week

- Attaching to a running game and editing its stacks live (captures cover the "it's wrong in the game" case first).
- A node editor for graphs: the graph stays code; the board stays a view.
- Multi-user anything, language server for outside editors.
