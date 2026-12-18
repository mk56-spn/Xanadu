# Xanadu agent rules

## Nothing is shipped

**We are developing a game, not maintaining a released one.** Nothing in this repo is shipped, live or relied on
by anyone: no shader, screen, file format, API, test or tool. So, whatever the job:

- Never frame work as "don't break existing X", "keep X working unchanged" or "backwards compatible". There is no
  existing user to protect.
- Existing code never constrains a design. When a better way exists, the old code moves onto it: rewrite it,
  convert it, or delete it.
- No compatibility layers, shims, fallbacks for old data or "legacy" paths kept alive beside the new one.
- The bar for a change is that the thing still does its job (judged by eye where it's visual) and costs no more,
  not that it's identical to before.

## Architecture

- **Do not try and skirt around the ECS. Always use the ECS.**
- ECS docs are local, not a website: start with `Docs/ecs/README.md` and look
  types up with `python3 Docs/ecs/lookup.py <Type>`. The gitbook is tutorials
  only: <https://friflo.gitbook.io/friflo.engine.ecs/documentation>

### ECS in ten points

1. **Queries run through an `IEach` struct by default.** Write the loop body as
   a `struct : IEach<…>` (`Execute(ref T1, …)`) or `IEachEntity<…>`
   (`Execute(ref T1, …, int id)`, entity via `store.GetEntityById(id)`) and run
   it with `query.Each(new S(…))` / `query.EachEntity(new S(…))`
   (`Friflo.Engine.ECS.Boost`, referenced). Inputs go in as fields; `Each`
   returns the struct, so results (best hit, count, found entity) come back on
   it. The structs live at the bottom of the file, one per query, which keeps
   every query in one boxed-off place. Only when max perf is needed, step down to
   `foreach (var (components, entities) in query.Chunks)` and
   `AsSpan256` / `StepSpan256` for a vectorized body (item 6 covers parallel).
   `ForEachEntity` lambdas and `query.Entities` + `GetComponent` are legacy:
   don't add new ones. Convert on touch: when a file is being edited anyway, its
   loops move to `IEach` in that edit; never sweep untouched files for it. Parallel pays off for arithmetic, not heavy structural
   changes.
   **`ToEntityList()` only on queries of about a dozen entities or fewer**
   (sessions, editors, panels, dialogs). It allocates and fills a new list on
   every call and exists for structural changes in the middle of a loop. A query
   that grows with content (notes, mines, blocks, spikes, items, buttons, UI
   rectangles, `Store.Entities`) never uses it: run an `IEach` struct, and
   defer changes through `CommandBuffer`. To find the
   entity carrying a tag, query that tag; don't scan the store for it.
2. **Archetypes.** Entities are grouped by their exact component/tag set
   (`Archetype`); a query only walks the matching groups.
3. **Tags filter cheaply.** `Filter.AllTags`, `AnyTags`, `WithoutAllTags`,
   `WithoutAnyTags` over zero-size tags. Prefer a tag to a `bool` field for
   "dirty", "selected", "visible".
4. **Structural changes are deferred.** Create/delete, add/remove component or
   tag go through the system's `CommandBuffer`; doing it inside
   `Query.ForEachEntity` throws `StructuralChangeException`.
5. **Batching exists.** `CreateEntityBatch` buffers components/tags and stamps
   out entities without allocations; `EntityBatch` replays a cached add/remove
   set on one entity or many.
6. **Queries can run in parallel.** `query.ForEach(...)` returns a reusable
   `QueryJob`; give the store or job a `ParallelJobRunner` and call
   `RunParallel()` to split chunks across threads. Record structural changes
   from workers with `CommandBuffer.Synced`, then `Playback()`.
7. **Structural changes have native events.** `EventRecorder` + `EventFilter` +
   `EntityEvent` report what was added or removed, per component or tag — no
   polling or diffing.
8. **Relations are a component type.** `IRelation<T>` puts several components of
   the same type on one entity (inventory, attachments, buffs);
   `entity.GetRelations<T>()` returns them; `ILinkRelation` links to entities.
9. **The entity tree is built in.** `TreeNode` + `AddChild` / `Parent` /
   `ChildEntities`, with `TreeMembership` and `ChildEntitiesChanged`. Don't
   hand-roll parent ids, and don't store a reference to a child or parent the
   tree already gives you. Reorder with `UiLayout.MoveChild`, never `InsertChild`
   (see `Docs/ecs/README.md`).
10. **Entities are handles.** `Entity` is a small struct (store + id); `default`
    is null, so check `IsNull`; `entity.Store` gets the store. Components live in
    archetypes, not in the handle.

### Components are combinatorial: no component for the sake of a name

**Banned: a component type whose reason to exist is a name.** `Saw { Vector2
Position }`, `SceneBackground { Kind }`, `TimingIndicator { Entity Text }`,
`EditorSidebar { Rect2 Bounds }` are all the mistake: each is an atom that
already exists (`Position`, a tag, a link, the panel's own `Rectangle`)
wearing a new name. Everything is built by **combining** shared atoms with tags,
links and the entity tree: a saw is `Position` + `Size` + the `Saw` tag; a
background's kind is one tag per kind; the text a HUD updates carries a tag the
HUD queries.

A component is a **shape of data named for what the data is** (`Open`,
`Position`, `Size`, `Name`, `Owner`, `FilePath`), never for the feature that owns
it (`AnimatorInfoPanel { bool Open }` is the mistake). What the data is *about*
comes from the entity it sits on: its tags, its links, its place in the tree.
Two features storing the same thing share one component.

**The budget is 240 component types per process, enforced at start-up**
(`EcsBudget`, checked by every host app). Friflo's archetype key holds 256; past
that a type index wraps onto another type and entities silently get the wrong
component. Tags have their own 256, so a variant costs a tag, not a component.

- A component with only a bool, or no fields, is a tag.
- Before adding a component, look for the atom that already holds that data
  (Core's `Name`, `Position`, `Size`, `Owner`, `Subject`, `ListIndex`,
  `FilePath`; UI's `Rectangle`, `Text`, `FillColor`, `UiMaterial`, `PanZoom`). Same
  shape is a prompt to check; same meaning means reuse. A new type needs a
  shape no atom has, and a slot under the budget.
- "Which one" is a link or a tag, never an index into a C# list or a string id.
- Intents are typed Friflo signals (`entity.EmitSignal(new Pick(...))`, handled
  with `AddSignalHandler<T>` by the subject's owner), not envelopes (a kind enum
  plus loosely typed slots), not C# interfaces held in a component.
- An enum on a component is a value (keep it), a variant (one tag each), a verb
  (one signal payload each) or a selector (store `Tags` or a component type
  reference instead).
- No handle bags: children come from the entity tree, a tag, or an incoming link.
- Friflo's own event mechanics (signals, `OnComponentChanged`, `OnTagsChanged`,
  `EventRecorder`) are the ECS. "Don't skirt around the ECS" bans our own
  side channels, not these.

### Finding a specific entity

**Use an indexed component, never `UniqueEntity`.** Friflo's `UniqueEntity` /
`GetUniqueEntity` is the old way to name one entity; don't add new uses. Give the
entity a component implementing `IIndexedComponent<TValue>` (one field, returned
by `GetIndexedValue()`) and look it up by value: `store.ComponentIndex<TComponent,
TValue>()[value]` returns the matching entities in O(1), and a query narrows to
them with `.HasValue<TComponent, TValue>(value)` (example: `Layer` in
`UI/Ecs/Ui/UiComponents.cs`, queried in `DrawableInitialiseSystem`). One indexed
type covers every value, so prefer an enum or int key shared by a whole family of
entities over a new component per entity. `GetEntitiesWithComponentValue` is
obsolete too; use `ComponentIndex`.

Pick the right tool for "which entities": a **tag** for a fixed kind or state, an
**indexed component** for a value you look entities up by (a group, a layer, a
named switch), a **link component** (`ILinkComponent`, `ILinkRelation` for many)
for a relationship to another entity.

**"I want *that* entity"** — one particular entity, not a kind or a value:

- **Code that made it, or was handed it:** keep the `Entity` handle. It is a small
  struct; check `IsNull` before use.
- **A component that points at it** (an owner, a target, the item being dragged or
  edited): an `ILinkComponent` whose indexed value is the target `Entity`; never a
  plain `Entity` or `int` id field. Friflo indexes links, so the other direction is
  free: `entity.GetIncomingLinks<T>()` lists everything pointing at it. Several
  targets from one entity: `ILinkRelation`.
- **Its parent or children:** the entity tree (point 9), not a link.
- **"The" one of its kind** (the editor, the player): query its tag. If several
  share the tag and differ by a key, that key is an indexed component.

Working examples of the slice this project uses: `Docs/ecs/README.md`.

### The GPU is the sandbox

User-made content runs only on the GPU, which is its sandbox, so CPU code stays
generic: it moves data, sizes lists and dispatches passes. It never works out
what a GPU pass can, such as a row's layout inputs or which version of a pass a
frame needs. Make a GPU pass faster on the GPU, never by moving its work to the
CPU.

## Files

- **Serialisation** holds the game's file formats: bytes in, bytes out, no paths
  and no disk. **Storage** is the only project that touches disk: its stores own
  their files and hand out loaded values (a level, a song, settings), so no
  caller resolves a path or checks a file itself.
- `BannedSymbols.Io.txt` enforces it: `File`, `Directory` and friends fail to
  build in Core, Model, Serialisation, Drawers, Logic, Screens and the game's
  wiring. The host, its tools, Slang and UI keep their own files (fonts,
  textures, shader caches, icons); Core's `GamePaths` and `BinaryFile` are the
  two marked exceptions below Storage.
- A lower layer that needs something from disk declares what it needs (an
  interface such as `IParticleLibraryFile` or `ISvgArtSource`) and Storage
  provides it; apps hook those in at start-up with `GameFiles.Install()`.

## UI

### UI lives on the GPU (from 2026-12-17)

**Every UI made from now on runs on the Spine, the same as the game.** Its nodes are Spine entities (`ui.ui2d`,
`ui.ui3d`), and its layout, hit testing, state, animation and drawing are GPU systems. The one part allowed on the
CPU is complex text shaping.

- **Signals cross the Spine.** A press, a pick, a drag, a drop or a changed value is a Spine event or a change to an
  entity, handled by Spine systems. It never becomes a C# callback, a CPU-side copy of a control's state, or a
  CPU system that reads the world back to decide what the UI does next.
- **What only the CPU has goes through the inbox/outbox API.** A file, the native file dialog
  (`HostCore/HostFileDialog.cs`), the clipboard, the compiler, an asset's bytes: the UI writes the ask to an
  `outbox`, the host carries it out, and the answer comes back in an `inbox` that a GPU system reads. The host
  decides nothing on the UI's behalf.
- **No smuggling.** Nothing reaches the UI or leaves it by another route: no readback used as a side channel, no
  scalar, uniform or shared buffer standing in for an inbox, and no host code that peeks at the world to work out
  what the UI asked for.
- New UI pieces (controls, containers, docking, drag and drop, tables, grids, menus, gizmos) are added to the Spine
  UI library as they are needed, without asking first.

The CPU ECS UI below (`Xanadu.Ui`) is what the existing screens and tools are built on. Nothing new is built on it.
A screen or panel moves onto the Spine when it is reworked.

### The CPU ECS UI (existing screens)

UI there is ECS entities — `Rectangle`, `Text`, `TextStyle`, `ButtonVisual`,
`TakesInput`, `Toggle`, … — rendered by the `Xanadu.Ui` systems, written as a
tree of specs (`Xanadu.Ui.Tree`: `new Column(gap: Space.Md) { a, b }`, added with
`parent.Add(spec)`) and changed afterwards through the built nodes (`UiNode`); see
`Docs/ui-best-practices.md`. `UiBuilder` is the low-level factory behind it; the direct callers
left are the F2 shader tuner (a debug overlay) and the older animator panels
(`Screens/Animator`), which are not to be copied.

### The Spine UI library

- GPU UI is built on the Spine modules `ui.ui2d` (2D) and `ui.ui3d` (3D panels), under `Assets/Shaders/Spine/ui/`:
  nodes are entities carrying `UiNode`, `UiContainer`, `UiFlex`, `UiAnchor` and the rest, with `UiHovered`,
  `UiPressed`, `UiTakesInput` and `UiHidden` as tags, laid out, hit and drawn by ui2d's systems. The XSlang
  `ui.kit` / `ui.kit3d` libraries are the old paradigm (Docs/xslang/spine.md §8): nothing new uses them.
- Use ui2d's systems; don't hand-roll layout, pointer or drag state machines, or per-widget draw passes beside
  them. When a screen needs custom shading, input or compositing, add a system or a look that replaces or extends
  only the step that differs, keeping the widgets as entities.

### Roots and design space

- A scene draws under the canvas item its host gives it; it never owns the
  window or reads it.
- Author UI against the **1920x1080 design space, 16:9 only**. Do not read the
  window size in a scene and do not do per-control scale math; the host scales
  the whole surface. Relative layout (containers, anchors) is for different
  content, not for different resolutions yet.
- **A node's space has its origin at its centre, y down, not its top-left.** A free
  child (`Free`, `IgnoreLayout`), its `Position` and a `Shape`'s points all measure
  from the parent's centre: the top-left corner is `-size / 2`.

### Graphs

Any chart you hand me (timings, sizes, counts, before/after) comes from the grapher, never matplotlib, a
hand-made SVG or an HTML page: write a JSON spec to scratch and run
`dotnet run --project Tools/Graph -- <spec.json> --shot=<png>`, then show the PNG. Format and which kind to
pick: `Tools/Graph/README.md`. If it can't draw what you need, ask before working around it.

What a shader costs comes from the bench, in GPU cycles, never from frame times or a stopwatch: write a sweep spec
and run `dotnet run --project Tools/Bench -- <spec.json> --out=<scratch folder>`; it writes the grapher's spec
next to the numbers. Format: `Tools/Bench/README.md`.

### Debug views

Every debug view (F1–F4 engine, F6 gameplay, F9–F10 editor) takes its colours from `DebugPalette` in the UI
module, wherever the view lives. Add a missing colour there, never in the view.
The keys themselves live in one place, `DebugKeys`; see its comment for the bands.

### Hard coding

- Font sizes come from `UiType` (`Display`..`Caption`); control heights, gaps,
  borders and radii come from `UiMetrics`. A new screen carries no type or
  control size numbers.
- Author against `UiStage` (`Page()`, `Stage.Center`, `Stage.Bounds`), never a
  screen-size parameter. The stage is 1920x1080 and the host scales it.
- **Stop hard coding UI by not using containers, unless you have a really good
  reason. IMPORTANT**
- If the UI library is missing a feature you need (a control, a container
  behaviour, a scroll list, a tooltip…), add it to the Spine UI library (see
  "UI lives on the GPU"). Do not hard code around the gap with hand-placed rects,
  raw canvas draws or your own pointer reading.

### Layers

Every layer's z index is named in `UiLayers`, bottom to top. Add a name there and
pass it to `UiNode.Layer`; never pass a number or keep a local constant.

### Showing and hiding

Hide with `UiLayout.SetHidden` / `UiNode.Hidden()`, never by moving a node off
screen, painting it transparent or keeping a `Visible` flag. `UiHidden` is what
you author; `UiTreeEvents` keeps the native `Disabled` tag on the subtree, so every
query, the canvas and the parent's stack leave it out. `LayoutIgnore` only means
"visible, but placed outside the stack". `UiDisabled` is a greyed-out control:
drawn and laid out, but taking no input.

Queries skip hidden entities, so add `WithDisabled` when a system:

- **shows the thing it queries**, or it can never come back;
- **reacts to a press**: a press can land on a control that hides itself that
  frame, and the system still has to see it and let go of it;
- **collects parts to delete or restyle** that may be hidden.

A system that paints its own canvas from a panel's rectangle must check
`panel.Enabled` itself.

## Code

- Use agents to implement your logic, if you need them or consider them a better
  fit for your use case.
- Prefer splitting things into files within reason; `main` should not become too
  large.
- **400 lines per C# file, enforced by the build** (`Directory.Build.targets`,
  error XAN0400). Files that were already longer are held at their current
  length in `LineCap.txt`: they can shrink, never grow, and when one shrinks
  the build warns (XAN0401) until its entry is lowered. Never add a file to
  `LineCap.txt` or raise an entry; split a real type out instead (not a
  partial-class file; `#region` only to organise what's left).
- Lean towards arrow syntax (`=>`) when it reads well: one-expression methods,
  properties and getters. Keep a block body when the logic needs statements or
  an arrow would turn into one long hard-to-read line.
- Private by default. Anything that isn't part of an API is `private`, constants
  included; widen only when another type actually needs it.

## Verification

Prefer deferring test to the end of phase before a commit, as to not spend wasted time circling the drain 

- **Build:** `dotnet build` on each project touched.
- **Tests:** `dotnet test Tests/Xanadu.Tests.csproj`, `dotnet test UI/Tests` and
  `dotnet test Slang/Tests`.
  `Docs/host.md` §7 lists the failures that are already known.
  Tests matter, but they are slow and break the flow: run them between chunks of
  work, not after every edit, and comb over the failures as one batch.
- **No tests on particular shaders.** Shaders are content: they get rewritten or
  deleted, and a test pinned to one breaks with it. Test the language, compiler
  and runtime with snippets written in the test itself; a sweep over every shader
  in a folder (do they all compile?) is fine. Check a shader by eye.

### Stop, don't spiral

- Don't choke on a problem: keep going while each step narrows it down. Bisect
  (a setting, a layer, a frame, a half of the change) until you have a suspect,
  then fix it. Stop and report, with the shots and what you suspect, only when
  the steps stop narrowing: guesses that each rule nothing out are the spiral.
- Random or simulated scenes (particles, fountains, sims) never match frame for
  frame. A shot differing from an older shot is not evidence of a bug.
- Temporary probes (a log line, an outbox read back) are fine as bisect steps,
  each one asking a question the last answer raised. Take every one out before
  you call the work done.
- **The frame target is 240 Hz** (4.17 ms, `FrameTarget` in Core): it is a rhythm game. Judge a frame's cost
  against that, never against 60 Hz.
- **Perf:** `./run.sh devtools autopsy game|editor|animator|shaders` records a launch and
  opens the frame autopsy (`Docs/host.md` §5.10).

### Screenshots

Every exe reads its own frame, so a shot needs no focus and no visible window: a `--shot` run keeps its window hidden,
so it never takes focus or the keyboard (`XANADU_SHOW_SHOTS=1` shows it anyway).

**The game.** `--shot=<path>` saves frame 60 and quits (`--shot-frame=<n>` to
pick another); `--scene=<name>`, `--demo`, `--play[=<name>]` and `--editor`
pick where it starts. `F12` saves into `user://screenshots` on demand.

```bash
./run.sh game --scene=songselect --shot=<path>
./run.sh editor --shot=<path>
```

**Visual tests.** One test, a shot once it settles, exit code 0 or 1:

```bash
./run.sh visual-tests --visual-test=<slug> --visual-test-exit
./run.sh visual-tests --visual-test=<slug> --visual-test-shot=<path> --visual-test-full
./run.sh visual-tests --visual-test=all --visual-test-exit
```

**Tools.** `./run.sh animator`, `./run.sh shaders` and `./run.sh showcase` take
`--shot=<path>` too; `./run.sh` with no target asks which to start.

Screenshots and scratch files go **outside the repo**: your session's
scratchpad, or a temp folder. Never in the project folder, not even in
git-ignored ones.


## Memory

Auto-memory is for handoffs only: where an unfinished task stopped, what is
next, and anything the next session needs to resume it. Delete the note once
the task is picked up again. Rules go in this file, plans and progress go in
`Docs/`. Never save preferences, decisions or feedback as memory.

## See also

- `Docs/host.md` — the MoonWorks host: decisions, renderer, shaders, tools,
  perf tooling (GPU times, Autopsy) and what is left for later.
- `Tests/VisualTests/README.md` — the scene-test harness, its step model and flags.
- `Docs/ui-best-practices.md` — the UI house style: the `UiNode` model, the API at
  a glance, its defaults, and one worked example; Atlas is the full-size one.
