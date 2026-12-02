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
- **Dependencies:** when the open stack declares non-static stack dependencies (`use singleton Path/Stack as alias;` or
  `use stack Path/Stack as alias;`, see `Docs/render-graph.md` "Stack dependencies"), a virtual `dependencies/` row
  appears under it listing each dependency and its lifetime (`singleton` or `stack`). Clicking opens that stack directly.
  All dependency uniforms surface automatically in the Values panel (formatted as `alias.name`), and the GRAPH board
  encloses each active dependency's passes and resources in a labelled frame (`StackGraphGroups`).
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

**Built (12-01, K2 slice 1):** kinds `angle` (a dot round the edge from the tag's direction word:
`@handle gap angle down` on `Arc`, `angle up` on `Pie`), `width` (a band centred on the edge: `Arc` thickness,
`stroked`) and `reach` (out from the edge: `hollowed`, `grown`, `feathered`, `haloed`, `shadowed`, `glowed`). A step's
own value is a handle of its own (`ChainHandle.Step`, `Key` like `2.width`, found past a position argument by
`SlangHandles.StepArgument`), its dot out from the shape's right edge in placed units; the lift makes it a uniform too.
New tags: `ChamferBox` chamfer (corner), `Moon`/`Pie`/`Egg` radius, `TaperedLine` a/b, `Squircle` size. The tag test is
`SlangStepHandlesTests.EveryPrimsParametersAreTaggedOrListedAsWaiting` over `prims.slang`, with a waiting list
that only shrinks.

**Built (12-01, K2 slice 2):** `ratio` (`Star` sharpness: a dot up the arm, none while unwritten as its default isn't
0), `offset` (`Moon`, `Vesica`), `span` (a whole length centred, a dot at its half: `Parallelogram`, `Spike`,
`Trapezoid` height, `Heart`; spans size a shape that has no radius or size), `Cross` size + radius (reach). Steps:
`ring` (`repeated`'s radius, a dot on the first copy) and `spacing` (`tiled`'s, a dot on the next copy over), placed in
the space of the step that makes the copies (`SlangStepHandles.Frame`). `count` (`Polygon` sides, `Star` points, least
3; `repeated` count) is a stepper in the preview's strip before the switches (`SlangShapeCounts`, `PreviewSwitches`).

**Built (12-02, K2 slice 3 — K2 complete):** every remaining `prims.slang` shape parameter is tagged and the waiting
list in `SlangStepHandlesTests` is empty: line-relative `width` (`Line`, `TaperedLine` `widthA`/`widthB`, `Arch`),
4-corner `float4` `CornerBox` corners (parsed in `SlangShapeChains` and lifted as `uniform float4`), edge-anchored
`span`/`offset` (`Trapezoid` `bottom`/`top`, `Parallelogram` `skew`), offset-centred `radius` (`Moon` `bite`, `Vesica`
`radius`), `Saltire` `size` + `thickness`, ranged `ratio` (`Squircle` `power` 1..12), and `Egg` `tip` (`corner`).
Steps: `blend` (`melted`, `meltedAnd`, `meltedMinus`), `elongated` (`size` in its step's space), `shrunk` (inward
`reach`), `outlined` (`width`), `soft` (`filled`, `stroked`, `outlined`, out from the bottom edge), and `Outline` /
`Polyline` `.added(...)` `point` handles (plus `Arrow`).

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

## Remaining work (Stages A–G, K1)

Stages A–G and K1 slices 1–3 (shell, explorer, split views, resources/inspector/shared selection, run control, SPIR-V
view, DATA watch dock, PERF dock, OUTPUT print/check, run-to-pass/snapshots, fixtures, preview pan/zoom, LOOK window,
explorer hover thumbnails, GPU shape sites & picking, Alt+press cycling through the shapes under the pointer:
`ShapeSites.Under`, `ShapePicks`, `XANADU_PRESSES` for shots of a click) are built. What remains open:

- **Stage A:** documents, folders and stacks as ECS entities (`Tab`, `StackShelf` are still C# objects); explorer drag
  to move (`MovePlace` has no emitter), library & DocShaders roots, filter placeholder, right-click targeting row under
  pointer; persisted per-user panel sizes / open tabs (Storage binary file); visual pass over click paths.
- **Stage B:** stack kind tags (`DrawsImages`, `ComputeOnly`, `Hosted`) once stacks are entities; picking a library pass
  opens the library module at its declaration.
- **Stage C:** run-control keybindings (currently unbound due to `DebugKeys` / `Space` conflicts); RUN count dropdown
  (60 / 600 / custom).
- **SPIR-V view:** SPIR-V syntax colouring and `OpName`/`OpLine` links back to source.
- **Stage F:** pixel thread filter (`print.only`), game debug switch (D6), image snapshots, gutter ⏭ for RUN TO.
- **Stage G:** captures (D3), canvas large-path fixture (>512 rows, grids).
- **Preview pan/zoom:** backdrop, `--beside`/`--under` companions, `--post`, and `[View]` mirrors stay unzoomed.
- **Stage K2:** complete (slices 1–3 built; every `prims.slang` shape parameter tagged, plus `blend`, `elongated`,
  `shrunk`, `outlined`, `soft`, and `Outline`/`Polyline` `.added(...)` points).
- **Stage K3:** slice 1 built (solve-for-literal in worked-out scalar/`float2` expressions via finite-difference
  Newton-Raphson in `SlangExpressionEval` / `SlangExpressionTarget`, local `let`/`float`/`float2` bindings, shared
  target lifting in `SlangDragLift`, and shapes followed across statements `c.move`/`rotate`/`scale`/`anchor`/`add`
  and `c = c.moved(...)` with safe inline siting in `ShapeSites`). Left in K3: shapes passed into user functions,
  loops (instance vs. `i` coefficient drag), time/clips (base vs. clip-key drag + motion path), and hover hint UI.
- **Stage K1:** picking a join's fillet; CPU-only shapes have no body grip; `[Draw]`
  shades, `deform`, item copies and other files in a stack; reporting tagged parameters.
- **LOOK theme:** remaining hardcoded colours in `ProbeLanes` (panel off) and level editor `SceneUi`/`Palette` chrome.

## Out of scope for this week

- Attaching to a running game and editing its stacks live (captures cover the "it's wrong in the game" case first).
- A node editor for graphs: the graph stays code; the board stays a view.
- Multi-user anything, language server for outside editors.
