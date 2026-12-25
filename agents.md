# Xanadu agent rules

## Nothing is shipped

**We are developing a game, not maintaining a released one.** Nothing in this repo (shader, screen, file format, API, test or tool) has existing users to protect:

- Never frame work around "don't break existing X" or backwards compatibility. No compatibility layers, shims, fallbacks for old data, or legacy paths kept beside the new one.
- Existing code never constrains a design — rewrite, convert, or delete it when a better way exists.
- The bar for a change is that it does its job (judged by eye when visual) and costs no more, not that it is identical to before.

## Architecture

- **Always use the ECS — never skirt around it.** Friflo's own event mechanics (signals, `OnComponentChanged`, `OnTagsChanged`, `EventRecorder`) *are* the ECS; this bans custom side channels, not those.
- Local ECS docs: start with `Docs/ecs/README.md` and look types up with `python3 Docs/ecs/lookup.py <Type>` (the gitbook is tutorials only: <https://friflo.gitbook.io/friflo.engine.ecs/documentation>).

### ECS essentials

1. **Queries run through `IEach` structs by default** (`Friflo.Engine.ECS.Boost`): write `struct : IEach<…>` (`Execute(ref T1, …)`) or `IEachEntity<…>` (`Execute(ref T1, …, int id)`, entity via `store.GetEntityById(id)`), run via `query.Each(new S(…))` / `EachEntity`, put inputs in fields, read results from the returned struct, and place structs at the bottom of the file. Step down to `query.Chunks` + `AsSpan256`/`StepSpan256` only for max perf. Never add new `ForEachEntity` lambdas or `query.Entities` + `GetComponent`; convert them on touch when editing a file anyway (don't sweep untouched files).
2. **`ToEntityList()` is only for tiny queries (~12 entities max**: sessions, editors, panels, dialogs) that need structural changes mid-loop. Content-scaling queries (`Store.Entities`, notes, items, UI rects, etc.) must use `IEach` + deferred `CommandBuffer`.
3. **Structural changes are deferred** via `CommandBuffer` (doing them inside a query throws `StructuralChangeException`). Use `CreateEntityBatch` / `EntityBatch` for allocation-free batching, and `EventRecorder` + `EventFilter` + `EntityEvent` for reactive structural events instead of polling/diffing.
4. **Parallel queries** (`query.ForEach(...)` → `QueryJob` + `ParallelJobRunner` + `RunParallel()`, with `CommandBuffer.Synced` + `Playback()`) pay off for arithmetic, not heavy structural changes.
5. **Archetypes & tags:** entities group by exact component/tag set. Filter cheaply with `Filter.AllTags` / `AnyTags` / `WithoutAllTags` / `WithoutAnyTags`. A component with only a `bool` or no fields is a tag.
6. **Relations & tree:** use `IRelation<T>` (`entity.GetRelations<T>()`) for multi-instance components; use the built-in entity tree (`TreeNode`, `AddChild`, `Parent`, `ChildEntities`, `TreeMembership`, `ChildEntitiesChanged`) for parent/child hierarchy — never hand-roll parent ids, links, or handle bags. Reorder with `UiLayout.MoveChild`, never `InsertChild`.

### Combinatorial components & the 240-type budget

**Banned: a component type whose only reason to exist is a name** (`Saw { Position }`, `AnimatorInfoPanel { bool Open }`, `EditorSidebar { Rect2 Bounds }`). A component is a data shape named for what it holds (`Open`, `Position`, `Size`, `Name`, `Owner`, `Subject`, `ListIndex`, `FilePath`; UI's `Rectangle`, `Text`, `FillColor`, `UiMaterial`, `PanZoom`); what it is *about* comes from tags, links, and the tree.

- **Budget: 240 component types per process** (`EcsBudget`, enforced at startup — Friflo's archetype key wraps at 256). Tags have their own 256, so variants cost a tag, not a component. Reuse existing atoms whenever shape and meaning match.
- **Enums on components:** keep only if it's a value; otherwise use tags (variant), typed Friflo signals (verb), or `Tags`/type reference (selector).
- **Intents are typed Friflo signals** (`entity.EmitSignal(new Pick(...))` + `AddSignalHandler<T>` on the subject's owner), never kind-enum envelopes or C# interfaces stored in components.

### Finding entities

Pick the right lookup — never scan the store, and never use obsolete `UniqueEntity` / `GetUniqueEntity` / `GetEntitiesWithComponentValue`:

- **Kind / singleton ("the editor", "the player"):** query its **tag**.
- **Lookup by key/value (layer, group, named switch):** `IIndexedComponent<TValue>` (e.g. `Layer` in `UI/Ecs/Ui/UiComponents.cs`) queried via `store.ComponentIndex<TComponent, TValue>()[value]` or `.HasValue<TComponent, TValue>(value)`. Prefer one shared enum/int key over one component per entity.
- **Pointer to a specific entity (owner, target, dragged item):** `ILinkComponent` (or `ILinkRelation` for many) indexing the target `Entity` — never a plain `Entity`, C# list index, or string/int id. Reverse lookups are free via `entity.GetIncomingLinks<T>()`.
- **Direct handle:** code that created or received an `Entity` keeps the struct handle directly and checks `IsNull` before use (`entity.Store` gets the store).
- **Parent / children:** the entity tree, not a link.

### The GPU is the sandbox

User-made content runs only on the GPU, so CPU code stays generic (moving data, sizing lists, dispatching passes). Never compute on the CPU what a GPU pass can (layout inputs, pass selection). Make GPU passes faster on the GPU, never by moving work to the CPU.

## Files

- **Serialisation** owns file formats (bytes in/out, no paths or disk). **Storage** is the only layer touching disk and hands out loaded values; callers never resolve paths themselves.
- Enforced by `BannedSymbols.Io.txt` across Core, Model, Serialisation, Logic, Screens, and Game (exempt: Host, Tools, Slang, UI, plus `GamePaths` and `BinaryFile` in Core).
- Lower layers needing disk access declare an interface (`IParticleLibraryFile`, `ISvgArtSource`, …) wired by Storage at startup via `GameFiles.Install()`.

## UI

### New UI lives on the GPU (Spine)

**Every new UI runs on the Spine**, written as frame lists (`Docs/xslang/frame-lists.md`), via `ui.ui2d` under `Assets/Shaders/Spine/ui/` (3D panels aren't ported yet) — nodes are Spine entities (`UiNode`, `UiContainer`, `UiFlex`, `UiAnchor` + tags `UiHovered`, `UiPressed`, `UiTakesInput`, `UiHidden`), and layout, hit testing, state, animation, and drawing are GPU systems. Only complex text shaping stays on CPU. The XSlang `ui.kit`/`ui.kit3d` libraries are obsolete (`Docs/xslang/spine.md` §8).

- **Signals cross the Spine:** presses, drags, drops, and value changes are Spine events or entity changes handled by Spine systems — never C# callbacks, CPU state mirrors, or CPU readbacks deciding UI behaviour.
- **CPU-only resources use the inbox/outbox API:** files, native file dialogs (`HostCore/HostFileDialog.cs`), clipboard, compiler, asset bytes — UI writes an `outbox` request, host executes it and replies via an `inbox`. No smuggling via readbacks, uniforms, scalars, shared buffers, or host peeking.
- **Extend the library, don't work around it:** use `ui.ui2d`'s systems and containers; add missing controls, containers, tables, docking, menus, tooltips, or gizmos directly to the Spine UI library without asking first. When a screen needs custom shading/input/compositing, replace or extend only that step while keeping widgets as entities. Never hand-place rects, draw raw canvas shapes, or roll custom layout/pointer state machines.

### Design space, layers & visibility

- **No monospace outside code.** Labels, buttons, tabs, menus, readouts and dialogs use the sans face (Spine `TextLine` default; never `mono: 1u`). Mono is only for source code and genuinely column-aligned tables.
- Author against **1920×1080, 16:9 only** (`UiStage`: `Page()`, `Stage.Center`, `Stage.Bounds`). Scenes draw under the host's canvas item, never read window size, and do no per-control scaling — the host scales the whole surface.
- **Node origin is centre, y-down** (`-size / 2` is top-left for `Free`/`IgnoreLayout`, `Position`, and `Shape` points).
- **Existing CPU ECS UI (`Xanadu.Ui`):** legacy screens/tools only (nothing new; migrate to Spine when reworked). Built via `Xanadu.Ui.Tree` specs (`parent.Add(spec)`) and mutated through `UiNode` (`Docs/ui-best-practices.md`); don't copy direct `UiBuilder` callers (F2 tuner). Use `UiType` for font sizes, `UiMetrics` for sizing/gaps/radii, `UiLayers` + `UiNode.Layer` for z-order (never raw numbers), and containers instead of hardcoded layout.
- **Showing/hiding:** use `UiLayout.SetHidden` / `UiNode.Hidden()` (`UiHidden` → `Disabled` subtree tag via `UiTreeEvents`), never off-screen offsets, alpha=0, or a `Visible` flag. (`LayoutIgnore` = visible outside stack; `UiDisabled` = visible, no input.) Queries skip disabled entities, so add `WithDisabled` when a system un-hides entities, handles presses on self-hiding controls, or deletes/restyles hidden parts. Canvas painters reading a panel rect must check `panel.Enabled`.

### Graphs & debug views

- **Charts:** generate via `Tools/Graph` (`dotnet run --project Tools/Graph -- <spec.json> --shot=<png>`, format in `Tools/Graph/README.md`) — never matplotlib, hand-made SVG, or HTML. Ask before working around a missing chart feature.
- **Shader cost:** measure in GPU cycles via `Tools/Bench` (`dotnet run --project Tools/Bench -- <spec.json> --out=<scratch>`, format in `Tools/Bench/README.md`), never frame times or a stopwatch.
- **Debug views** (F1–F4 engine, F6 gameplay, F9–F10 editor): colours come from `DebugPalette` (add missing ones there) and key bindings live in `DebugKeys`.

## Code

- Delegate logic to subagents when helpful.
- **400-line cap per C# file**, build-enforced (`Directory.Build.targets`, error `XAN0400`). Legacy files are capped in `LineCap.txt` (may only shrink; shrinking warns `XAN0401` until lowered). Never add entries or raise caps — split out a real type (not partial-class files; keep `main` small; `#region` only to organise what remains).
- Prefer expression-bodied (`=>`) members when concise and readable; keep block bodies when logic needs statements or would wrap awkwardly.
- `private` by default (including constants); widen only when another type needs it.

## Context

Tool output stays in the conversation for the rest of the session, so ask for only what you need.

- **Commands:** end anything that can print much with `| head`, `| tail` or a `grep`. Build and test output is grepped for errors and the summary line.
- **Files:** find the lines with `grep -n`, then read that range. Never `cat` a whole source file or re-read what you already have.
- **Screenshots:** open one per thing being judged, not one per run.

## Verification

- **Build:** `dotnet build` on touched projects only.
- **Tests — run your area, not full sweeps:** run only the test project for the area you touched (`Core/Tests`, `UI/Tests`, `Slang/Tests`, `XSlang/Tests`, `Audio/Tests`, `GpuBridge/Tests`, or `Tests/Xanadu.Tests.csproj`) and narrow with `--filter` to the relevant class/namespace (e.g. `dotnet test Slang/Tests --filter FullyQualifiedName~YourArea`). Batch targeted runs at the end of a chunk rather than after every step/edit. Save full test sweeps for standalone (non-partial) commits and pushes — never for intermediate steps or WIP commits that another commit will follow.
- **Subagents:** never run full test sweeps at all. Run only `--filter`'d tests for the exact area you changed (or build-only), unless your parent explicitly asks for a broader run before merging.
- **No tests on shipped shaders — neither individual shaders nor folder sweeps.** Shaders (`Assets/Shaders/`, `Assets/DocShaders/`, `Assets/Shaders/Spine/`) are content: scope shader tests strictly to language, compiler, lowering, and runtime **behaviour** using minimal inline snippets. Never add `ShippedEffectsTests`-style folder sweeps or tests pinned to shipped `.xs` files. Judge shaders themselves by eye.

### Debugging & perf

- **Bisect, don't spiral:** narrow down step by step (setting, layer, frame, half of the change) and fix the suspect. Stop and report (with shots + suspect) only when steps stop narrowing.
- Simulated/random scenes (particles, sims) don't match frame-for-frame; a differing shot isn't automatically a bug.
- Temporary probes (logs, outbox readbacks) are fine for bisecting — remove every one before finishing.
- **Frame target is 240 Hz** (4.17 ms, `FrameTarget` in Core), never 60 Hz. Profile launches with `./run.sh devtools autopsy game|shaders`.

### Screenshots & scratch

All exes render `--shot=<path>` hidden without stealing focus (`XANADU_SHOW_SHOTS=1` to show):

```bash
./run.sh game --shot=<path>                           # the launcher; also --stack=<module>, --tape=<name>, --shot-frame=<n>; F12 saves to user://screenshots
./run.sh shaders|showcase --shot=<path>               # ./run.sh with no target opens a menu
```

A hidden shot runs at full speed, so only show the window to judge how it presents. Run terminal commands blind, never with the
terminal in the picture: `XANADU_TERMINAL="vsync off;maxfps 0"` runs lines at launch and prints the answers to stdout
(`help` lists the commands; `terminal on` is for shots of the terminal itself).

**To click, drag, type or look at a screen, use the `xanadu-ui` MCP** (`Tools/UiMcp/README.md`): real SDL input into one running
exe, a picture and any errors after each action. It is the only way to fake input — never add scripted clicks or keys to an exe.

Put all screenshots and scratch files in **`~/.cache/xanadu/scratch/<task>/`** — never in the project folder (not even git-ignored), and
never in `/tmp` or the session scratchpad: `/tmp` is RAM here, so whatever is left there eats memory until a reboot.

- **Throwaway projects and `-o` builds go there too.** On the disk their libraries are hard links; in `/tmp` each build is an 850 MB copy
  (error `XAN0600`, `Scratch.props`). A scratch project imports `Core/Maths/Maths.props`, which brings that in.
- **Delete your task's folder when you finish**, keeping only what the user was pointed at. Delete frame dumps as soon as they are encoded or judged.

## Memory

Auto-memory is for **handoffs only** (where an unfinished task stopped and what's next); delete once resumed. Rules belong here, plans/progress in `Docs/`. Never save preferences, decisions, or feedback in memory.

## See also

- `Docs/ui-best-practices.md` — `UiNode` API, defaults, and worked examples (Atlas).
