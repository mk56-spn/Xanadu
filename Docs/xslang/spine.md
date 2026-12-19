# The 3-Doll Matryoshka ECS Spine

> What is left to build for the Xanadu shader & rendering system (`XSlang/`, `Slang/`, `GpuBridge/`, `Spine/`,
> `Rendering/`). Status: **Phase 6 — the cutover (§8)**. What is done is in the code and the git history, not here.

---

## 1. The Core Axioms

1. **Everything on the GPU is either an Entity or a System.**
   - **Entities** are pure data: components, tags, pooled GPU handles, and links to other entities.
   - **Systems** are pure code: functions over a domain of entities (compute, layout, sim, mesh gen, vertex deformation, fragment shading, image ops).
   - **Fixed-function hardware circuits** are the only transitions between domains: `Launch`, `Raster`, and `Merge`.
2. **One bridge between CPU and GPU: `CPU ECS ↔ GpuBridge ↔ GPU ECS`.**
   - A dedicated, build-enforced C# project (`GpuBridge`) holds the *only* interface between Friflo (CPU ECS) and the Spine (GPU ECS): typed `Inbox<T>` and `Outbox<T>` channels.
   - CPU projects (`Logic`, `Screens`, `UI`, `Tools`) reference only `GpuBridge` — never `MoonWorks.Graphics`, `GraphRunner`, or pipelines.
   - `Rendering` references only `GpuBridge` and `SpinePlan` — never game/UI internals. No side channels, no `HostFills`/`CopyGraphSteps`/`CanvasStack` backdoors.

### The 3-Doll Matryoshka

```
Doll 1: World Entities (persistent & 1-frame)
  │  World Systems: Sim, 2D UI layout/input, 3D transforms/culling,
  │                 Dynamic Mesh Gen, General Compute, Surface Pixel ops
  ▼  [Launch]  (GPU-bucketed indirect / DGC / meshlet)
Doll 2: Geometry Rows (ephemeral vertices / meshlets + parent Doll 1 Entity e)
  │  Geometry Systems: deform (to 1f FrameSlice), skin, project, meshlet
  ▼  [Raster]  (triangles → 2×2 pixel quads + Doll 2 info/Varyings + Doll 1 Entity e)
Doll 3: Fragment Rows (ephemeral pixels + Doll 2 Geometry/Varyings + Doll 1 Entity e)
  │  Fragment Systems: frosted_glass, holo_panel, neon_button, pbr_metal...
  ▼  [Merge]   (blend / depth / stencil / MRT / SV_Depth / discard)
Surface Entities (Offscreen 1-frame / Multi-frame / FinalFrame Epochs)
```

### Locked Decisions
- **Single ECS World:** 2D (`Ui2D`) and 3D (`Spatial3D`) are tags/components in one world.
- **Full Doll Ancestry:** Every Doll 3 fragment automatically knows **both** its Doll 2 origin (meshlet/primitive ID, `frontFacing`, interpolated `Varyings`) **and** its Doll 1 parent `Entity e` (for reading components, `MaterialRef`, and linked Surface/Buffer handles) — no manual ID smuggling in varyings.
- **Disk Loading:** Follows the same `Storage → Serialisation → CPU ECS → GpuBridge` path — loaded meshes, textures, fonts, and level data upload into pinned multi-frame `Buffer`/`Surface` slots and arrive in GPU ECS as typed Inbox rows/handles.
- **Surfaces & Buffers as Entities:** Pre-declared pooled slots (`1-frame` transient or `multi-frame` kept, plus optional `History` double-buffering and `Cached` dirty-bit elision). 1-frame data uses a single GPU **Bump Arena (`FrameSlice<T>`)**.
- **Fragment Binding:** Typed per-shader component on the entity by default, plus optional `MaterialRef` link to a shared Material entity.
- **Pass Ordering & Wall #1:** Automatic topological sort of Surfaces from `Target` / `Reads` links; mid-pass `FinalFrame` reads (`ReadsBackdrop` / `sampleScreen`) split `FinalFrame` into **Pass Epochs** (`@0 → Backdrop Mip Snapshot → @1` with `LoadOp.Load`).
- **MSAA & Depth:** `samples` (`1` or `4`) is a property on a `Surface` entity (toggled by user MSAA setting on `FinalFrame`). At `1×`, depth is directly sampleable; at `4×`, a 1× depth-only pass runs *only* if an active system reads depth.
- **GPU-Driven Dispatch:** `Opaque` draws bucket by `(TargetSet, ShaderId)`; `Ordered` / `Translucent` / `Stencil` draws sort by `(TargetSet, DrawOrder)` and switch pipelines in exact order via **DGC (`VK_EXT_device_generated_commands`)**.

---

## 2. File-Keeping: folders of things, files named for what they hold

A module's name is its path under `Assets/Shaders/Spine` (`game/swarm/hud.xs` is `game.swarm.hud`), and the shader
IDE shows the folders and files as they are. Top folders are domains (`engine`, `ui`, `game`, `editor`, `learn`,
`misc`). No file is named for its doll: a file holds one thing, its components, systems and look together when they
are one thing (`game/saw.xs`). A thing that grows past a file becomes a folder of files named for what each holds,
as many as it needs, each `use`-ing the ones it reads:

```text
Assets/Shaders/Spine/
  engine/
    package.xsp
    text.xs  particles.xs  rig.xs  timeline.xs  item.xs (Modulate, Unit)  behind.xs ...
  ui/
    package.xsp
    canvas.xs  world_view.xs  ui2d.xs  ui3d.xs  frosted_glass.xs  board_grid.xs ...
  game/
    package.xsp
    saw.xs  notes.xs ...
    swarm/
      package.xsp
      swarm.xs (what things are, the run)  grid.xs  ship.xs  bolts.xs  foes.xs  gems.xs  sparks.xs
      spawner.xs  draw_rects.xs  floor.xs  hud.xs  play.xs (uses them all: the one to open)
  editor/  learn/ (rich_text/ its own package)  misc/
```

A part another domain needs moves up to where both reach it (a material many things wear: its own file in `ui/` or
`engine/`). Two looks of one thing are two files with two names, never `look`, `frag` or `systems`.

### 2.1 Packages: manifests, visibility, qualification

A stack's closure is divided into **packages**, like a C# solution's projects/assemblies. A package is a folder under
`Assets/Shaders/Spine` holding a manifest, `package.xsp`:

```text
package game.swarm;
uses engine;
```

`package <dotted-name>;` names it (one per manifest); `uses pkg[, pkg...];` lists the packages it depends on (more than
one `uses` line is allowed; comments and white space are ignored). A module belongs to the package whose name is the
longest dotted prefix of its module path (`game/swarm/hud.xs` is `game.swarm.hud` in package `game.swarm`; a module in
no manifest's prefix is an error). The shipped graph is acyclic:

| package | folder | uses |
|---|---|---|
| `engine` | `engine/` (font/, rich/) | — |
| `ui` | `ui/` (includes `canvas.xs`, `world_view.xs`) | `engine` |
| `render` | `render/` | `engine` |
| `editor` | `editor/` | `engine` |
| `game` | `game/` (the files directly in it) | `engine` |
| `game.swarm` | `game/swarm/` | `engine` |
| `learn` | `learn/` (the files directly in it) | `engine` |
| `learn.rich_text` | `learn/rich_text/` | `engine` |
| `misc` | `misc/` (mannequin/) | `engine`, `render`, `ui`, `learn.rich_text` |

A cycle in the manifests is a compile error naming the cycle (`package dependency cycle: a -> b -> a`), as is a
`uses` of a package with no manifest. A file in package P `use`-ing a module of another package Q that P's manifest
does not list is an error at the `use` line. A file with no `module` (the synthetic entry `use module;` the host
compiles, and the CPU-components source) is outside packages and may use any module. A module whose path matches no
manifest also sits outside packages (the bench probes under `Tools/Bench/Spine`, compiled with a root outside
`Assets/Shaders/Spine`): it is unmangled, sees other packages' public names, and is not checked for a package
dependency.

**Visibility.** `public` on a top-level declaration (component, tag, event, relation, system, uniform, inbox, outbox,
pool, texture, sound, string, or a plain Slang function, struct, constant or type alias) makes it visible to other
packages; everything else is internal to its package. A file sees its own declarations and those of the modules it
`use`s directly: all of them when the module is in the same package, only its `public` names when it is in another
package. Using another package's internal is an error (`X is internal to package P; declare it public …`). Within one
package a top-level name is declared once (`X is declared twice in package P`); same-named internals in different
packages never clash and can compile in the same plan (`a.m.Spark` and `b.n.Spark`). Two `use`d modules exposing the
same public name make an unqualified use ambiguous: the error is at the use site and names both modules until the use
is qualified.

**Qualification.** Two forms, both resolved at the token level before lowering:

- **Alias:** `use engine.item as item;` imports the module under that alias only; `item.Modulate`, `item.textPut(…)`,
  `in item.Modulate m` name its public declarations. An unaliased `use module;` imports its public names unqualified.
- **Full module path:** any directly `use`d module can be qualified by its whole path: `engine.item.Modulate`,
  `game.swarm.Ship`. No extra `use` line is needed to disambiguate.

Aliases were chosen over C#-style `using namespace` because XSlang has no namespace declarations and `item.Name` is
already the shape of member access; an explicit alias (as in C#'s `using Item = engine.item;`) cannot be shadowed by a
local variable (the resolver gives locals and fields precedence), while the full path covers the rare qualification
that shouldn't touch the `use` lines. A call to a component or event name is rewritten when it is an XSlang constructor
(`add Comp(…) to e`, `emit Ev(…)`) or a zero-argument component value (`RichBeat()`); a non-empty call outside
`add`/`remove`/`emit` stays as written for the library, so a component may share its name with a library shape
(`game/spike.xs`'s `Spike` compiles beside `Spike(70, 80)`). A `string`'s derived `NameLength` is rewritten with its
string's emitted name.

**Lowering and readable names.** Phase 1 still lowers a stack's whole closure into one Slang header, so every
package declaration is mangled in the emitted Slang as `_xsp_<encoded package>__<name>` (`_xsp_game_dswarm__Ship`;
dots become `_d`, underscores `_u`), and `public` is blanked from emitted Slang helpers (one module; a public helper
couldn't name a private component struct). Names the CPU and IDE show stay readable: the plan's components, tags,
events, relations, lists, buffers, scalars, steps, looks and `Uses` map back to the authored names (when two
declarations in one plan share a name, `module.Name` disambiguates them), so the inspector, RESOURCES, pick/inspect,
carry-by-name across recompiles, the shader IDE's outline/go-to-definition and problems all see the source names;
problem messages from lowering and Slang are demangled. `Spine` plans cache the manifests in their key.

**Phase 2 (done 2026-12-18):** each unit is its own precompiled Slang module (`SpineUnitHeader`,
`SpineUnitModules`) named by a hash of its text, and every plan-wide number (ids, slots, offsets) is a link constant
(`SpineLink`), so a unit's text holds nothing another unit decides. An edit makes new modules for its unit and the units
importing it; every other module and every entry compiled against them is found again. One-line edit recompile:
gameplay_v6 2.4 s → 0.67 s, misc/text_input 3.3 s → 1.33 s, misc/ui_wall 2.6 s → 1.05 s.

---

## 7. Hardware and repo rules

### 7.1 Hardware & SDL_GPU / Vulkan Realities
1. **8-resource stage cap (`SlangShaders.MaxStageBuffers = 8`, `EffectCompute.MaxReadWrite = 8`):**
   Never bind entity buffers or Surface textures as individual descriptor slots. Keep **BDA buffer device addresses** (via `ListReach` uniform slot 3 / global header) and **bindless texture set 4** (`Spine/Device/DeviceLayer.cs`).
2. **`DeviceLayer` native protocol (`Spine/Device/DeviceLayer.cs` + `HostCore/Native`):**
   `VK_LAYER_XANADU_device` (`libxanadu_device.so`) provides BDA addresses, bindless set 4, `VK_EXT_device_generated_commands` (`Generate`/`GenerateDraw`), memory barriers, and pipeline disk caching. Currently commands are smuggled via `CommandBuffer.InsertDebugLabel("xdv:...")` and `CacheNext`/`Naming` use thread-local state — preserve that contract unless updating the native layer alongside it.
3. **DGC layout uniformity:**
   Every graphics or compute pipeline invoked inside one `GenerateDraw` / `Generate` DGC `PipelineSet` must share an identical descriptor & uniform buffer layout (same `NumUniformBuffers`, same global BDA + bindless sets).
4. **Triangle-only rasterizer:**
   The entire repo uses `PrimitiveType.TriangleList` everywhere (`Spine/SpinePipelines.cs`). There are no `LineList` or `TriangleStrip` pipelines; quads, grids, and curves are triangle-expanded in Doll 2 (`Lines` is only `CCW_Wireframe` for the IDE).
5. **Hardware derivatives (`fwidth`/`ddx`/`ddy`) & `SV_IsFrontFace`:**
   `engine/canvas.xs` (Loop–Blinn curves) and `engine/rig.xs` (mask clipping) require hardware barycentric interpolation and derivatives on Doll 2 → Doll 3 Varyings; derivatives must stay in uniform control flow before early branches/discards.

### 7.4 Repo Build Rules to Respect (`agents.md`)
- **400-line C# file cap** (`Directory.Build.targets`, `XAN0400`): never add to or raise `LineCap.txt`; split real types cleanly.
- **`XSlang/` must never reference `Xanadu.*`** (`XAN0500`), and **`GpuBridge/` must never reference `MoonWorks` or `Slang`**.
- **Disk I/O banned** outside `Storage` (`BannedSymbols.Io.txt`).
- **No tests pinned to specific shader files** (`agents.md`): test compiler/IR/runtime on inline snippets, plus folder-wide compile sweeps.

---

## 8. Phase 6 — Big-Bang Cutover (everything in XSlang, everything on the Spine)

**Rules for this phase.**
- Everything is XSlang, compiled by `SpineModules` → `SpineBackend`, run by `SpineRunner.RunFrame`. No shader goes
  through `StackLowering`/`StackBuild`, and no frame work goes through `GraphRunner`, not even for a while.
- **Staged, decided 2026-12-09:** the canvas and engine switch onto `ISpineWorld` first, stacks not yet ported keep
  the old path meanwhile, and the old path is deleted when the last one has moved (§8.6).
- UI rows, canvas items, particles and materials are **GPU-world entities** with components; layout, expansion and
  simulation are Doll 1 systems; geometry is Doll 2; looks are Doll 3 fragments (§2).
- **Not ported stays on the old path, untouched.** Something moves to the Spine only when it can be done
  entirely on the GPU. Never build CPU machinery to get it onto the Spine early: no CPU code that cuts, groups,
  classifies or prepares draws for a look, and no new CPU-side plumbing in `Rendering/Kept` beyond what the existing
  look path already has. If a port needs CPU help, it waits on the old path, and you report what the GPU side is
  missing. (Tried 2026-12-09 and reverted: `Ui/text_gradient` via CPU run cutting in `SpineUi.SendItems`.)
- **No gluing the old paradigm on.** The Spine does not learn `block`, `image`, `resource`, `query`, host-written
  `[Host] list`s, `each k given by host` draws or `LayoutRows`-style column bundles. Old engine code is not wrapped
  or pointed at entity columns: it is rewritten as entities and systems.
- Only **pure function libraries** are imported as Slang (`xanadu.math`, `sdf`/`shape`, `colour`, `curve`, `noise`,
  `ease` …). `ui.layout`, `ui.kit*`, `xanadu.store` and the other stack-shaped libraries are replaced by Spine
  modules (`ui2d`, `ui3d`, …).
- A system may declare **system-local lists** (`list T name[cap];` inside its body) where they pay for themselves.
  They are an optimisation inside a system, never a channel between CPU and GPU (that is `GpuBridge` only).
- Counts and conditions (`each i < n`, `repeat`, `when`) are evaluated **on the GPU** from world state: the runner
  dispatches indirect and never decides on the CPU which systems a frame needs (agents.md, "the GPU is the sandbox").

### 8.3 CPU side through `GpuBridge`
- [ ] `CanvasRenderer` shrinks to `SpineHost`; the final `CanvasRenderer.Draw` cutover and the deletions happen
      together in §8.6.

### 8.4 Content stacks
- [ ] Every stack under `Assets/Shaders/{Editor,Engine,Game,Games,Layers,Learn,Misc,Ui}` is rewritten into
      `Spine/` as §2 lays it out (Learn tutorials rewritten for the Spine dialect), or deleted if dead.

  The shape of a port: the stack's uniforms become a component in `<group>/<name>.xs` (field defaults as `= v`),
  its `shade` a look beside it that reads it plus `Modulate`/`Unit` (`engine/item.xs`) and
  starts with `ItemInput i = itemInput(px, m.colour, u.pixels);`. A look that returns early keeps its `shade` as a helper
  and merges its result. A look that reads the screen `reads backdrop` and wraps it as `Behind()` (`engine/behind.xs`).

  - [ ] **Mesh stacks:** decided in §9.3 item 3 (library shapes / `each point … of grid` / `each meshlet`), waiting on
        that compiler work. Every Learn tutorial is written as several files (§9.3 item 5).
  - [ ] **Needs a decision first** (see §9.3):
        Layers/* (13) and Ui/text_gradient — a look that changes the colour *so far* of another look or of an item's
        recorded primitives; Game/grass and Layers/sway — `deform` over an item's (instanced) mesh; the mesh stacks
        (Learn beat_tunnel, fold_on_beat, ocean, planet, tour_bends, tour_mesh, tour_mesh_2d, tour_mesh_more,
        tour_mesh_overlap; Misc ghost_trail, patterns) — built on `xanadu.mesh`'s `block` pools; text in a look
        (Editor probe_lanes); Editor image_view (screen + outboxes), which moves with its IDE panel (§8.5).
  - **Layers (2026-12-12):** the eleven of `Layers/` but sway are in `render/layers/` as §9.3 item 1 has them: a
    component with the old uniforms as fields (defaults kept) and one pure function, `float4 tintLayer(float4 c,
    ItemInput i, Tint t)`, which a look calls on its colour, in the order it wants. The rig's `xif_facing`,
    `xif_depth` and `xif_speed` are one shared `Pose` component (`render/layers/pose.xs`). The outline's component
    is `EdgeStroke` (`Outline` is a library shape). `misc/layers` shows each on a tile, and three chained on the
    last; checked by eye. Left: the animator setting `Pose` and the layers on its items, then the old `Layers/`
    deleted with §8.6.
  - A ported look draws once its row is above the Spine's line and the engine plan `use`s it (`SpineHost.LoadEngine`).
  - **Shader IDE panels (2026-12-09):** `editor.data_plot`, `editor.perf_lanes` and `editor.graph_board` are in the
    engine plan, and their panels are UI rows with a `UiMaterial` (the DATA plot and PERF lanes nodes, the board's
    backing and underlay children), so they draw on the Spine once the line passes the IDE's layers. A material's
    lists go to its look's inboxes of the same name (`SpineLooks`, `ISpineWorld.SendRows`). Left: the board's lines and
    boxes are still a raw canvas item (foreign), so above the line they would paint under its Spine backing; they need
    to be rows too. Editor image_view and probe_lanes wait on the IDE's instruments (§8.5).

### 8.5 Tools (the shader IDE as a game IDE: §12)
- [ ] `Tools/Shaders`, `Tools/Bench`, visual tests on the Spine.
- [ ] The IDE's `StackGraphView` / `PlanInspector` / `DataTableView` on `SpinePlan` steps, `DebugStepCut` and
      `ReadOutbox`; `WorkspaceExplorer` / `ShaderStacks` opening Spine modules (one file a module, `use` imports) and
      `ShaderStack.NewStack()`'s template.

### 8.6 The switch and the deletion (staged, decided 2026-12-09)

Still missing on the CPU side: `CanvasMaterial.SyncTo` sends global
scalars where the looks read components (only rows above the line get their look), and only SpineLab feeds
`engine.particles`.

**Staged by UI layer, top down.** The old path draws first and the Spine draws over it (`over: true`), so "layers ≥ k
on the Spine, the rest on the old path" keeps the draw order right at every stage. The line is `UiLayers.OnSpine`
(now `Confirmation`, 970). Each stage moves it down and ends with shots compared and the tests green.

1. **Left open from stage 1** (top layers):
   - A *foreign* item above the line (one with a material, runs, children, mounts, particles or copies:
     `ForeignPlace.Is`) stays on the old path, so it draws under the Spine's items, even ones below its z. Stage 2's
     materials as entities fix this.
   - The CPU still walks every mount's painted rows each frame to find what is drawn and what changed
     (`SpineUi.Collect`, `SpineRecordings`); only changed recordings and items go up (`canvas_record` keeps them).
2. **Menus and screens.** Each step ends green, and the line moves only once nothing *foreign* is left above it.
   Built: a row foreign only for a material whose stack has a port draws with the port's look (`SpineLooks`,
   `canvas_look_rects`), in one paint order with the canvas's runs, and the engine plan holds the menus' ported looks.
   **The paint order is the GPU's** (`canvas_order_rows` / `_scan` / `_total`): the CPU sends each drawn row's
   recording (in any order), its z and whether it is a look, and each mount's z and sequence; the GPU scans each tree's
   rows by paint rank, places a row among the other trees' by binary search, and cuts the runs at the looks
   (`canvas_look_rects`' `runEnds`). It also tags look rows `ItemLook` itself. Material values and textures go to the look's fields by name (the old stacks were renamed to the
   ports' names, decided 2026-12-09; a texture goes to a `uint` field as its bindless index); `Modulate` and `Unit`
   are worked out on the GPU from the laid world. Left from it:
   - **Not checked:** compile time and the pipeline count of the bigger engine plan, against the bench.
   - **Not covered:** matrix values, a material's views of subtrees (step 2), and a turned row (its `DrawRect` is its
     bounds: the profile editor's tilted card shows it once the line is below it) or a row's clip cutting its look.
   - Waiting for a port (F3's GPU tab lists them): `Ui/text_gradient` is step 1.
   1. **Layers as function chains** (§9.3 item 1). `Layers/*` and `Ui/text_gradient` become pure functions of a colour
      in `layers/`. An item's look calls its chain. A plain item (canvas primitives) with layers takes a
      look of its own: the canvas look with the chain applied, one generated look per chain in use.
      `Ui/text_gradient` (song select's banner) paints over a row's recorded text, so the row's primitives must
      draw apart from the canvas look's runs. **The GPU groups them**, never the CPU. The runs are now cut on the GPU
      (`canvas_order_*`), so what is left is a row kind that cuts a run of its own around its recording (as a look
      does, but drawing its primitives with its chain applied) and a canvas look per chain. Only `text_gradient` is on a menu; `Layers/*` are XIF nodes
      and decos (stage 3, out of scope).
   2. **Offscreen views and the post list.** `CanvasMaterial.Views` become `Surface` entities: the subtree is drawn
      into the surface (its rows' `Target`), and the look reads it. The post list becomes looks with `reads backdrop`
      over the stage.
   3. **Move the line** to `MenuBackground` (99), comparing shots of every visual test and of the menus.
3. **Game and stage layers:** particles, notes, rig.
4. **Delete the old path** and close the `Xanadu.Spine.Device` doorway (§11):
   - [ ] `CanvasRenderer.Draw` → `SpineHost.RunFrame` only.
   - [ ] Delete: `Rendering/Passes/*`, `Rendering/Frame/{MaterialViews,StepBuilder,CanvasFrame,CanvasCollect}`,
         `CanvasEffect`, `EffectCompute`, `CanvasPipelines`, `CanvasParticles`, `Resident*`, legacy `Slang/` lowering
         (`StackLowering`, `StackBuild`, `XsAccess`, `Build*`, `*Wrap*`, `WatchNodes`, `XsFixtures`, …), the old stacks,
         and their tests (replaced by Spine snippet tests).

### 8.7 World viewer
- [ ] **W7 The shader IDE in the one world.** Previews stop owning `SpineHost`s: each open IDE tab's content is entities
      in the host world, disabled or deleted when you switch tabs (a stress test of insertion and deletion). The open
      point, a world surviving a plan swap that changes its layout, is §12.3's carry (`SpineCarry`), done 2026-12-12.

---

## 9. Handoff for the Next Agent

### 9.2 How the Ports Are Written
- `engine/item.xs`: `Modulate { float4 colour; }` and `Unit { float pixels; }`, written by the CPU for every item. A
  missing one reads as zero (an invisible look), so the cutover must write both.
- Component fields default with `= value` (Slang member initialisers); a field defaulting to a library value
  (`colours.gold`) needs `import xanadu.colours;` in the Systems file, since each file compiles alone in the sweep.
- Package mangling keeps a component's emitted Slang struct distinct from a library shape of the same name, so
  `Spike` (`game/spike.xs`) compiles beside `Spike(70, 80)`; check `struct|namespace <Name>` in `Assets/Shaders/Library`
  only if an unqualified call could mean either.
- Text is `string Name = "first " "second\n";` (adjacent literals join; escapes `\n \t \" \\ \' \xNN`): its UTF-8 bytes
  as `static const uint Name[]`, four a word, low byte first, zero-padded, and the byte count as `NameLength`.
- **Rich text (`engine/rich/`, 2026-12-12):** BBCode-like markup laid and drawn on the GPU. An entity wears `RichText`
  (a byte range of the `richBytes` pool, em, spacing, colour, typewriter speed, alignment, tick sound), `RichState`
  (clock, hovered and clicked link, height) and a `DrawRect` to wrap in. `rich_layout` reads the markup on one thread an
  entity (style stack, word wrap, mixed sizes on a baseline, left/centre/right/justify, indent and bullets, typewriter
  timing, link hover and click) and writes each glyph three times (background, shadow and glow, ink) into its
  `DynamicMesh`; `rich_corners` moves glyphs (wave, shake, tornado, pulse, swing, bounce, spin, italic, reveal) and
  `rich_look` shades the font strip's field (bold, outline, glow, neon, shadow, gradient, rainbow, glitch, shimmer,
  underline, strike) and draws inline icons. The tags are listed at the top of `engine/rich/rich.xs`; `misc/rich_text`
  shows them all (`./run.sh game --stack=misc/rich_text`). Checked by eye. Left: a parallel layout for long texts.
- **Fonts on the GPU (`engine/font/`, 2026-12-12):** a font is its own file's bytes in a `pool Buffer … { bytes: }`
  (`fonts.xs`: Source Sans 3 Variable), and everything is read on the GPU: the table directory, cmap (formats 4 and 12)
  and hmtx (`sfnt.xs`), variations (`variations.xs`: fvar, avar, gvar deltas with IUP, HVAR), shaping (`shape.xs`:
  GSUB and GPOS, checked against HarfBuzz) and outlines (`outline.xs`). A text system asks for a glyph at a weight with
  `fontSlotOf` (a hash table claimed with atomics); `font_decode` decodes it at the start of the next frame from glyf
  into y-monotonic quadratic curves (composites by their components); `fontDistance` (`render.xs`) is the exact
  signed distance per pixel (nonzero winding, nearest curve by its cubic), which the rich look reads as it reads the
  mono strip's field, so every effect works on outlines too. `[font=sans]`, `[weight=N]` in rich text. Measured
  (Tools/Bench, spec in scratch, the demo): `rich_layout` ~12 M cycles a frame summed over threads, laying every text
  again each frame; `draw sort` ~14 M (§10.1's known cost); `font_decode` ~0.5 M. Fragment costs aren't lapped in
  Spine mode. Left: per-pixel curve bands.
- **Layout cache (`engine/rich/kept.xs`, 2026-12-13):** `rich_layout` hashes what a layout reads (the markup's bytes,
  every `RichText` field, the `DrawRect`) into `RichState.laid`; while it holds, the text's glyphs stay where they were
  laid, in a ring of rows (`rich_kept.glyphs`) its `DynamicMesh` keeps pointing at, and the frame only reads them back
  for the link under the pointer and the typewriter's progress. Nothing in a glyph depends on time: it holds `revealAt`
  on the text's clock, and the corners and the look work the reveal out from `RichState.clock`. The ring is never
  freed; a text's rows count as whole until the ring has gone round far enough to reach them, and then it lays again.
  Measured (Tools/Bench): `rich_layout` 16.8 M → 0.84 M cycles a frame on misc/rich_text, 27.3 M → 0.85 M on the tour,
  2.4 M → 0.24 M on the dialogue. The look, ~12.4 G cycles a frame (exact curve distance per pixel), is now the cost
  that matters.
- **Fallback and the code face (2026-12-12):** a character Sans has no glyph for (shaped to .notdef) is drawn by the next
  engine font that has one (`fontFallback`: Symbols 2, Emoji, Mono, with U+FE0F/FE0E presentation), at that font's own
  advance; the mono strip does the same past ASCII instead of drawing `?`. `[font=code]` (`RichText.face` 2) is JetBrains
  Mono's outlines, a code point a glyph, unshaped. A module-level variable given a value but not `static const` is a
  compile error: Slang makes it a uniform and drops the value (the dialogue's script tables read as zeros that way).
- **More looks (`engine/rich/effects.xs`, 2026-12-13):** `[fire]` (flames from the field read below the pixel through
  scrolling noise, white-hot ink), `[chrome]` / `[chrome=gold]` (a bevel from the field's gradient, sky over ground),
  `[emboss]`, `[inner]` (an inner shadow cast by the shadow's offset), `[hologram]` (scanlines, a rolling band,
  fringes, flicker), `[mark]` (a ragged highlighter stroke with rounded ends), `[spoiler]` (dust until hovered, a click
  keeps it open; it hovers as a link under `RichSpoilerBase` + its first glyph), `[blink]`, `[rotate=deg]` (a span
  turned about its middle), `[skew=x]`, `[cursor]` (a caret after the last glyph shown), and three reveals:
  `dissolve`, `burn` (an ember front) and `jelly` (a squashed landing). They ride in `RichGlyph.fx` / `shape` / `inner`;
  the reveal takes three bits. Demo: `./run.sh game --stack=misc/rich_effects`. Checked by eye.
- **Kinetic type (`engine/rich/path.xs`, `engine/rich/kinetic.xs`, 2026-12-13):** optional components on a rich text,
  read by rich_corners and rich_look. `RichPath` + a kind tag (`RichOnArc`, `RichOnQuadratic`, `RichOnCubic`,
  `RichOnSine`; none: a line) bends the laid box along a curve: x in the box is arc length (from `offset`, plus `speed`
  a second, aligned to the path's start, middle or end), y is distance across it, each glyph whole and turned to the
  tangent; `RichPathLoops` wraps it round (a ring, an endless banner). `RichBeat` kicks glyphs on a BPM clock (pop, hop,
  a stagger along the line, the bar's first beat harder) and thumps the whole text; its `clock` takes the song's seconds
  when a game sets it. `RichSung` is karaoke: every glyph shows from the start and the typewriter's timing becomes when
  each is sung, a fill sweeping across it with a bright front. `RichTilt` pitches and turns the text as a card in
  perspective, swaying; `RichExtrude` repeats the glyph's shape back along a depth, shaded near to far (a field read a
  step, so `steps` multiplies the look's cost on those pixels). Demo: `./run.sh game --stack=misc/kinetic_type`.
  Checked by eye.
- **Bent type (`RichPathBends`, `engine/rich/path.xs`, `engine/rich/pose.xs`, 2026-12-13):** beside `RichPath`, the
  letters themselves bend along the curve instead of riding it whole. Every per-glyph effect is affine, so
  `richPose` folds them into one invertible map; rich_corners takes the glyph's quad through pose then curve
  (`richPathBend`) and puts a quad, turned to the curve, round the result, padded by its edges' bulge. rich_look
  takes each pixel back: the nearest curve point (analytic for an arc; for the others the nearest table segment within
  the glyph's reach, then three Gauss-Newton steps), its arc length and distance across, then out of the pose, and
  shades the flat glyph there. Stems follow the curve's normal, letters fan on the outside of a bend and pinch on the
  inside, and every look (outline, extrude, gradient, marks, the caret) bends with them. No `RichTilt` on a bent text.
  Cost on `misc/bent_type` (bench, 1920x1080): rich_look 32.9G cycles a frame bent against 19.6G with the same texts
  rigid: ~1.2x the pixels and ~1.4x a pixel. Demo: `./run.sh game --stack=misc/bent_type` (a quadratic whose control
  point swings, rigid against bent on one arc, a looping sine ticker). Checked by eye.
- **Text input (`engine/rich/edit.xs`, 2026-12-12):** a rich text that also wears `TextEdit` is an editable field. Its
  text is `length` bytes of `richBytes` from `at` (room for `room`, `most` characters at most), stored as markup that
  reads as itself (a typed `[` is `[lb]`, `]` is `[rb]`), so it can be copied into any other rich text as is; while
  empty the RichText shows the hint bytes instead. The `TextFocus` tag takes the keyboard (a click inside gives it,
  a click outside or Escape takes it); Enter adds `TextSubmitted`, which stays until the text is edited again or a
  consumer removes it. `text_point` (after rich_layout): click, shift+click, drag, double click (a word), triple
  (all) place the caret from this frame's glyphs, found by `RichGlyph.source` (the markup byte a glyph or cluster
  came from, written by rich_layout); then it paints the selection into the glyphs' background layer and appends
  the blinking caret as one more background quad at the end of the mesh (no change to draw.xs). A field wears
  `RichOwnMesh` (text_point adds it): its text is laid fresh each frame into the frame arena, never kept by the layout
  cache, with a spare row after its layers for the caret. `text_keys`: US layout from `KeyBits` scancodes (shift, caps lock, keypad), backspace/delete,
  left/right/home/end (up/down are home/end), ctrl for words and ctrl+A, shift to select, key repeat (0.42 s, then
  30 a second); its edits show the next frame, caret and text together. Works on every face (the caret sits inside a
  ligature by interpolation). A system may type: after `text_typed`, scancodes (| `TextShift`, `TextCtrl`) into
  `text_keys.typed`. Demo: `./run.sh game --stack=misc/text_input` (a name field in Sans, a chat in the mono strip
  whose sent lines go into a rich text log); its `textInputScript` uniform (default 1) types a short script at the
  start, ending on a click and a selection, and stops at the first real key or click. Checked by eye. Left: SDL text
  input events (`SDL_EVENT_TEXT_INPUT`: other layouts, dead keys, IME) and the clipboard need the host; caps lock
  starts off (SDL sends no lock state with scancodes); no vertical caret moves, no undo, no Tab between fields, no
  horizontal scroll (a long text wraps in its box); an empty field with no hint has no glyph to put the caret by.

### 9.3 Decisions and Open Questions (all decided but 2)
1. **Layer composition — decided 2026-12-09: pure functions in a chain.** `Layers/*` and `Ui/text_gradient` change
   the colour an item already has (its texture, the look under it, its recorded text). Each layer is a pure function
   of a colour (and its inputs); an item's look calls its layers in order on its own colour. No extra draws, no screen
   copy.
2. **Deform (open):** `Game/grass`, `Layers/sway` move an item's (instanced) corners. A corner system over the item's
   `DynamicMesh` is the Spine's place for it, but the item mesh/instancer has no Spine shape yet.
3. **A Spine mesh library — decided:** a mesh is data on an entity, not pages in a pool. The shape is a component, where
   it sits is `Placement`, the look is its own component, and the GPU builds the corners. **An average author never
   manages meshlets; they can opt in.** Three levels, least control first:
   1. **Library shapes, no mesh code:** `add Sphere(radius: 100.0) to e; add Placement(at: p) to e;` plus a `Target`
      and a look. The meshlet systems for `Sphere`, `Torus`, `Cylinder`, `Sheet`, `Terrain`, `Lathe` and `Ribbon` ship
      in `engine/mesh.xs` and evaluate `xanadu.surfaces` in the mesh shader. Nothing is stored, so "cached vs
      live" goes away: a shape that only turns changes its `Placement` (a Doll 1 system), and one that moves reads `time`.
   2. **Your own shape, one point at a time:** `each point v of grid (32, 32) of entity e (in Flag f) { v.place(p); }`.
      The compiler lowers it to a meshlet system: it splits the grid, counts meshlets per entity on the GPU, sets
      `primId`, applies `Placement` and derives normals unless given. Primitive lists already have this level:
      a `DynamicMesh` list placed by a corner system (notes, timeline, rig).
   3. **Full control:** `each meshlet m (N corners, M triangles) of entity e`, for culling, LOD, shared memory across a
      group or custom topology. Level 1 is written this way.

   Built for level 3 (Docs/xslang/lighting.md §4): `parts <expr>` meshlets an entity counted on the GPU, `m.part` /
   `m.thread`, `with` tags, mesh pairs (a look with each meshlet system it shares a column with), `primId` = the part;
   `engine/mesh.xs` has sphere, capsule, sheet, patch and box, and (2026-12-12) torus (`TorusSurface` + `Radius` +
   `Thickness`) and open tube (`CylinderSurface` + `Radius` + `Length`), both in `misc/walk`; they cast no shadow yet
   (`render/shapes.xs` has no analytic torus or tube). Left: a `primId` per triangle, `Lathe`, `Ribbon` and `Terrain`
   (each needs its curve or heights as data on the entity), and a tapered tube.

   Level 2 is in (2026-12-12): `each point v of grid (a, b) of entity e (in …) [with T…] { v.place(p); }`
   (`PointGridDomain`, `XSlang/Compiler/SpineGrids.cs`). The body becomes a function of the point's uv on the body's
   own lines (`_spineGrid_<system>`; `v.uv`, `v.entity`, `v.place(p)` in the shape's own space), and a meshlet system
   over the same entities cuts the grid into engine.mesh's 8 x 8 tiles, places each corner by the entity's
   `Transform` (added as a column when not listed) and takes its normal from the points a step either side. The
   group works out a tile's points and the ring round them once each into group memory (121 calls of the body a
   tile, not 81 x 5), placed in the world once; the normals read the kept neighbours, clamped at the shape's edge.
   Columns are `in` only; a bare `return` in the body is an error (the function returns the point). `meshPointAt(id,
   px)` now takes the pixel: exact for the library's shapes, the corners' point and normal for any other. `misc/walk`
   has a flag written this way. Left: `primId` per triangle, normals given by the body, and a grid sized by the
   screen as the library shapes are. The mesh tutorials teach levels 1 and 2; one
   "going further" tutorial teaches level 3. The old `xanadu.mesh` pools, `MeshPage`, `launch grid … counts` and the
   shape-number `switch` are deleted with the cutover.
4. **Text in looks — decided 2026-12-09: looks print with `engine.text`** (the GPU font strip F3's GPU tab uses).
   `xanadu.text` reads host `[Global]` font buffers; Editor perf_lanes/probe_lanes print numbers.
   **Faces (2026-12-18):** the strip holds the sans face (top row, each cell's red its advance in quarter texels)
   and the mono face (bottom row). A `TextLine` is sans unless `mono: 1u` — mono is for code and aligned columns
   only (the world view's tables); UI labels never use it. Size a label's node with `uiTextBox(t)` /
   `textLineWidth(t)`, which walk the line's advances.
5. **Learn tutorials span several files — decided:** Learn is where habits form, so a tutorial is written the way real
   content is: a folder under `learn/` of files named for what they hold (§2), joined by `use`. A tutorial is named by
   its entry file, and the files it `use`s are the ones it shows. The IDE opens it that way: under `Spine/` every `.xs`
   is shown by its own name in its folder (`game/swarm/play.xs`), opened with the files it `use`s as tabs, each saved
   back in place (`ShaderStackStore`). Still to follow: `DocPage.Shader(path)` takes a stack folder.
   `Learn/README.md` moves with the tutorials and lists the files each one has.

### 9.4 Remaining Work (Ordered)
0. **§10's open steps** (overflow runs, the bench against the baseline), then **§8.7 W7** (the shader IDE in the one
   world).
1. The mesh library (§9.3 item 3): the compiler work, then `engine/mesh.xs`, then the mesh tutorials as
   multi-file tutorials (item 5). The other §9.3 questions, then the rest of §8.4.
2. **§8.5 remaining tools.**
3. **§8.6 cutover**, stage by stage.
4. **§12, the shader IDE as the game IDE**, in its own order (§12.9); its later steps lean on W7 and §10.6.

### 9.4b Passes, views and looks drawn into a pool (2026-12-10, Docs/xslang/lighting.md §6)
- **`each fragment px of entity e (…) [with …] into pool`:** a look drawn into every surface of `pool`, each entity
  that wears its columns and tags, whatever its `Target` (draw prep's `_spinePrepInto`). A look without `into` draws
  an entity into the surface its `Target` names, as before. One entity can so be drawn by several looks into several
  surfaces (the z-pass, the sun's cascades, a cubemap's faces, the light).
- **`passSurface`:** the surface the pass being drawn draws into (0 FinalFrame); `pool.slot(i).id` names a pool's.
- **Views per surface (`engine/view.xs`):** the eye is the `View` with no `Target`; a `View` whose `Target` is a
  surface draws that surface. `viewDrawing(view_find.found, view_find.drawing)` is the pass's view; the meshlets project
  with it.
- **`after:` on a surface pool:** `pool Surface frameLight[1] { …, after: frameAo sunShadow }` draws its passes after
  those pools' passes (names apart by spaces); otherwise passes go in declaration order (`SpineSurfaceGraph.Ordered`).
- A mesh pair's vertex struct is named for the pair (`_Vert_<system>_<pair>`): one meshlet system drawn by two looks.

### 9.4c Buffer pools and shader data files (2026-12-11)
- **`pool Buffer name[count] { type: T, rows: n[, file: "path"] }`** is a kept storage buffer of `count` slots of `n`
  rows, reached by its BDA slot from any system or look: `name[i]` over every row, `name.slot(s)` a slot's `T*` (for
  `InterlockedAdd`), `name.rows`, `name.count`. It starts zeroed. `type` and `rows` are required; it takes no other
  option (no history, life or cached).
- **`file:`** names a shader data file, `Assets/ShaderData/<path>.xsd` (`ShaderDataBinary`: `XSD1`, stride, rows, the
  row type's name, the rows). It goes the C# way: `ShaderData` (Slang) declares the store, `ShaderDataStore` (Storage)
  is the only code on the disk, and `GameFiles.Install` hooks it in. Every world fills the buffer from it when it loads
  a plan (`SpineDataFiles` → `IGpuBridge.SetBuffer`). A file whose row type or stride differs, or that holds more rows
  than the pool, fails the load loudly.
- **`bytes: "path"`** fills the buffer, read-only, with the raw bytes of a file under the game's `Assets/` folder
  (`Fonts/SourceSans3-Variable.ttf`), so the GPU can parse it itself (a TrueType font). Only on `type: uint`, never
  with `file:`. The world fills it when it loads a plan (`IShaderDataStore.ReadAsset` → `ShaderData.AssetWords`, zero-
  padded to whole words → `SetBuffer`); a missing file, or one larger than `count * rows * 4` bytes, fails the load
  loudly. It is never saved back (DATA skips it).
- **Saving:** `ISpineWorld.SaveBuffers()` asks the bridge for each file-backed buffer (`AskBuffer`); `SpineBuffers`
  copies it after that frame and hands it over once the fence is done (`TakeBuffer`), and the world writes it through
  the store (`TakeBufferSaves` says how it went). In the shader IDE it is the toolbar's DATA button. `learn/tour_data`
  shows it: paint on the preview, press DATA, and the next load paints it back.
- **Reading back:** `AskBuffer` also takes a system-local list by its generated name (`system__name`; `SpineBuffers.Readable`).
  The plan knows each list's and pool's row leaves (`SpineListSlot.Fields`, `SpineBufferSlot.Fields`, from the layout
  probe; nested structs as `a.b`, a type that is no struct as one leaf `""`), and `SpineRows` lays them out as columns:
  the shader IDE's DATA dock shows a running world's lists and pools so (Docs/engine.md §4, `SpineDataRead`).
  `AskSurface(pool, index)` / `TakeSurface` do the same for one image of a `pool Surface` (`SpineSurfaceReads`: the half
  last drawn of a History pool, scaled down to fit 1280×720, in the pool's own format). Components live per archetype, so
  IDE builds (`guardLoops`) add a step, `SpineKindRows`, that gathers up to 1024 rows of the asked component or tag
  (entity id, then its words) into the list `spine_kind_rows__rows`; the plan hides both from the IDE's lists.

### 9.4d Typed events (2026-12-18)
- **Declaration:** `event Hit { Entity target; float damage; }` (or `public event Hit { … }`) declares a row type and a
  one-frame stream; `event Hit[16384] { … }` sets its capacity a frame (default 4096, the most the one-workgroup sort
  handles is 16384; a larger cap is a compile error for now). Fields are plain Slang struct fields, as on a component.
- **Emit:** in a Doll 1 compute system's body, `emit Hit(target: e, damage: 3.0);` builds the row with named (or
  positional) arguments like `add Comp(… ) to e`; fields not given are zero. `emit` in a fragment, geometry, corner,
  point-grid or draw system is a compile error.
- **Consume:** `system take_hits after … each event h of Hit { … h.damage … }` runs one GPU thread per event emitted this
  frame; `h` is the row (a copy). Its count lives on the GPU: the dispatch is indirect from the stream's count, and the
  CPU never learns it.
- **Lifetime and order:** every stream's count is cleared as the frame starts. Every system that emits an event runs
  before every system that consumes it in the same frame. Emits are sorted deterministically between the last emitter
  and the first consumer by a generated sort step (`xanaduEventSort_<Event>`), keyed by the emitting system's index in
  program order, its thread's index and that thread's emit number for the event. A consumer that also emits the same
  event, or any cycle those edges create, is a compile error naming the systems.
- **Overflow and unused streams:** more emits than the capacity never write past the buffer and raise the world's
  events cap error (`SpineWorldFullException`, naming the event). A stream nobody consumes still compiles; its emits are
  dropped, with no runtime error.

### 9.4e The entity tree (2026-12-18)
- **What it mirrors:** Friflo's `TreeNode` and `AddChild` / `InsertChild` / `RemoveChild` (`EntityStore.Tree.cs`). Each
  entity has at most one parent and an ordered run of children. It is world state, not a component: there is no
  `TreeNode` to add, and a query can't filter on it.
- **Changes:** `add child c to p;` appends `c` to `p`'s children, `add child c to p at i;` puts it at index `i`, and
  `remove child c from p;` takes it out. `c` and `p` are entities or ids (`add child e to ids[k] at slot + 1u;`).
  Adding a child that has another parent moves it, as in Friflo. The statements are commands, as `add … to e` is:
  recorded in any Doll 1 system and played back after the step. The tree changes in that playback, and so does
  `treeChanges`. What is already so is not recorded: a child already under `p` (append), already at `i` (insert), or
  not under `p` (remove).
- **Reads:** `parentOf(e)` (none for a root), `childCount(e)`, `childAt(e, i)` (none past the last) and `childIndex(e)`,
  each on an entity or an id. Walk the children with `for (uint i = 0u; i < childCount(p); i++) childAt(p, i)`.
  `treeChanges` counts the playbacks that changed the tree, so a cache of anything worked out from the tree holds
  while it stands.
- **Order in one playback (deterministic):** Friflo applies changes one at a time; here every change in a playback
  lands at once, sorted by parent and then recorded order. An insert ends at the index it asked for, with an index
  past the end clamped to the end. Two inserts asking for one index go in the order they were recorded. Appends go
  after every child kept, in recorded order, and the children not moved keep their order around them. With one
  change to a parent a playback this is exactly Friflo's result. A mirror that sends every child's final index (as
  ui2d's ingest does) gets that order, whichever subset of rows it sends.
- **Despawn (Friflo's `DeleteNode`):** a despawned entity leaves its parent, and its children become roots, keeping
  their own subtrees. A change aimed at a child or parent that is dead after the playback raises the dead-target word,
  as an `add` to a dead entity does.
- **Caps, loud:** making an entity a child of itself or of one of its descendants, or a tree deeper than
  `SpineWorldLayout.TreeDepth` (1024), raises the world's `Tree` word: `SpineWorldFullException` names the entity and
  says which (tripped on the GPU by `SpineCapTests`). A parent's children sit in a heap-pool block (a power of two, at least 4), so a full pool raises the
  `Pool` word, and a full free list raises `FreeBlocks`. `FreePerClass` is 16384, because the tree frees a block per
  parent.
- **Storage:** an id's row (parent, index, count, block) is 16 bytes. Playback scratch: two 16-byte entries per command
  (rounded up to a power of two for the bitonic sort), the same again for block rewrites, and 4 bytes per change for
  despawns. The rows sit before `QueryState`, so a same-world copy keeps the tree, and a hot reload carries it.
- **Playback:** `SpineTreePlayback` runs only when a tree command or a despawn of a tree member is in the stream.
  Despawned members leave and removes apply first. Then each move or arrival leaves its old parent and is filed as an
  entry. The entries are sorted, and one thread per parent rebuilds its run (in place, or into a new block when the
  run outgrows its own). Kept children are rewritten in parallel. Old blocks are freed last, so no phase both
  allocates and frees.
- **ui2d** reads the tree: `UiNode` has no `parentId` or `rank`. The CPU mirror's rows still carry a parent and the
  index among its siblings, which `ui2d_ingest` turns into `add child … at …`. A child's slot in its parent's run is
  its `childIndex`, or the count of UiNode siblings before it when the parent also has children that are not nodes.
  Demo: `learn/tree.xs` (one green cell a step).

### 9.4f Relations (2026-12-18)
Friflo's `IRelation<TKey>` and `ILinkRelation` (`Relations/*`): an entity carries any number of a relation type, one per
key. Demo: `learn/relations.xs` (buffs keyed by kind, timed out and removed, a bar each; aims at other holders, dropped
when the target is despawned).
- **Declaration:** `relation Buff by kind { uint kind; float left; }` (or `public relation …`) declares the struct and
  names its key field; `relation Buff[1024] by kind { … }` sets how many rows the world holds (default 4096, at most
  8192). A key is one 32-bit whole number (`uint`, `int`, an enum) or an `Entity`; an `Entity` key makes it a link
  relation. Anything else (a float, a vector, a missing field) is a compile error. A relation is not a world kind: it
  costs no presence bit and no archetype.
- **Add and remove:** in a Doll 1 compute system, `add Buff(kind: 2u, left: 3.0) to e;` adds the relation or replaces
  the one under its key; `remove Buff[2u] from e;` removes by key (none there: nothing happens). Both are commands in
  the world's stream, played back after the step with everything else: deferred, and the last one recorded for an
  (entity, key) wins, as for components. In a fragment, geometry or corner system they are a compile error. An add or
  remove aimed at an entity the same step deletes is the dead-target error, as a component's is.
- **Read:** anywhere (systems, looks, helpers): `count<Buff>(e)`; `has<Buff>(e)` (any) and `has<Buff>(e, key)`;
  `get<Buff>(e, key)` (zero when absent, Friflo's `TryGetRelation`); `at<Buff>(e, key)->left -= dt;` writes in place
  at once, as `at<T>` does for a component (the void when absent; don't change the key through it); and
  `let all = relations<Buff>(e); for (uint i = 0u; i < all.count; i++) … all[i] … all.at(i)` in key order.
- **Every relation of a type:** `system tick each relation b of Buff of entity e { … }` runs a thread per row the world
  holds (Friflo's `QueryRelation`); `b` is the row, written back at the end of the body and before every `return`
  but for its key (as an `inout` or `out` column is), `e` its owner
  (`of entity e` is optional). Its dispatch is indirect from the rows' count and worked out after each playback.
- **Storage:** a type's rows are one array (value and owner id) sorted by (owner, key), with a count word; an owner's
  rows are a run found by binary search, so nothing costs an entity that carries none (no slab per id). Friflo keeps
  one archetype a type with a map from owner to positions; a map of per-entity arrays would be a heap allocation an
  entity on the GPU. Playback (one phase after values, every thread of its workgroup) gathers each type's commands,
  sorts them with the rows by (owner, key) in one workgroup (rows and a playback's commands together, hence the
  8192 cap), lets the first record of each (owner, key) decide (the latest command, else the row), and compacts the
  survivors in order. A type with no commands on a playback that deleted nothing is left alone.
- **Despawn:** a playback that deletes anything drops every row whose owner is no longer alive (Friflo's
  `RemoveEntityRelations`) and, for a link relation, every row whose target is no longer alive (`RemoveLinksWithTarget`).
  Without an index of incoming links that is a look at every row of the type; the seam is marked in
  `SpineRelationPlayback` for the incoming-link index. A link relation's key entity's revision is not checked; the owner's is (a stale owner handle reads no relations and records none).
  A dropped link row whose owner is alive raises `RelationRemoved<R>` when consumed; rows of a despawned owner raise
  nothing.
- **Caps:** more rows than a type holds, or more of its adds and removes in one playback than it holds rows, raise the
  world's relations cap error (`SpineWorldFullException`, naming the relation; tripped on the GPU by `SpineCapTests`).
- **Snapshots and carries:** a snapshot keeps every type's rows; a carry copies them only when the world is copied whole
  (same layout, same ids) and the type matches by name, key type, stride and capacity, else they start empty.

### 9.4g Structural-change events (2026-12-18)
- **Built-in streams:** command playback raises typed events of its own, consumed with `each event` like a declared
  event. The streams are `Spawned` and `Despawned` (row field `entity`), `Added<Health>` (component added; `entity`),
  `Removed<Health>` (component removed; `entity` and `old`, the component's value before removal),
  `TagAdded<Frozen>` and `TagRemoved<Frozen>` (tag added/removed; `entity`), `RelationAdded<Buff>` (relation row
  appeared; `entity` the owner, `key`, `value`) and `RelationRemoved<Buff>` (relation row disappeared; `entity`, `key`,
  `old`, the relation's value before removal). The names in `<…>` are declared components for `Added`/`Removed`,
  declared tags for `TagAdded`/`TagRemoved` and declared relations for `RelationAdded`/`RelationRemoved`; the wrong kind
  is a compile error naming the right stream, and the eight built-in names can't be used to declare an event of your
  own. Example:

  ```xslang
  system on_spawn  each event s of Spawned        { ... s.entity ... }
  system on_remove each event r of Removed<Health> { ... r.entity ... r.old ... }
  system on_buff   each event b of RelationAdded<Buff> { ... b.entity ... b.key ... b.value ... }
  ```

  These mirror Friflo's `OnEntityCreate` / `OnEntityDelete`, `OnComponentAdded` / `OnComponentRemoved` and
  `OnTagsChanged` (with `EventRecorder` / `EventFilter`); a consumer's domain is its filter.
- **What is raised:** playback folds each entity's commands first (every `(entity, kind)`'s last add/remove wins), then
  raises from the net result in its move phase:
  - `Spawned` once an entity that wasn't alive becomes alive and survives the playback (a GPU `spawn`, or a CPU
    mirror's first component materialising a CPU id); its components added in that playback also raise `Added` /
    `TagAdded`. An entity spawned and despawned in the same playback raises nothing.
  - `Despawned` when an alive entity is despawned. Its components and tags disappearing with it raise no `Removed` /
    `TagRemoved` (Friflo's delete event fires only delete; removal events are explicit `remove` commands).
  - `Added<T>` / `Removed<T>` / `TagAdded<T>` / `TagRemoved<T>` when a kind's presence bit in the entity's archetype
    key went from absent to present or present to absent. `add` / `set<T>` on an entity that already has the component,
    `remove` of a kind it lacks, and `add` on a tag it already has are no-ops at recording time and raise nothing.
  - **Not tracked:** in-place component writes (`at<T>(e)->field = …`, `inout` columns, `get<T>` reads) change no
    archetype and raise nothing; adding a component an entity already has writes in place and also raises nothing. A
    system's `out T` column and the CPU mirror's records that materialise a missing component do record an add and
    raise `Added<T>`. `r.old` is copied from the entity's old row during playback's move phase, before holes close.
  - `RelationAdded<R>` / `RelationRemoved<R>` when an `(owner, key)` row goes from absent to present or present to
    absent: an add replacing an existing key's value raises nothing, and a row dropped because the despawned entity
    was its owner raises nothing; a link relation's row dropped because its target was despawned raises
    `RelationRemoved<R>` for its live owner. A despawn stripping a live entity's link component aimed at it raises
    `Removed<L>` (§9.4h).
- **When and where a consumer sees it:** within the same frame. After a step that records commands, its playback runs
  immediately before the next step; every recording step that can raise a stream is ordered before the stream's
  generated sort step, and the sort step before every consumer of it (the same edges and cycle rule as §9.4d). A
  consumer whose own commands can raise the stream it consumes in the same frame — directly in its body or through a
  helper it calls — is a compile error naming the cycle, because its playback would raise the event after it read the
  stream; an in-place write is not a command and isn't a cycle. Events from a step are visible to a consumer in the same
  frame after that step's playback, ordered deterministically by the recording step's index in program order, then
  by the entity's id ascending, then (for a relation stream) by its key ascending. Counts are cleared as the frame starts, so a stream holds
  only this frame's changes. The carry/restore playback that rebuilds a world raises no change events.
- **Pay only for what's consumed:** a built-in stream exists only if some system consumes it: no plan slot, sort step,
  ordering edge or playback emit code is generated otherwise. A consumed stream has the default event capacity (4096
  rows a frame; the 16384 sort limit applies), its count lives on the GPU, and overflow drops the rows past capacity
  and raises the events cap error (`SpineWorldFullException`) naming the stream and count. The CPU never learns a
  count. Demo: `Assets/Shaders/Spine/learn/change_events.xs`.

### 9.4h Link components and indexed components (2026-12-18)
- **Declarations:** `indexed component Team { uint team; }` declares a component whose one `uint`, `int` or `float` field
  is its indexed value; `link component Owner { Entity target; }` declares one whose one `Entity` field links it to
  another entity (indexed by that entity's id). `public` works as on `component`. A body that isn't one field of the
  right type is a lint error.
- **Lookups (in any system body or helper):** `indexCount<T>(value)` and `indexEntity<T>(value, i)` give the count and
  the i-th source entity with that value; `indexRangeCount<T>(min, max)` / `indexRangeEntity<T>(min, max, i)` do the
  same over a numeric range; `indexValueCount<T>()` / `indexValue<T>(i)` list the distinct values. For a link `L`:
  `incomingCount<L>(target)` / `incomingEntity<L>(target, i)` are the entities linking to `target`, and
  `indexValue<L>(i)` gives the distinct target entities (so `indexValueCount<L>()` counts them). `indexEntity` /
  `incomingEntity` return `ENTITY_NONE` past the end. Using the wrong lookup for a kind, or naming a component that
  isn't indexed, is a compile error.
- **Query filter:** `each entity e (columns) [with …] [without …] where Team == 2u` (one value) or
  `where Team between 1u and 4u` (range) runs the dispatch over the index's bucket for that key; the other columns
  and tags are checked per entity. `where Owner == target` works on a link component too (the sources linking to
  `target`). The value (or min/max) is one key for the dispatch: it names no column or entity. A filtered system's
  args read the index, so it runs its own args entry before the step, after the index build.
- **Index shape, dirty tracking and build:** for each index some system or helper reads, a generated build pipeline
  (steps named `xanaduIndex_<Name>` and `xanaduIndex_<Name>_*`, hidden from the graph) runs at the frame's start, right
  after the CPU components step and before every authored system. The first step is a one-thread gate that reads the
  index's dirty flag (`meta[2]`): a change of the indexed component's values or membership, of a link component's
  target, or of a link relation's rows sets it — in-place `at<T>` writes, `add`/`set` (only when the value changed),
  `inout` column write-backs (only when the field changed), CPU component writes (only when a word changed), playback
  presence-bit changes (add, remove, despawn, link stripping and carries), relation playback, and world init/restore.
  On a clean frame the gate returns at once and every phase step's indirect dispatch is 0 groups, so an index at rest
  costs one gate thread. When dirty, the gate schedules a contention-free multi-workgroup build: for a component, a
  parallel id scan in 256-thread blocks (block counts, one-group block prefix, ranked scatter) writes `(key, source id)`
  entries in ascending source id order; another feature's rows are gathered in two passes through its gather body;
  then four stable 8-bit radix passes over the key (block histograms with warp-aggregated equal digits, a one-group
  per-digit prefix over blocks, and a stable scatter ranked within each wave) sort the entries (`key` in the high 32
  bits, source id in the low 32, the id order preserved by stability), and one workgroup compacts the distinct keys.
  Lookups binary-search the sorted entries as before. The index is a snapshot of the world as the previous frame left
  it and holds for the whole frame: in-place writes through `at<T>(e)->` or `inout` columns, and structural
  adds/removes/sets played back during the frame, show in the index at the next frame's start. Within a value, entries
  are ordered by source entity id ascending (keys are sorted numerically: raw bits for `uint`, an order-preserving
  sign-bit transform for `int` and `float`).
- **Caps and cost:** an index holds 16384 entries (the scene index holds the plan's world entity cap); more raises the
  world's index cap error (`SpineWorldFullException`, naming the index and the count asked; tripped on the GPU by
  `SpineCapTests`). Only indexes something reads are built: an indexed or link component nobody looks up costs no step,
  slot, buffer or header line, and a plan with none pays nothing. Each used index allocates its entries and radix
  ping-pong buffers (`SortSize` 64-bit rows each), its distinct values (`Capacity` words), its meta words and its
  block-count buffer (256 words a radix block, or one word a 256-id gather block).
- **Existing links:** `Target`, `Reads`, `MaterialRef` and `ThemeRef` are link components now (`Entity target;`);
  `DrawOrder` stays a plain `uint order;` component. `add Target(surface) to e` takes the entity as before, and code
  reading the field says `.target.id` (e.g. `engine/view.xs`). Deleting an entity strips the link components aimed at
  it from live entities (Friflo's `RemoveLinksWithTarget`): playback clears the link out of their folded key, moves
  them to the archetype without it and raises `Removed<L>` when consumed; a playback that deleted nothing skips the
  scan. The incoming index groups by target id as stored.
- **Seam for link relations:** another feature supplies rows through `SpineIr.IndexSources` (`SpineIndexSource`):
  `Kind = Link` keys by target entity id, and `Gather` is Slang run in `_spineIndexGather_<Name>(uint t)` for lane `t`
  in 0..255 (twice: a counting pass and a writing pass) that pushes each row with
  `_spineIndexPush_<Name>(uint key, uint sourceId)` in ascending source id order (contiguous lane chunks preserve the
  row order). `Prepare` adds its build pipeline, slots and header helpers like any indexed or link component, and
  systems then use `incomingCount<Name>` / `incomingEntity<Name>` on it.

### 9.4i Scenes, prefabs and saving (2026-12-18)
- **`[Saved]`:** `[Saved] component Health { int hp; float2 pos; }`, `[Saved] tag Marked;` and `[Saved] relation Buff by
  key { … }` mark what a scene keeps; the front end records the flag on the IR (`SpineIr`), and the plan lists the
  saved kinds and their field layouts (`SpinePlan.Saved`, `SpineSavedLayout`/`SpineSavedKind`/`SpineSavedField`:
  authored name, kind, field name, type, offset and size). `[Saved]` takes no value and is allowed on components, tags
  and relations only. Saved fields are `uint`, `int`, `float`, their 2..4 vectors, `bool` or `Entity`.
- **Scene membership:** an indexed `SceneId { uint scene; }` component (`engine/scene.xs` declares it public as
  `engine.scene.SceneId`) puts an entity in scene `scene`. The plan requires the `SceneId` index and adds a generated
  multi-threaded step `xanaduScene` (`SpineScene`, one workgroup of 1024 threads) with three built-in channels: the
  `uint` inbox `spineSceneIn`, the `uint` outbox `spineSceneOut` (8192 words: an 8-word response header then a chunk of
  up to 8188 words) and the `uint` ask outbox `spineSceneAsk` (a ring of 32 six-word rows). The index's capacity is the
  plan's world entity cap, not a fixed constant. A scratch buffer the host sizes from the scene itself
  (`ISpineWorld.ReserveSceneScratch`; state words first, then staging, a save's captured file and ids, a load's map or
  offsets) holds every scene operation's state; it is not part of a snapshot, so a held world keeps streaming.
- **Save:** a save start request (`number, op=OpSave, sceneId, 0, capacityWords`) lists the scene's entities through
  the `SceneId` index into scratch (ids sorted as the index orders them), computes each record's word count and the
  offset table by a parallel tile prefix sum, then writes the whole `.xscene` file image (header, offset table and
  every entity's record) into scratch in that one frame; later frames stream raw chunks from the captured image into
  the outbox. Structural changes to the scene after the start frame never reach the file, so a save is always one
  consistent frame even while the world plays. Scratch needs the file's total words plus the entity ids (used for link
  targets) after it: at 100,000 entities the 1,700,007-word file needs 1,800,071 words (≈7.2 MB); the first sizing pass
  needs only the offset table and temporary ids (`ScratchBase + 7 + 2n` words), so a start may ask for scratch twice.
  The file is header `XSCN`,
  version 2, total words, entity count, scene id, records-at; then an offset table of entity count + 1 words (each
  entity's record start, the last the file's end) and each record: local id, tree parent local id (0 none), sibling
  index, saved components (name, fields: name, type, word count, words; in plan declaration order), saved tags, saved
  relations (rows in key order; a link relation whose target is outside the scene is left out). Field values are by
  field name and type, so a load matches by name after a field is added, removed, reordered or retyped (new fields take
  their defaults, changed types are dropped). A link target (an `Entity` field or relation key) is stored as its local
  id in the scene, 0 outside it. A response is `number, status, sceneId` then five words: for a save chunk total words,
  file word offset, chunk words, entity count, 0; status 0 more / 1 last; status 3 asks for more scratch (needed words in
  the first word), status 2 is an error (code then arguments). A seek request (`OpSaveSeek`, `number, op, offset`)
  re-emits from an offset after a missed chunk. Chunks past one outbox response overflow nothing: the file streams.
- **Load and instance:** the host streams a file in inbox messages — a start (`number, op=OpLoad|OpInstance, sceneId,
  parent, totalWords, capacityWords, 0, chunkWords, words…`) then `OpChunk` (`number, op, offset, chunkWords, words…`) —
  into the scratch staging area; `OpReset` clears scene state. Once complete, the step validates the header and every
  record in parallel (magic, version, total words, entity count, offset table, local ids, tree parents and link targets,
  field word counts; unknown field types are skipped by their word count), reads the file's scene id, checks the entity
  count against the world cap and an instance's parent alive, then spawns fresh entities in batches bounded by
  `SPINE_CMDS` (ids claimed deterministically from the free stack or sequence in local order, creates recorded in
  parallel) and next frame applies each entity's `SceneId` (the target scene, or the file's when 0), saved components
  (`set<Comp>`) and relations (`add R`) whose name and field types match, saved tags, and tree links (`add child … at
  index` for children, an instance's roots under the parent) in batches bounded by the command and value caps. Unknown
  components, tags, relations and fields are skipped, not failed; the host compares the file with the plan's saved
  layouts (`SceneWarnings`) and reports each unknown name once. All of it is ordinary commands played back after the
  step, so `Spawned` / `Added` / `TagAdded` / `RelationAdded` fire as for gameplay and link targets resolve to the new
  entity ids. While the world is held (paused or EDIT), frames that stream file chunks re-run the held frame as a save
  does, but once the file is complete and the load is applying batches the host commits each frame
  (`SpineStage.SceneApplying` → `WorldRun`), so the batches accumulate and the load finishes; STOP still restores the
  snapshot PLAY took, which includes a load that happened as part of the edit. Every failure is loud: status 2 with an
  `Error` code (format detail, entity limit, dead parent, too big, empty, busy, bad chunk, bad offset) that
  `SpineScene.Describe` words; the host names the file.
- **Gameplay asks and `scene` declarations:** `scene Name = "path";` declares a scene file under `Assets/Scenes`
  (`Name` is a `uint` constant indexing `SpinePlan.SceneFiles`; the first declaration is the stack's own file). A Doll 1
  system asks the host with `sceneSave(file, sceneId)`, `sceneLoad(file, sceneId)` or `sceneInstance(file, sceneId,
  parent)`; each lowers to a row in `spineSceneAsk` (number from a per-plan counter, op, file index, scene id, parent id,
  frame), which the host reads and carries out through the same inbox/outbox protocol, reading and writing files through
  Storage (`Scenes.Store`). More asks than the ring holds overwrite old rows; the host detects the gap in ask numbers and
  reports it. The intrinsics need the scene step (an indexed `SceneId`) and are refused in fragment, geometry and corner
  systems.
- **Files and host:** the format is `Serialisation/Scenes/SceneBinary.cs` (`SceneDocument`, bytes in/out, no paths; words
  are little-endian, strings are a byte length then packed UTF-8 words; version 2 adds the offset table). Storage's
  `SceneStore` (`GameFiles.Install`) owns `Assets/Scenes/<name>.xscene` behind `ISceneStore` (`Slang/SceneFiles.cs`).
  `SceneHostSession` (`HostCore/SceneHostSession.cs`) is the host side: it loads a stack's first declared scene file on a
  fresh world, streams files in `HostChunkWords` (65,536) chunks, asks for scratch from each scene's size, collects save
  chunks (`SceneSaveWriter`, seeking after a missed response), validates with `SceneBinary.ReadWords` and writes through
  Storage, serves asks, and reports notices naming the file (the IDE's bar shows the last error/warning/success; the game
  exe logs errors and warnings to stderr). The scene scratch is not part of a snapshot, so every explicit restore
  (`SceneRun.Stop`, SNAP restore, rewind, LOAD WORLD, COMPARE's mirror restore) cancels the active and waiting scene
  operations, reports `scene <file> not saved/loaded: the world was restored` on the bar and sends `OpReset` before any
  new request, keeping the GPU scene state consistent with the restored world. `SceneStackFiles` names the stack's file
  from its first `scene` declaration.
- **Edit, play and stop in the IDE:** the game panel (`ide/game_panel.xs`) has EDIT, PLAY, STOP and SAVE SCENE in its
  SCENE menu; each is an `ideAsks` row carried out by `GameBarSystem`/`RunStripSystem` (`--then` accepts
  `edit`, `playscene`, `stopscene`, `savescene` for scripted shots). EDIT (`WorldRun.EditMode`)
  holds the world paused for editing; PLAY (`SceneRun.Play`) takes `ISpineWorld.Snapshot` of the edited scene world and
  starts the run; STOP (`SceneRun.Stop`) restores that snapshot, held paused in edit mode, cancelling any scene op in
  flight; SAVE SCENE queues the save for the loaded scene id, and `SpinePreview.Update` drives a held frame per host
  frame while a scene operation is busy (`SpineStage.SceneBusy`), so multi-chunk saves stream while held; a load or
  instance that is applying commits those frames instead of re-running the held one.
- **Demo:** `learn/scene.xs` (`scene Level = "learn/scene";`) with `Assets/Scenes/learn/scene.xscene` (a root and four
  `Box` children, two `Marker` tags, two `Link` relations); the boxes drift while PLAY runs, EDIT holds them, STOP puts
  them back, and SAVE SCENE rewrites the file.
- **Bench:** `Tools/Bench/Spine/scene_save.xs`/`.json` and `scene_load.xs`/`.json` run one 100,000-entity save or load
  through an in-memory scene store (`BenchSpec.Scene`), and Bench reports each entry's total cycles over the measured
  window (`cyclesTotal`). Measured (RTX 4060, 100,000 entities, 1,700,007-word file, 208 save chunks; load in 65,536-word
  inbox chunks): `xanaduScene` about 8–9e9 cycles summed over its threads for the whole save and load (median per
  frame 30.6M / 3.44M in the latest run). The `SceneId` index is now dirty-gated and rebuilt by the multi-workgroup id
  scan + radix build only on frames its entities changed: a clean frame's gate costs ~420 cycles a frame (0 groups
  dispatched for every phase), the save's total frame median fell 8.62G → 34.9M cycles (p10 7.1M, p90 66.8M) and the
  load's 1.97G → 8.18M (p90 8.54G → 0.40G); the index's summed cycles over the measured window fell 2.13e12 → 1.1e10
  for save and 3.14e11 → 1.6e10 for load, with one 100,000-entity rebuild costing ~1.0G summed cycles across its
  workgroups instead of 8.58G for the old single-workgroup bitonic sort.
- **Tests:** GPU snippets in `Slang/Tests/SpineSceneGpuTests.cs` (save → `SceneBinary.Read` → load into a recompiled
  plan with added/reordered fields, tags, tree and a link relation remapped to the new target id, change events; a prefab
  instanced twice under two parents; every malformed-file/error path reported; unknown kinds skipped; all three gameplay
  ask intrinsics), `SpineSceneHoldGpuTests.cs` (a held multi-batch load completes over committed frames; a save while
  scene records change shape every frame is one valid frame; a restore mid-load cancelled with `OpReset` leaves the
  snapshot's world and a fresh load succeeds) and `SpineSceneScaleGpuTests.cs` (100,000 entities round trip in chunks;
  208 outbox chunks); `Tests/Scenes/SceneBinaryTests.cs` for the format and `SceneWarningsTests.cs` for skipped-kind
  reporting; `XSlang/Tests/SceneTests.cs` for the declaration; `Tests/Shaders/SceneHoldTests.cs` for held-frame commit,
  STOP restore semantics and restore cancellation on the host.
- **Left:** none for the scene step itself; entity editing UI for scenes is still the inspector's field edit.

### 9.4j ui2d widgets: dropdown menu, virtualised table, thumbnail grid (2026-12-18)
- **Packages and public API:** the three widget modules live in `ui` (which uses `engine`); the demo modules live in
  `learn` (`learn.ui_widgets_demo`, `learn.ui_widgets_events`, `learn.ui_widgets_ui`, each `use`-ing the modules it
  names). Public API is what an app needs to build and drive them; node/state internals are package-private:
  - Shared (`ui/ui2d_click.xs`): `UiPress { target, button }`, `UiClick { target, button, mods }`, `UiModShift`,
    `UiModCtrl`, `uiRichUint`, `uiRichFixed`; `ui2d_widget_rank`/`win`/`apply`, `ui2d_label_sync` are internal.
  - Menu (`ui/ui2d_menu.xs`): `UiMenuDepth`, `UiMenuRoot`, `UiMenuButton`, `UiMenuItem { value, level }`,
    `UiMenuList`, `UiMenuOwner`, `UiMenuLabel { full }`, `MenuChosen { menu, item, value }`, and the scripting helpers
    `ui2dMenuOpen(menu, list, highlight)`, `ui2dMenuOpenSub(submenu, item)`, `ui2dMenuClose()`.
  - Table (`ui/ui2d_table.xs`): `TableMaxRows`, `TableMaxCols`, `TableMaxWords`, `TableColumn`, `TableRoot`, the
    `tableColumns` / `tableWords` / `tableLit` pools, the kinds `TableUint` / `TableInt` / `TableFloat` / `TableBool` /
    `TableEntity`, `TableNoSort`, `TableHex`, `TableSelect`, and `ui2dTableSelect(table, index, kind)` /
    `ui2dTableSelected()` / `ui2dTableTop()` / `ui2dTableFits()` / `ui2dTableScrollTo(row)`. Row/node components and
    state (`TableCellRow`, `TableHeader`, `TableResize`, `TableOwner`, `TableVisRows`, `TableSt*`) are internal.
  - Grid (`ui/ui2d_grid.xs`): `GridMaxItems`, `GridRoot`, `GridItem { id }`, `GridThumb { target }`, `GridSelect`,
    `GridDragStart`, `ui2dGridSelect(grid, index, kind)` / `ui2dGridSelected()`; `GridCell`, `GridMaxTiles`,
    `GridCaptionSize`, `GridBytesAt/Slot`, `GridSt*` are internal.
  The open/select helpers work because the small shared state (which menu/list/item is open, selection runs and
  pending requests) lives in private `pool Buffer`s that both systems and helpers read and write; large per-frame
  state (sort buffers, UI node handles, gathered item lists) stays in system-local lists.
- **Shared input and labels (`ui/ui2d_click.xs`):** `ui2d_widget_rank`/`ui2d_widget_win` keep `UiHovered` only on the
  topmost hit node (paint rank, then entity slot); `ui2d_widget_apply` keeps `UiPressed` and raises typed
  `UiPress { target, button }` and `UiClick { target, button, mods }` (`mods`: `UiModShift`, `UiModCtrl`);
  `ui2d_label_sync` writes a laid `RichText` + `UiNode`'s world box into its `DrawRect` so `engine.rich` lays it;
  `uiRichUint` / `uiRichFixed` write decimal markup into `richBytes`. Core `ui2d.xs` changes: `engine.input` import,
  and `ui2d_settle` falling back to a standalone stage mount driven by `inputPointer` when no `uiTrees` inbox is
  mounted (GPU-spawned trees hit-test with no CPU rows). `ui2d_draw.xs` adds `UiImage { surface, tint, radius }`, a
  look sampling a `Surface` entity in its laid box.
- **Menu (`ui/ui2d_menu.xs`):** the app builds the tree: root `UiMenuRoot`, `UiMenuButton`, popup lists `UiMenuList`
  with `UiMenuItem { value, level }` items, nested as deep as `UiMenuDepth` (4); every node links the root with
  `UiMenuOwner`, and labels carry `UiMenuLabel(full)` so hidden lists clear their `RichText` counts. Clicking the
  button toggles; click or hover opens an item's submenu; a leaf click raises `MenuChosen { menu, item, value }` and
  closes; an outside `UiPress` or Escape closes; Up/Down move, Right/Enter open, Left steps back. `ui2dMenuOpen` /
  `ui2dMenuOpenSub` / `ui2dMenuClose` open and close it programmatically (the scripted demo uses them).
- **Table (`ui/ui2d_table.xs`):** one `TableRoot` a world, on a node laid out like any other (a vertical container
  stretching its children). Its columns are `TableColumn`s in `tableColumns` (a 32-character name, a kind, 1–4 lanes, the
  row word the first lane is at, a width); its rows are `TableRoot.stride` words each in `tableWords`; bit r of
  `tableLit` lights row r (changed). Up to `TableMaxCols` (12) columns, `TableMaxRows` (131072) rows, only
  `TableVisRows` (48) row entities, rebound to the scrolled window; cells are mono `TextLine`s (a vector's lanes
  apart, floats fixed or scientific, cut with `~` to the column), the header sans. A paged table (`total` > 0) holds
  rows `first`.. of `total`: the scroll runs over all, rows outside the window show blank, and it doesn't sort; the app
  follows `ui2dTableTop` / `ui2dTableFits` to send the window. Sorting (`sortCol` a column, `TableNoSort` the rows'
  order) keys on a column's first lane (floats order-preserving, ints sign-flipped) and is a four-round 8-bit stable
  **multi-workgroup radix sort**: each round is a block histogram (256-row blocks, `groups` of 256), a one-group
  per-digit prefix over the blocks, and a stable scatter ranked within each wave; `(key, row index)` pairs travel as
  `uint2` through `sortA`/`sortB`. A header click sorts/toggles asc/desc, dragging a `TableResize` handle resizes its
  column (in `tableColumns`), the wheel over the table scrolls three rows a notch. Click, Shift-click and Ctrl-click rows
  raise `TableSelect { table, row, item, index, kind, count }` (`item`: the row's first entity column). Change detection
  is on the GPU: `revision`/`rowCount`/`cols`/`sortCol`/`sortAsc`/`total` changes run key init + radix + bind; scroll
  or fit changes run only the bind; header layout is gated on a dirty flag. `TableHex` shows integers and entities in
  hex. Its colours are the theme's (§9.4l2): rows alternating clear and well, lit rows in a wash of the accent, the
  selection, the header cells as controls (lit while sorted on), the sorted column's values in the accent.
- **Grid (`ui/ui2d_grid.xs`):** `GridRoot` places it; items wear `GridItem { id }` (its 0-up place: gather scatters by
  id, so ECS query row order does not matter) and `GridThumb { target }` (the `Surface` entity to show). Only
  `GridMaxTiles` (24) tile entities exist, each an `UiImage` tile plus a `RichText` caption, rebound on scroll; the
  wheel scrolls whole rows. Gather runs only when the item count or `GridRoot.revision` changes, bind only when the
  scroll/geometry or items change, so scrolling and selection never touch the items. Click, Shift-click, Ctrl-click
  raise `GridSelect { grid, item, index, kind, count }`; holding a tile and dragging past 4 px raises
  `GridDragStart { grid, item, index, at }`. `ui2dGridSelect` / `ui2dGridSelected` request and read selection. Its
  colours are the theme's (§9.4l2): the well behind it, tiles as controls (lit while selected), captions to match.
- **Demo:** `Spine/learn/ui_widgets` (entry `learn/ui_widgets.xs`; implementation `learn/ui_widgets_demo.xs`,
  `ui_widgets_events.xs`, `ui_widgets_ui.xs`): a 100,000-row sorted/scrolled/selected table, a 600-item scrolled grid
  with two selections and a procedural `Surface` pool, and the menu open on its Layout submenu at 1920×1080.
  `uiWidgetsRows` and `uiWidgetsScript` (default 1: the script drives opens, sorts, scrolls and selections through
  the public helpers; real input is untouched by the library). Open
  `./run.sh shaders --open=Spine/learn/ui_widgets --shot=… --shot-frame=900`.
- **Cost (`Tools/Bench/Spine/widgets_table.json`, probe `bench_widgets_table.xs`; `AutoLaps.Slots` raised 64→256 so
  stacks with more entries no longer merge the tail into the 64th slot):**
  - **Typed columns (2026-12-19):** at rest 0 rows 0.75 G, 25,000 rows 2.52 G, 100,000 rows 2.53 G (was 1.43 / 6.05 /
    6.21 G with four fixed RichText columns); re-sorting 100,000 rows every frame 5.36 G (was 9.00 G). The figures below
    are of the four-column table before.
  - **At rest:** 100,000 rows cost 4.83 G cycles/frame total; 24 rows cost 4.70 G; 0 rows cost 1.18 G. The table's own
    systems at rest are 0.00053 G (0.00063 G before header-layout gating; gather/sort/bind are 0 cycles); almost all
    of the 4.83 G is drawing the 17–24 visible rows (`rich_look` 3.45 G, `fill_look` 1.24 G). Nothing runs over the
    100,000 rows when the revision, scroll, sort and selection are unchanged. The demo at rest is 9.16 G with 0 rows
    and 9.27 G with 100,000 (looks ~9.0 G; table systems 0.00055 G, grid systems 0.00051 G). Grid gather/bind are
    likewise 0 at rest.
  - **Re-sorting 100,000 rows every frame:** total frame 19.51 G → 7.62 G. `ui2d_table_sort` (one-workgroup bitonic)
    10.42 G → radix passes 2.29 G (four scatters 0.44–0.53 G each, four histograms 0.08 G each, four scans 0.023 G
    each); `ui2d_table_gather` 3.67 G → 0.54 G (row entity ids as `uint`, no `TableRow` copy; `ui2d_table_init` 0.12 G
    removed for source 0); `ui2d_table_bind` ~0.001 G. Total table-system time on a resort frame 14.21 G → 2.84 G.

### 9.4k 3D move/rotate gizmo (`ui.ui3d_gizmo`, 2026-12-18)
- **Public API (`Assets/Shaders/Spine/ui/ui3d_gizmo.xs`):**
  - Components: attach `Gizmo { uint local = 0 }` to any entity wearing `Transform` (`engine.mesh`); optional
    `GizmoSnap { float move = 0.25; float turn = 0.2617994 }` snaps drags to scene units / radians (`0` = free).
  - Handles (`GizmoAxisX..Z`, `GizmoPlaneXY/YZ/ZX`, `GizmoRingX..Z`, `GizmoHandleNone`): constant screen size at any
    distance (`GizmoAxisPixels = 92`, `GizmoRingPixels = 78` in 1920×1080 design space).
  - Helpers: `gizmoDragging(target)`, `gizmoHoverHandle(target)`, `gizmoSetLocal(target, bool)`, `gizmoWorldPerPixel(v, o)`.
  - Events: `GizmoDragStart`, `GizmoDragged`, `GizmoDragEnd` carrying target, handle, local flag, before/after
    `position`/`angles`, drag amount, and `cancelled` (Escape or right-click cancels and restores the start transform).
- **GPU picking, drawing & step-4 undo integration:**
  - `gizmo_interact` ray-picks the closest handle on the GPU, builds the gizmo's `DynamicMesh` of screen-projected
    quads into a kept `pool Buffer` only when pointer/view/transform/space changes, renders it `[Opaque]` into its own
    surface layer for self-depth testing, and composites onto `FinalFrame`.
  - In IDE builds with step 4 (`SpineEdits`), `SpinePreview` enables `gizmoHostMode` and reads `gizmoEditOut` so each
    drag goes through `SpineEdit.Move` with a shared drag group (undoing an entire drag as one step, and issuing
    `SpineEdit.Undo` on cancel). Non-IDE worlds leave `gizmoHostMode` empty and mutate `Transform` directly on the GPU.
- **Demo & bench:**
  - Demo: `Assets/Shaders/Spine/learn/ui_gizmo_demo.xs` (`ui_gizmo_demo_scene.xs`, `ui_gizmo_script.xs`): three lit
    objects, click to move the gizmo, `L` to toggle world/local, scripted hover/move/rotate/select/local-plane drag
    (`./run.sh shaders --open=Spine/learn/ui_gizmo_demo --shot=… --shot-frame=360`).
  - Bench (`Tools/Bench/Spine/gizmo.json`, probe `bench_gizmo.xs`): 0 gizmos 8.0–8.5 M cycles/frame; 1 gizmo 44.7 M
    idle / 43.7 M active; 16 gizmos 0.56 G idle / 0.57 G active.

### 9.4l Dockable tabs and drag-and-drop (`ui.ui2d_dragdrop`, `ui.ui2d_dock`, 2026-12-18)
- **Generic drag-and-drop (`Assets/Shaders/Spine/ui/ui2d_dragdrop.xs`):**
  - Components & tags: `UiDragSource { uint kind; Entity payload }` starts a drag once pressed and moved past the
    threshold; `UiDropTarget { uint accepts }` (`UiDragAny = 0xFFFFFFFF`) receives `UiDropHover` while a matching drag
    hovers over it and draws a library halo (`UiDragHalo`, skipped for targets wearing `UiDropQuiet`); `UiDropMove`
    automatically adopts the dropped payload entity as a child; `UiDragGhost` follows the pointer and shows the
    source's `TextLine`.
  - Event: `UiDropped { source, target, payload, kind }`.
  - Helpers (for both pointer and scripted sessions): `ui2dDragBegin`, `ui2dDragTo`, `ui2dDragEnd`, `ui2dDragCancel`,
    `ui2dDragActive`, `ui2dDragSource`, `ui2dDragPayload`, `ui2dDragKind`, `ui2dDragAt`, `ui2dDragHover`.
- **Dockable tabs (`Assets/Shaders/Spine/ui/ui2d_dock.xs`):**
  - `[Saved]` tree structure: `DockRoot` holds `DockSplit { dir, ratio }` splits (with draggable `DockSplitter` handles,
    ratio `0.08..0.92`) whose leaves are `DockStack` tab stacks holding `DockTab` children (active tab tagged
    `DockTabActive`, header child tagged `DockTabButton`, content as any `ui2d` subtree hidden via `UiFlagHidden`).
  - Dragging a tab header (`DockDragKind = 1`) targets five `UiDropQuiet` drop zones per stack (`DockZoneInto` tab
    strip, `DockZoneLeft`/`Right`/`Top`/`Bottom` edge bands) with a live preview overlay. Dropping on a strip moves the
    tab into that stack; dropping on an edge splits the stack on that side; an emptied stack collapses its parent
    split. Every layout change is an entity-tree change so tab content moves with its tab.
  - Events & helpers: `DockTabMoved { tab, from, to, zone }`, `DockTabActivated { tab, stack }`,
    `DockSplitResized { split, ratio }`; `ui2dDockActivate`, `ui2dDockSetSplit`, `ui2dDockSplitterDown`/`Move`/`Up`.
  - Tab headers are as wide as their label (the header's first child's box) plus `DockTabPad` each side, at least
    `DockTabWidth`; splitters, the drop preview, the drag ghost and halo take the theme's colours (`ui.ui2d_theme`:
    edge, hover and accent for a splitter; lit, see-through for the preview and halo).
- **Demo:** `Assets/Shaders/Spine/learn/ui_dock_demo.xs` (four dock stacks + two drag-drop lists; `uiDockScript`,
  default 1, scripts tab move, edge split with collapse, splitter drag, and list-to-list item drop;
  `./run.sh shaders --open=Spine/learn/ui_dock_demo --shot=… --shot-frame=900 --pause=170|500`).

### 9.4l2 The look: type, controls and states (`ui.ui2d_theme`, 2026-12-18)
- One look for every ui2d panel, as data beside the theme's colours, so the same kind of element comes out the same:
  - Type (stage pixels, matching the CPU UI's `UiType`): `UiEmLabel` 14 for a control's or a row's words (buttons, tabs,
    menu items, tree rows, section headings), `UiEmCaption` 12 for readouts, notes and hints, `UiEmTitle` 16 for a
    card's names. Section headings are caps in `UiEmLabel`, `UiThemeTextDim` (as the CPU panels' `PlanRows.Heading`).
  - Controls: `UiControlHeight` 26, `UiControlPad` 8 each side of the words, `UiControlRadius` 4; `UiControlGap` 4
    between controls, `UiGroupGap` 12 between groups, `UiPanelPad` 6; `UiRowHeight` 24 for a tree's or a list's rows.
    `uiControlBox(TextLine)` (`ui.ui2d_draw`) is a control's box around its words: put it on the control (a container
    with main and cross centred, or main start and padding `UiControlPad` for menu items' words on the left) and
    `uiTextBox` on the words, so every control in a row is the same height.
  - States: `uiControlColour(pressed, hovered, lit, can)` and `uiControlTextColour(lit, can)`. A control that can't act
    is flat (its rest fill at half alpha, dim words) whatever the pointer does; lit (chosen, on, in front, a menu open)
    is the lit fill with lit words. Tabs, buttons, menu buttons and items, the project card and the explorer's head use
    them. A menu's list is framed in the edge colour so it stands out from the panel it opens over.
- No widget carries a colour or a size of its own: a new one reads these, and a retune is one edit here. The table and
  the grid moved onto it last (2026-12-19; checked by shot on `Spine/learn/ui_widgets`, `--size=1080`: the table's
  selection in the lit fill, alternating rows, the sorted Score column in the accent, the grid's selected tiles lit).

### 9.4m Collision detection (`engine.collide`, 2026-12-18)
- **Public API (`Assets/Shaders/Spine/engine/collide.xs`):**
  - Components: `Position { float3 at }`, optional `CollisionLayer { uint layer = 1u; uint mask = 0xFFFFFFFFu; }`, and
    one shape component: `Circle { float radius }` or `Box2D { float2 half }` in 2D (`z = 0`), `Sphere { float radius }`
    or `Box3D { float3 half }` in 3D. 2D shapes only meet 2D shapes and 3D only 3D; if an entity wears more than one
    shape, the first in order `Circle`, `Box2D`, `Sphere`, `Box3D` wins. Two colliders test when
    `(a.layer & b.mask) != 0 && (b.layer & a.mask) != 0`.
  - Events (capacity 16,384 rows/frame each, deterministic ascending `(a.id, b.id)` order, `a.id < b.id`, `normal`
    unit vector from `a` to `b`, `depth` penetration depth): `CollisionStarted`, `CollisionStayed`, `CollisionEnded`
    (`normal` and `depth` zero on end). Pairs match by full `Entity` handle (`id` + revision), so despawning ends
    contacts with the old handle and recycled ids start fresh.
  - Limits & overflow: `CollisionMaxColliders` (131,072), `CollisionMaxCandidates` (1,048,576), `CollisionMaxContacts`
    (262,144); `collisionOverflowed()` reports whether the latest frame overflowed a cap (and trips an IDE assert).
- **GPU pipeline:**
  - **Gather + rest skip:** one query per shape writes collider records and wave-reduces a fingerprint (count + two
    summed hashes) and the largest half-extent. When the fingerprint matches last frame, broad and narrow phases are
    skipped and last frame's contacts re-emit `CollisionStayed`.
  - **Broad phase:** uniform grid (`cell = 2 * maxHalf`) counting-sorted into a power-of-two cell table (256..131,072)
    with tiled spatial hashing (`16×16` in 2D, `8×8×4` in 3D) so neighbours sit close in memory. Each collider probes
    half of its `3×3` / `3×3×3` neighbourhood and tests AABBs so every pair is emitted as a candidate once.
  - **Narrow phase & diff:** exact circle/box2D and sphere/box3D tests produce contacts, sorted by `(a.id, b.id)` via a
    5-pass 8-bit radix sort and diffed against last frame's sorted contact list to emit `CollisionStarted`,
    `CollisionStayed`, and `CollisionEnded`.
- **Verification & demo:**
  - `Slang/Tests/SpineCollisionGpuTests.cs` checks all 2D/3D shape pairs, layer masks, deterministic ordering, handle
    revision/despawn semantics, rest-skip caching, and multi-thousand collider scenes against CPU brute force.
  - Demo: `Assets/Shaders/Spine/learn/collide.xs` (`./run.sh shaders --open=Spine/learn/collide --shot=… --shot-frame=180`).
  - Bench (`Tools/Bench/Spine/collide.json`, probe `bench_collide.xs`): 0 colliders 3.56 M cycles/frame; 10k moving
    sparse 0.25 G (at rest 0.20 G), dense 2.74 G; 100k moving sparse 5.38 G (at rest 8.22 G / dense 6.25 G), dense
    68.79 G.

### 9.4n Tree view (`ui.ui2d_tree`, 2026-12-18)
- Up to `TreeMostTrees` (4) trees a world: each app node wears `TreeRoot` (`which` tree it is, row height, indent, em,
  count, revision, draw order) and the app fills its part of the `uiTreeItems` pool (from `ui2dTreeItemAt(which, 0)`)
  with `TreeItem`s in pre-order (48-character name, parent's place, a key stable across revisions,
  `TreeBranch`/`TreeReveal`/`TreeCurrent`/`TreePickable`, RGBA8 colour), then bumps the revision. Every tree's state
  sits in the same pools at its `which`; the parallel passes take a thread an item of every tree and pass over a tree
  with nothing new, and the pack a group a tree. The IDE has three: EXPLORER (0), WORLD (1) and WORLD's table of
  archetypes (2).
- A list too long to send whole is **paged** (`TreeRoot.paged`, 2026-12-19): the app works out what shows and fills in
  `count` rows from place `first` of `total`, each with its parent's place and its depth (`TreeDepthShift`), dimmed
  (`TreeDimmed`) when it only shows for what is under it. It follows `ui2dTreeTop`, `ui2dTreeFits`, `ui2dTreeFolds` /
  `ui2dTreeOpenKey` and `ui2dTreeFilterWord`, and opens branches with `ui2dTreeOpen`. Rows stay at the page's edge until
  the next page comes; a key that moves past the page selects there once it does.
- The GPU keeps the folds by key (an 8,192-slot open-addressed set, so a list sent again keeps them), works out depth
  and what shows in parallel (a filter keeps matches and every item above them), packs the shown items with a
  one-group scan, and binds 64 row entities to the scrolled window. Arrivals with `TreeCurrent` select and follow only
  when the current item changed.
- Input: click selects and raises `TreeChosen` (buttons); the arrow (or a non-pickable branch) folds; wheel scrolls;
  once clicked the tree has the keys: arrows, Home/End/PageUp/PageDown, Enter, typed speed search (Backspace, Escape).
  `ui2dTreeRename(tree, key)` edits a name in its row, the whole name chosen (lit) so the first key typed or Backspace
  replaces it, Enter raises `TreeRenamed`; an item sent with `TreeRename` starts that way as it arrives, selected and
  followed (a row the app just made: the explorer's NEW STACK, + FOLDER, + FILE). `ui2dTreeTyping(tree)`,
  `ui2dTreeAnyTyping`, `ui2dTreeLetGo(tree)`, `ui2dTreeSelected(tree)`, `ui2dTreePointerAt(tree)` and
  `ui2dTreeItemOf(tree, item)` for apps; `TreeChosen` and `TreeRenamed` name their tree, so an app checks it is its own.
  Rows hide while the tree's node is hidden (a dock tab behind).
- Gotchas met: atomics don't lower on `pool Buffer` elements (only system lists), and helpers can't read lists, so
  the tree's state is pools written by one thread where it races.

### 9.5 Known Spine Authoring Gotchas (Save Yourself Time)
- **One `merge` per target slot:** every `merge` in a Doll 3 fragment takes the next target (MRT). Compute one colour
  across branches and merge it once.
- **Doll 2 corner systems return `SpineCornerOut`:** never write bare `return;` inside `each corner`.
- **Entity handles carry `id` and revision:** `spawn`, domains, event rows and accessors keep both; build one from an id
  with `entityOf(id)` (`Entity { id, 1u }` reads as stale after that id is reused). A stale handle (dead, or an id
  reused since) behaves as a missing entity through accessors: `has` false, `get` its zero, `at` the void pointer, and
  `set`, `add Tag`, `remove` and `despawn` do nothing; relations alike (`count` 0, `add R` and `remove R` dropped).
- **Helpers aren't lowered:** `sys.listName` and `inbox.count` rewrite only in system bodies (and their `merge`
  expressions), not in top-level helper functions — pass `T*` pointers or counts in (see `rigBent`, `editor.data_plot`).
- **Slang struct visibility:** components are emitted non-`public`; don't mark helpers taking a component `public`.
- **Uniform defaults:** `[Default(0)] uniform uint foo;` (not `= 0u`). Component fields take `= value`.
- **`eases.x` vs `ease.x`:** `eases.outQuad` is an ease value for `.eased(…)`; the function is `ease.outQuad(t)`.
- **400-line C# cap (`XAN0400`):** never touch `LineCap.txt`.
- **Colours handed to a plan are plain RGBA:** `DebugPalette` and other `UiPaint` colours are theme *roles* (alpha −1),
  which only the canvas resolves. Send `UiPaint.Resolve(paint, theme)`; a role sent raw draws nothing (alpha ≤ 0).
- **Draw prep needs every `in` column of a look:** an entity missing one (a `DynamicMesh` not made yet) is not drawn by
  it; reading the missing column lost the device before.
- **`run.sh` from a script:** it reopens itself in a terminal without a tty; use `XANADU_RUN_WINDOW=1 ./run.sh … < /dev/null`.
- **Fast verification commands:**
  - `dotnet test Slang/Tests --no-restore --filter "FullyQualifiedName~Spine"` (library sweep + every Spine file)
  - `dotnet test XSlang/Tests --no-restore`
  - `dotnet test GpuBridge/Tests/Xanadu.GpuBridge.Tests.csproj --no-restore`
  - `dotnet test UI/Tests --no-restore --filter "SpineCanvasBridgeTests"`
  - `dotnet build Tools/Shaders/Xanadu.ShaderTool.csproj --no-restore` (also rebuilds `libxanadu_device.so` via `HostCore`)

---

### 9.6 Per-unit precompiled modules (packages phase 2, 2026-12-18)

A plan compiles in units (`SpineUnits`): one per package (or folder outside every package), cycles merged, each
after the units it uses; unit 0 (`spine`) is what the compiler declares itself. Each unit lowers to its own Slang
module (`SpineUnitHeader`): its declarations and accessors, which the plan's passes import, and its other helpers,
which only its own systems and its dependants' import. The runtime, the IDE's tools (instrumentation, laps) and the
plan's link module are modules of their own.

- **Link constants (`SpineLink`):** every plan-wide number (a kind, a slot, a cap, an ordinal, a pool's first id, a
  scalar's offset) is `extern static const` in the module that owns it, and the link module `export`s the values;
  Slang folds them in when it links an entry. A unit's text, and so its module, is the same whatever numbers the plan
  hands out.
- **Content keys (`SpineUnitModules`):** a module's name is its prefix plus a hash of its text, the compiler version
  and the library key; imports name dependencies by their keyed names. An edit makes new modules for its unit and the
  units importing it. An entry's cache key holds the values of the constants its own modules own, not the link module,
  so a number moving elsewhere in the plan doesn't recompile it (the step-4 edit step stays cached across code edits).
- **Slang limits:** a stored vector or matrix constant crosses modules as a getter (Slang 2026.21 can't hand one to
  another module); BDA slot indexing is inlined so `SpirvListAccess.Scan` sees exact slot reads and writes.
- **Measured** (one-line edit to recompiled): gameplay_v6 2.4 s → 0.67 s, misc/text_input 3.3 s → 1.33 s,
  misc/ui_wall 2.6 s → 1.05 s. Tests: `SpinePackageModulesTests`.

## 10. GPU Archetype Storage (Friflo mirrored on the GPU): what is left

### 10.1 Baseline to beat (measured 2026-12-09, dense layout, engine plan)

Before the archetype storage, every id cost **~770 B** up to the cap, whether used or not (65 536 ids ≈ 50 MB).
GPU cycles from `Tools/Bench` Spine mode (`Tools/Bench/Spine/ui2d.json`, `world_view.json`: a module spawning
`benchNodes` ui2d boxes in rows of 40, drawn by `ui2d_draw`), millions of cycles a frame, summed over threads:

| Entry | 1 000 nodes | 4 000 | 16 000 |
| --- | ---: | ---: | ---: |
| draw prep | 190 | 188 | 212 |
| ui2d_prep | 87 | 87 | 96 |
| ui2d_order | 739 | 769 | 807 |
| ui2d_arrange_level | 65 | 67 | 69 |
| ui2d_hit_large | 95 | 95 | 102 |
| ui2d_layout | 46 | 46 | 48 |
| ui2d_fill_rects | 115 | 115 | — |
| ui2d_text_rects (no text in the probe) | 51 | 50 | — |
| view_scan (world viewer over the same world, 1 000 / 16 000) | 709 | | 726 |
| draw sort | 9 042 | 8 939 | 9 191 |

**Bench caveat:** `ui2d.json` runs `rounds: 2` on a world that never shrinks, so every setting after the first 16 000
measures ~16k nodes. **The draw sort (~9 G a frame) is not a storage problem**: one workgroup a stream runs a bitonic
sort with a device barrier per step; noted for later.

### 10.2 Where Friflo's source is (read it; do not guess)

Only the DLL and XML docs are in `~/.nuget`. Clone the source into **your scratchpad** (never the repo), check out the
exact version the project references (`Friflo.Engine.ECS` **4.0.0-preview.2**), read only, never build or run it:

```bash
git clone --filter=blob:none https://github.com/friflo/Friflo.Engine.ECS.git <scratch>/friflo
git -C <scratch>/friflo checkout engine-v4.0.0-preview.2
```

### 10.6 Loud failure: what is not verified

The user's rule: **never fail silently on a cap.**
- **Verified 2026-12-12** with a probe module a cap, run in the shader IDE: ids, archetypes, heap pool, commands,
  added values, query archetypes, freed blocks, draws and recording threads each stop the world with
  `SpineWorldFullException` naming the cap. Two fixes came of it: a pool that couldn't grow an archetype lost the
  device (playback still counted the arrivals past the block; now playback stands still once the pool word is up),
  and draw prep's query matched every archetype, so any world past 256 archetypes failed (it now matches only
  archetypes wearing some look's key kind). The IDE no longer goes down with the world: the preview stops it and
  says why on the bar (`SpinePreview.Fault`), RESET runs it again.
- **Not verified:** `Meshlets` (needs a mesh pair past 4 096 meshlets), `Statements` (the IDE's loop guards stop a
  thread first; a game build would reach it), `Changes` (the same size as `Commands`, which trips first).
- **World growth and out of memory (2026-12-18).** The heap pool grows past the plan's `world { pool: … }`:
  playback preflights every block it will ask for (archetype growth and tree parents); a shortage raises the pool
  word **before any move**, and keeps the playback's command stream, value arena, change records, fold and tree
  entries in the world, marking it pending with the recording step and round. The world stands still until it is
  grown: systems, args and later playbacks see the pool word and do nothing, so nothing recorded is overwritten or
  run twice, and the frame's systems are not re-run. The CPU reads the header back (ignoring a frame still in flight
  from before the growth, whose pool-capacity word is stale), allocates a bigger world buffer (double, at least what
  was asked, up to a 32-bit buffer), copies the old one whole (pool last, offsets unchanged, BDA refreshed), stages
  `poolBytes` and clears the pool word; before the new frame's steps it dispatches the pending playback again,
  resuming at the pool reserve so the earlier phases do not run twice and structural-change events are raised
  exactly once under the original step. **That call finishes the cut-short frame** (2026-12-18): the steps after the
  one whose playback overflowed run with that frame's uniforms, inbox rows, event counts and frame arena, so what its
  earlier steps took or emitted (an input edge `input_ingest` consumed, an event) still reaches the steps after; it
  stages nothing new, and the host's input for it waits, staged, for the next frame. Before this the rest of the
  frame was dropped, which lost a press landing on that frame (the shader IDE's explorer menu). A frame that stood
  still in flight before the grow still started with its counts and arena reset (only the overflow frame's are kept). The shader tool catches `SpineWorldFullException` and shows it as the
  world's fault, staying up. Every Spine device buffer, transfer and texture goes through `SpineAlloc`: a null or
  oversized allocation raises `SpineWorldFullException` naming what failed and how big, never a null deref. Tripped
  on the GPU by `SpineGrowTests` (a small pool that overflows, a world too large for a device buffer, an
  allocation-refusing limit hook `XANADU_SPINE_ALLOC_LIMIT`, and a playback that overflows while spawning entities
  with components, a tag, a tree child, a relation and a despawn, then replays intact with each event once).
- Nodes past `UiMostNodes` are dropped without an error word. Content has no way to raise one yet.

### 10.7 Out of scope for the first pass (note, don't build)

Friflo's events (`OnComponentChanged`, `EventRecorder`), signals, relations (`IRelation`, `ILinkRelation`; now in, §9.4f), indexed
components, the entity tree (`TreeNode`; ui2d keeps `UiNode.parentId` as a plain id for now), `SoA` heaps, and

Friflo's events (`OnComponentChanged`, `EventRecorder`), signals, relations (`IRelation`, `ILinkRelation`), indexed
components, the entity tree (`TreeNode`; done: §9.4e), `SoA` heaps, and
`EntityBatch`. Each is a later mirror of the matching Friflo file. Events, relations and the tree are now planned:
Docs/engine.md §2, step 2.

### 10.9 Open steps

1. **The UI wall** (`misc/ui_wall.xs`, bench spec `Tools/Bench/Spine/ui_wall.json`):
   1. **Perf, if wanted past the old wall:** settle and gather are the component round trip the old wall didn't have;
      arrange_branches is the depth chain.
   2. At 1M rows the 2D version drew only captions. A cap may be hit late in growth. Check whether the bench surfaces
      `SpineWorldFullException`.
   3. The shaders tool (`--open=Spine/misc/ui_wall --fill`) shot an empty canvas. A Spine plan there
      needs looking at.
   4. Not ported from the old wall (deleted; last in `d219f281:Assets/Shaders/Misc/ui_wall`): per-kind blend
      materials, box stripes, caption text, pointer hits and controls.
2. **The host's idle Spine world** costs 0.59 ms a frame, mostly barriers (~2 µs each). Next levers: one args pass for
   every step whose args read only the archetype table (no `when`, literal rounds), ~0.07 ms; fewer playbacks than one
   per recording step, up to ~0.2 ms.
3. Slang tests have one or two `DocShadersCompile` (ui_2d) failures that change run to run and pass alone: a race on
   `ui.kit`'s constants (`UiDefaultLevels`).
4. ~~Overflow runs~~ (§10.6, done 2026-12-12 but for meshlets and statements).
5. **Bench again** against §10.1; report memory per entity and GPU cycles before/after with the grapher.
6. Then §8.7 W7.

## 11. The CPU side, boxed (`Spine/`, 2026-12-09)

The little the CPU does for the GPU world lives in its own project, `Spine/Xanadu.Spine.csproj`:
- loading a compiled plan;
- staging the bridge's inboxes, scalars and textures;
- recording the frame's passes;
- reading the outboxes back.

It stands on MoonWorks, Core, GpuBridge, Slang and XSlang only. XAN0503 stops it from reaching Rendering, HostCore, UI
or a game project.

**The one way in is `ISpineWorld`** (`Spine/ISpineWorld.cs`), made by `SpineWorlds.Create(device)`. Its members are
`Bridge`, `Active`, `Problem`, `World`, `Gauges`, `Font`, `Boot`, `Load`, `LoadSources` and `RunFrame`. These data types
go with it: `SpineWorldView`, `SpineWorldGauges`, `SpineFontStrip` (with the font's bridge names), `DebugStepCut` and
`SpineWorldFullException`.

The runtime behind it is `internal`, with no `InternalsVisibleTo`: `SpineHost`, `SpineRunner`, pools, pipelines, draw
prep, readback ring, uploads and surface graph. Its users today:
- `CanvasRenderer`, which holds the host's world;
- `SpineWorldViewer` (F3);
- `SpinePreview` (the shader IDE);
- the bench's `SpineTarget`;
- `SpineLab`.

**The doorway for the old code: `Xanadu.Spine.Device`** (`Spine/Device/`). It holds the device plumbing the Spine
stands on:
- `DeviceLayer`;
- `GpuTimes`, `GpuScope` and `.Scope(…)`;
- `GpuLaps`;
- `MipChain`, the backdrop pyramid blit;
- `GpuClocks` and `VulkanLayerChain`, which stay internal.

It is public only because code not yet on the Spine still reaches the GPU through it. HostCore takes it as a
project-wide using. **Port these onto `ISpineWorld` (or delete them with §8.6), then make the doorway internal:**
- HostCore: `HostApp`, `HostBeforeDevice` (standing the device and layers up: this may stay as a narrow device-setup
  API), `HostBurst`, `PerfDock`, `PerfTracker`.
- Rendering, all of it the legacy canvas path that §8.6 deletes: `CanvasEffect`, `CanvasPipelines`, `CanvasRenderer`,
  `EffectCompute`, `Gpu/FrameTargets`, `HostTextures`, `Passes/{ComputeNodes,DrawPass,GraphRunner,ImageDraws,ListAddresses}`
  and `PipelineDiskCache`.

---

## 12. The shader IDE as the game IDE (written 2026-12-12)

The shader IDE (`Tools/Shaders`, `HostCore/Tools/ShaderEditing`) is becoming where whole games get written: a stack
under `Spine/game/` is the game, its pools are the game's state, and the preview is where it plays. It was laid out
for one look beside its code. This section lists what a GPU-only game needs from it, so each need is met in the Spine's
terms before content works around the gap. The rules of §8 hold: the GPU decides, the CPU moves data, and nothing here
builds CPU machinery a GPU system could do. **The plan from here, and its rules (the game lives on the GPU; what may
cross the bridge while it runs), is Docs/engine.md.**

**Already there, to build on:** the preview takes the keys while it has them (`PlayStandIns`, `SpinePreview.Play` →
`SpineInput.Send` → `engine/input.xs`'s `KeyBits`); `PreviewExpand` grows the preview over the stage; `SpineSounds`
hears sounds from the world; pause, STEP, RUN 10 s, RESET and NODE ◀ ▶ (`DebugStepCut`); fixtures; PERF, DATA and
OUTPUT docks; INSPECT / UB / VALUE / COST / COMPARE; `LocalHistory` keeps a copy at each save; DATA saves file-backed
pools (§9.4c); song playback and file watching.

### 12.1 Layout: the game in the middle

The body under the header is the IDE world's dock (`ide/layout.xs`, Docs/engine.md step 7): the viewport is the GAME
tab's (16:9, as big as the tab allows), with its bar of ways to look at it over it; the code is the right stack's tab;
the explorer and resources over the WORLD tree are on the left, the inspector (problems, values, ENTITY) and DATA, PERF and OUTPUT under
the game; every tab drags to any stack or edge. F5 fills the window with the game and gives it the keys; the
header's GPU ms reads against the frame's 240 Hz budget; FIT / 1080 / 540 / 270 on the viewport's bar pick the size
the game renders at (Spine stacks). Left:

- [x] **The game is its own thing** (2026-12-18, Docs/engine.md step 3): `IdeGame` holds the game's world for the
      whole tool. The first Spine stack shown is the game and its recompiles keep its world; another Spine stack opened
      leaves it running and waits behind a lit PLAY <stack> (`--then=play`), which makes it the game, fresh and
      playing; a canvas stack's preview covers the game, which holds unseen and hushed until a Spine stack shows again.
      A stack just made in the explorer (NEW STACK / + STACK in a package folder: a module of the package that runs on
      its own, `SpineNewStack`) is claimed (`IdeGame.Claim`) and becomes the game at once; when the game's stack is
      renamed, moved or deleted, the next shown takes the game over (Docs/engine.md step 7).
- [x] **The game's bar on the IDE's own Spine world** (2026-12-18): `IdeWorld` runs `ide/game_bar.xs` with ui2d on a
      `SpineStage` of its own, beside the game's and never inside it (it isn't rewound, reset or recompiled with the
      game). PAUSE/PLAY, STEP, RUN 10s, -1 s, REPLAY, SNAP, BACK, RESET, TAPE and a track of the run so far (a press or a
      drag seeks) are ui2d nodes; a press is a numbered row of the `ideAsks` outbox that `GameBarSystem` carries out
      once on the game's run, and the bar's words come back in the `ideGame` inbox (the game's name, frame, clock,
      tape, reach start, what can be asked). `ui.ui2d_press` raises `UiClicked` and, on `UiDrags` nodes, `UiDragged`.
      `--then=tap:x:y` / `drag:x0:y:x1` press it with a scripted pointer, in the bar's pixels (`--then=pick:path` answers
      a file dialog in a shot). EDIT, PLAY, STOP and SAVE SCENE are buttons of the same bar (spine.md §9.4i), and it
      also has `-1 f` (step one frame back) and `SAVE WORLD`/`LOAD WORLD`, which ask the host's native file dialog
      (`HostFileDialog`) and hand the picked path to Storage's world backup store; the seek track spans the ring's reach
      (`reachStart` to the run's end) and seeks inside it. The bar is now the game panel
      (`ide/game_panel.xs`, 2026-12-18): the look bar, the viewport's place (`IdeSlot`, `idePlaces`), NODE < > and
      FIXTURE join it, SCENE and WORLD are `ui.ui2d_menu` dropdowns, every ask (presses, menu choices, the `IdeKey`
      shortcut table, the host's passed-on asks in `ideSays`) goes through `ide/asks.xs`, and its colours are the
      theme's (`ui.ui2d_theme`). Left: the inspector is CPU UI still.
- [x] **The code as a tab beside the viewport** (2026-12-18): every panel is a tab of the IDE world's dock; drag CODE
      onto the GAME stack's strip to stack them, or onto an edge to split.

### 12.2 Input: actions, focus, replay

- [x] **A key to give the keys back** to the code without the mouse (2026-12-12): Ctrl+Esc, while the game has
      them, focuses the code (`PreviewSystem`); games use Esc alone. The viewport's frame lights while the game has
      them (`PreviewExpand.ShowKeys`). Chosen without asking, and easy to move. Not checked by eye: a shot run
      can't press keys.
- [x] **Actions** (`engine/input.xs`): `Bind` entities (a key, pointer buttons, pad buttons and/or a pad axis),
      `input_binds` and `input_actions` filling the input entity's `Actions`. `SpineInput.Send` sends every pad plugged
      in (`inputGamepads`), gathered as one `Gamepad` on the input entity (sticks past a dead zone). Every Spine game
      keeps its binds in a shader data file (`pool Buffer … { type: Bind, file: … }`, a `Bind` spawned a row that
      `bindWorks`): `game/swarm/binds`, `misc/walk_binds`, `misc/ui_wall_binds`. Not checked by hand: a real pad.
- [ ] **Rebinding in the game.** A binds file is written by DATA today (or by a script); a rebind screen that writes
      the pool and saves it is game content, but wants a "which key is down" read from `KeyBits`/`Gamepad`. That read
      is done (2026-12-12): `keyFirstPressed(k)` (the lowest scancode pressed this frame, 0 for none) and
      `padFirstPressed(p)` (`PadNone` for none) in `engine/input.xs`; checked with an assert against a held key. Left:
      the screen, and saving the pool from the game (the IDE's DATA button does it today).
- [x] **Record and replay** (2026-12-12): a frame's input is a value (`SpineInputFrame`: key bits, pointer, pads;
      `SpineInput.Read` / `Send`). The IDE keeps every frame's input, clock, hand edits and tuned values (version 3) since RESET (`InputTape`, half an hour
      at 240 Hz); REPLAY starts the world again and runs it on the tape, then on live input. Recompiles keep the tape,
      so a replay runs the same play against edited code; BACK starts the tape again. Checked: a held key replays
      frame for frame in `misc/walk`; swarm diverges (its spawns ride on atomic order), as expected.
- [x] **A tape as a file** (2026-12-12): TAPE saves the input REPLAY runs on to `user://spine-tapes/<stack>.tape`
      (`InputTape`, kept by the host like its other tool files); `--tape=name` replays one from the start, in the IDE
      (the first stack shown) and in the game exe (`--stack=… --tape=…`). Checked: a tape made in the IDE replays
      there frame for frame, and in the game exe moves the ship the same way. A tape keeps the pointer in its target's
      pixels, so replayed at another size (the IDE's preview against the game's 1920x1080) it aims elsewhere. Not
      done: a tape as one of a stack's fixtures.

### 12.3 State across edits

A game's state is its pools. A compile that drops them sends the author back to replaying up to where they were, on
every edit.

- [x] **A compile keeps the world** (2026-12-12; surfaces and History 2026-12-18): `ISpineWorld.Load(plan, keep: true)`, which the IDE's recompiles of
      the running stack use (RESET doesn't); the bar says "world kept" or "components changed: world carried by name".
      `Spine/SpineCarry.cs` runs on the new plan's first frame, after its init and uploads. A world laid out alike (the
      same caps, components, fields and tags) has its archetype storage and the meta's counters copied whole; queries
      start over and find the carried archetypes. Otherwise the carry pass (`SpineCarryCodegen`, a thread an old id,
      reading the old world by address from a table at `CarrySlot`) records every entity again, the same id and
      revision, with each kind both plans name, its fields carried by name (gone: dropped; new or resized: default), and
      playback builds the new archetypes. Lists and `pool Buffer`s keep their rows by name and row type, so a `once`
      system's state carries and it doesn't run its first frame again. Kept surfaces (`life: multi_frame` or `history:
      true`; a History pool double-buffers: samples read the history half, passes draw into the current half, flipped
      each frame) of the same name, format and declaration have every texture and mip copied and History parity put
      back; one that changed or is new starts clear and the bar says so ("surfaces started clear: …"). Transient
      `one_frame` surfaces start clear on their next pass and are not carried. Left: a carry past the command or value
      caps stops the world loudly instead of spreading over frames; a list whose type changed starts empty without the
      bar saying so.
- [x] **Snapshots** (2026-12-12; RAM tier, clock, kept surfaces and History 2026-12-18): `ISpineWorld.Snapshot(slot)` / `Restore(slot)` /
      `HasSnapshot(slot)` / `SnapshotInfo(slot)`; the IDE's SNAP and BACK use slot 0. `Spine/SpineSnapshot.cs` copies
      the world buffer, the meta, every list, `pool Buffer`, relation rows and every kept surface pool's textures
      (`life: multi_frame` or `history: true`: all slots and both halves of a History pool, every mip level) at the
      start of a frame, with the clock they last ran at and each History pool's parity. A slot can spill
      asynchronously to host RAM (Docs/engine.md step 6): a download transfer buffer recorded in the snapshot's frame
      copies its buffers and textures, is mapped once the frame's fence signals (never waiting on the GPU), and is
      zlib-compressed (`WorldPack`, measured on gameplay_v6: 96,967,148 bytes → ~225 KB in ~23 ms off thread; on
      `misc/walk`, whose feedback look keeps `frameBright` 64×36 rgba16f, 18,432 raw surface bytes: 98,344,772 raw
      bytes → 235–348 KB packed, of which the surface section is 132–4,196 bytes) while the device buffers are freed;
      `SnapshotInfo` reports `InRam` and the compressed/raw sizes. A restore from RAM materializes device buffers and
      textures (unpacking and staging uploads; ~117 ms measured), then carries as a device snapshot would (an init that
      keeps the CPU's scalars, then the copy, or the carry pass by name when the code changed since), puts History
      parity and the clock back; true SNAP/BACK works while paused (`now` snapshots taken before a pending held-frame
      restore). Slots outlive plan swaps. `ExportSnapshot`/`ImportSnapshot` turn an in-RAM slot into `Core`'s
      `SpineBackup` bytes and back, and `WorldBackupFile` (`XWB3`) writes/reads them through `Storage`'s
      `WorldBackupStore` at the path a native file dialog picked (defaulting to `user://spine-worlds/<stack>.world`);
      the file records the plan identity, layout (including surface pools, enough to carry by name into changed code),
      clock, tape (its frames and whether they start at RESET), fill counts, kept surfaces' bytes and History parity.
      Loading puts the tape back up to the loaded frame, so REPLAY, `-1 s`, `-1 f` and the seek track's reach continue
      from there (a rewind before the ring's new snapshots restarts from RESET and replays the loaded tape). Surfaces
      still existing by name, format, declaration and resolved size (a screen-sized pool's size at restore) are
      restored, across code changes too; other kept surfaces start clear and the bar says so (`ISpineWorld.RestoreNote`,
      including a screen-size mismatch). Transient `one_frame` surfaces are cleared by their pass before anything reads
      them and are not snapshotted. Checked on GPU (`SpineSurfaceSnapshotTests`: a multi-frame Surface and a History
      feedback look accumulated over frames, snapshotted on device, spilled to RAM and saved/loaded through a world file
      restore exact surface bytes; a changed format or screen size starts clear and is reported while the matching pool
      restores; `SpineBackupTests`: tape frames round-trip through the world file) and by eye in the IDE on `misc/walk`
      and `gameplay_v6` (tape replay paused at frame 280 against frame 300 then `-1 s` to frame 280: preview
      pixel-identical, bar frame/time 280 / 14.29 s match; SAVE WORLD, RESET, LOAD WORLD: the tape resumes and `-1 s`
      replays it).
- [x] **The held frame** (2026-12-17, `WorldRun`): paused, no frame runs; the world before the held frame is a
      snapshot, so an entity edit, a tuned value, a recompile, a resize or a stop after another step runs the same
      frame again. Snapshots wait until the world is settled and keep which data files filled their pools; a restore
      refills the ones changed since. Back a second and a straight replay to the same frame are pixel-identical
      (gameplay_v6, swarm).
- [x] **A frame ring** (2026-12-12; RAM tier, long reach and `-1f` 2026-12-18), as snapshots plus the tape rather
      than a snapshot a frame: `FrameRing` takes a spilled snapshot (positive slot ids from 1, each in RAM once its
      readback completes) every 240 frames of the tape, bounded by the RAM budget setting `XANADU_SPINE_RAM_BUDGET_MB`
      (default 1024 MB); over budget it forgets the oldest, always keeping the newest. Measured on gameplay_v6 (~225 KB
      per snapshot), the ring holds 300 snapshots ≈ 68 MB, so it covers ≥5 minutes at 240 Hz with room to spare.
      "-1 s" puts back the last snapshot at or before the frame a second back (from RAM if spilled), replays the tape
      up to it and holds there paused; pressed again it walks back as far as the ring reaches (when the oldest
      snapshot is past tape 0 it stops rather than restarting from RESET; a stopped `Go` reports why on the bar; a
      loaded world whose tape starts at RESET may restart from RESET and replay it);
      "-1 f" (`WorldRun.BackFrame`) restores the nearest snapshot and replays the tape to the held frame minus one; play
      goes on live from there, the tape after it dropped. RESET, REPLAY and BACK empty the ring. The game bar's seek
      track (§12.1) now spans the ring's reach (`WorldRun.ReachStart` sent in `ideGame.reachStart`) rather than the
      whole tape. Checked by shot: going back a second and a straight tape replay to the same frame are pixel-identical
      on gameplay_v6 (preview region and bar frame/time match); `-1 f` moves back one frame; SNAP then BACK from paused
      works; SAVE WORLD then LOAD WORLD round trips through a picked world file with the clock, frame, tape and
      surfaces restored. Left: a direct keyboard shortcut for `-1 f` (it has an action entry); the ring's reach shown
      as numbers in the readout.

### 12.4 Seeing the world as entities

RESOURCES lists the plan's lists, values and images; a game's author thinks in entities.

- [x] **Pick and inspect** (2026-12-12): with INSPECT on, the pixel picked on a Spine stack names what is drawn there.
      The IDE's builds carry `SpinePick`: every look's fragment that paints there (alpha over 5%) on the final frame
      records its entity, depth, paint order and whether it is opaque; a one-thread system clears that each frame and
      copies the inspected entity's key, rows, relation rows and tree parent and children out. RESOURCES' ENTITY
      section (`EntityRows`) shows its id, revision, tags and each component's fields live, its relations (each type's
      rows, key and fields), and its tree parent and children (a press inspects a parent, child or link target), and
      offers the others drawn at the pixel (a press inspects one). On top first: ordered looks no opaque one hides,
      painted last first; then opaque, nearest first. On a world held still the first frame's pick can be empty; one
      more frame decides.
- [x] **Edit an inspected component** (2026-12-12): ENTITY's fields of up to four numbers are value fields (scrub,
      type, right-click resets); an edit writes that field alone into the world by name (`SpinePreview.Write`,
      `SpineValue.SetChannels` through `ISpineWorld.Add`), the rest of the row as the world has it. A field edited by
      hand stops following the world for 1.5 s. A system that sets the field every frame wins, as it should (swarm's
      HUD keeps the floor's `DrawRect` at the screen's size).
- [x] **World edits and undo on the GPU** (2026-12-18, Docs/engine.md step 4): an edit is a `SpineEdit` (spawn, delete,
      duplicate, tag and component add/remove, set, move, reparent, undo, redo), sent as a row of the IDE build's
      `spineEditIn` inbox and carried out by the generated `xanaduEdit` step before the frame's systems; the journal
      (`SpineEdits.Most` entries, a ring arena of what each replaced) lives in the step's own lists, so every restore
      puts it back too, and `spineEditOut` reports its state and the last outcome (`SpineEdits.Status`). Deleting takes
      the subtree and the links and relation rows aimed into it from outside, all put back by undo; a duplicate remaps
      links inside the copy. Sets and moves sharing a group join the newest entry (a drag is one step). The inspector's
      edits go through it (`SpinePreview.Write`); Ctrl+Z / Ctrl+Shift+Z / Delete / Ctrl+D are `ide/asks.xs` shortcuts.
- [x] **The WORLD tree** (2026-12-18, paged 2026-12-19, Docs/engine.md step 7): a GPU panel of the IDE's world
      (`ide/world.xs`, a paged `ui.ui2d_tree`, §9.4n) shows the game's entities as their entity tree, each row
      `#id Component, Component [Tag]`, however many there are. The IDE's builds carry `SpineWorldList`
      (`SpineWorldListCode`): the host writes the `spineWorldAsk` inbox (the page's first place, up to 2,048 open
      branches, the filter's words as kinds and digits, an archetype, the selected entity, one to reveal), and that
      frame alone runs the listing's steps: prefix sums give every sibling a slot, each entity that shows adds a row to
      itself and all above it, and summing the slots gives each its place, so nothing is sorted. The page (its head, and
      128 rows: id, parent's place, depth, kinds) is a list the host reads back once (`AskBuffer`), not an outbox. A
      frame without an ask records none of it, and snapshots leave its lists out.
      `ideWorldWant` is what the panel wants, 96 bytes a frame; its open branches come back only when one opened or
      folded. `SpineListings` asks when the page wanted is another, else every 0.25 s, one ask at a time, and only while
      the WORLD tab is in front; a world held still runs its frame again for a new page, not for a refresh.
      `WorldTreeSystem` sends the rows on (`IdeWorldTree`) when they changed. A click (or Enter) on a row asks
      `IdeAskPickEntity`, INSPECT's pick (`SpineInspection.Choose`, read with INSPECT off too); INSPECT's pick is asked
      for as the one to reveal, so its page comes with its parents open. ARCHETYPES lists every set of kinds entities
      wear and how many do (256 at most, the fullest first), and picking one keeps the tree to its entities.
      Measured with a stack of 100,000 entities in 100 groups (`XANADU_AUTOPSY=1`, 700 frames, means a frame; the hidden
      window runs at 20 frames a second with the GPU at idle clocks, so its milliseconds compare with each other only):

      | | before, shown | now, shown | before, hidden | now, hidden |
      |---|---|---|---|---|
      | entities reached | 4,096 | all | | |
      | copied back from the game's world | 73,744 B every frame | 6,464 B a listing (10,240 B more with the table) | 73,744 B every frame once shown | 0 |
      | `WorldTreeSystem` (CPU) | 0.411 ms | 0.011 ms | | |
      | allocated | 1,272 KB | 945 KB | 930 KB | 929 KB |
      | listing steps in the game's world (GPU) | 0.112 ms | 0.229 ms | 0.105 ms | none recorded |
      | the IDE's trees and panel (GPU) | 5.55 ms | 2.68 ms | 2.28 ms | 2.65 ms |
      | record + submit, median (CPU) | 2.58 ms | 3.05 ms | 2.89 ms | 2.93 ms |

      The listing costs the GPU more while the tab shows, as it covers every entity; the IDE's own world runs two more
      systems than before and a third tree, shown or not. That tree took the IDE's world past the default 32 MB heap
      pool, so `ide/layout.xs` declares 64 MB rather than growing at launch. GPU tests: `SpineWorldListGpuTests` (every
      page of 20,040 entities in order, filters, an archetype, a reveal).

- [x] **Cap gauges** (2026-12-12): `ISpineWorld.Gauges` (`SpineWorldGauges`, read back with the error words: the
      world meta's header) and WORLD at the top of RESOURCES, a meter a cap: ids, archetypes, pool (high-water marks),
      commands and values (the most one playback took). Left: `Draws` and `Meshlets` (their counts live in the draw
      counts buffer, not the meta), and `pool Surface` claims.

### 12.5 The sandbox: user code must not take the tool down

The GPU is the sandbox (agents.md), and a whole game is a lot of user code in it.

- [x] **Loop guards.** The IDE's builds (`SpinePreview.Compile`, `guardLoops`) lead every `for`/`while` condition
      in systems and helpers with `_spineLoopOk(site)` (`XSlang/Compiler/SpineLoopGuards.cs`): a thread has
      `SpineLoopHits.Budget` (131 072) spins over all its loops; past them every loop it is in ends and its site counts
      it in the `spineLoopHits` outbox, which the IDE shows as a problem on the loop's line. `[unroll]` loops are left
      alone; a game's build has no guards. Not measured: what the guards cost in the bench.
- [x] **Lost devices** (2026-12-18). A device loss (`VK_ERROR_DEVICE_LOST`: e.g. a wild write through a `pool Buffer`'s
      `.slot()` pointer, `p[0xfffffff0u] = 1u;`, `SpineDeviceLossTests`, explicit) is caught at the frame boundary by
      `HostApp` (`DeviceLoss`). Rebuilding the host's whole device-bound graph inside a MoonWorks process is impractical
      (the device and every subsystem's resources hang off it), so the shader tool flushes its journal and replaces
      itself on Unix (`execve`, same pid and arguments; the journal lock closes on exec) or starts a fresh process with
      the same arguments and `--open=<stack that ran>` (`DeviceRecovery`). The new image restores the journal's edits,
      reopens the stack, restarts the world, and shows on the bar, as a problem and as a toast that the device was lost,
      the stack and the frame (`ShaderToolApp.OnDeviceLost`, `ChromeSystem`, `ListProblems`). A plan that loses it again
      opens held paused (`WorldRun.Hold`) so it can't loop; the game exe still quits. Not kept: snapshots and the tape
      (the world restarts from frame 0).
- [x] **Edits survive anything.** The shader tool's `JournalSystem` writes every stack's unsaved edits to the store's
      journal (`IShaderStackStore.Journal`, a locked folder a running IDE under `user://shader-journals/<checkout>`)
      when they change, checked every 2 s; the next start puts them back as the stacks' unsaved edits (•, SAVE keeps, REVERT drops) with a toast. Shot runs leave it
      alone. Not checked by eye: a real crash and restart (needs a shown window).
- [x] **Bounds checks** (2026-12-12): the IDE's builds turn every `name[i]` on a `pool Buffer` or a system's
      `list` into `name[_spineAt(site, i, capacity)]` (`SpineBounds`, `SpineBoundsHits`). An index out of range is
      counted at its line with the first bad index and clamped to the last row, so the GPU never reads or writes past
      the storage and the line carries a problem. A game's build has none. Not done: the preview turning magenta there,
      and outboxes and inboxes indexed by name. What the IDE watches (loop hits, asserts, bounds) is counted with
      atomics and never orders systems: before, every system with a guarded loop wrote the hits outbox, which gave
      them write-after-write edges in author order and could cycle against an `after` (walk's shapes ran out of
      order in IDE builds).
- [x] **GPU asserts** (2026-12-12): `assert(hp >= 0);` in a system or a helper. The IDE's builds make each
      `_spineAssert(site, cond)` (`SpineAsserts`, `SpineAssertHits`): a failure counts its thread in `spineAsserts`
      and keeps the first entity it failed for (an entity system says which entity its thread runs). A count that rose
      pauses the run, opens the line and says the entity on the bar; the line carries it as a problem. A game's build
      drops asserts, condition and all. The pause trails the failing frame by the readback, a frame or a few; a
      snapshot (SNAP) before is the way back to just before.

### 12.6 Code at game scale

A game is tens of files joined by `use`.

- [x] Go to definition and find references across the stack and the library; workspace symbol search (components,
      systems, looks, pools); an outline of the open file. `CaretUsages`, `CallHierarchyList` and `QuickPick` are the
      pieces to grow. Done (2026-12-12): Ctrl+B (and Ctrl+click) reaches the Spine modules a stack uses: every `.xs`
      under `Assets/Shaders/Spine` is read with the Slang library (`SpineSources`), its top-level names (components,
      tags, systems, structs, pools, boxes, uniforms, constants, functions) and the module itself by its `use`
      (`SlangLibraryDeclarations.FromModules(…, spine)`), opened read-only; Ctrl+Alt+Shift+N lists them too. Find
      references (Ctrl+Alt+F7) already searches every file of the stack, and a stack opened on a module holds its
      whole `use` closure (engine modules included). The outline (Ctrl+F12, `SlangOutline`) reads Spine: pools, `public
      tag`s as types, `use`s left out.
- [x] **Problems from every file of the stack**, not only the open one, in one list (2026-12-12). The Slang a
      program lowers to marks each system body and helper with `#line` to its `.xs` file and line, `#line default`
      after (`SpineLines`), so Slang's problems land on the module's line, not on line 0. Modules read from disk
      carry their Spine path as their label (`engine/sound.xs`). A problem in one the stack uses but doesn't hold
      opens it read-only at that line; F2 and a click on the problem scroll to it. Not marked: struct
      declarations, which have no body.

### 12.7 Assets and sound

- [ ] **An asset dock**: textures, meshes, sounds and shader data files (`.xsd`) with thumbnails, each dragged into
      the code as the reference it needs. Files come through Storage's stores (agents.md, Files), and changes on disk
      reload as stacks already do.
- [x] **Sounds from the game.** A system writes "play this sound, this loud, here" rows to an outbox, and the CPU
      mixer plays them (`SpineSounds` is the start of it). The GPU says what happens; the CPU only plays it.
      "Here" done (2026-12-12): a `SoundCue` carries a pan; `soundPlayAt(sound, volume, pitch, pan)` and
      `soundPan(x, width)` in `engine.sound`, set on the voice by `SoundBank.Play`. Swarm pans its hits, kills and
      gems by where they happen. Sounds are named by file (2026-12-12): `sound SoundHit = "Assets/Audio/….flac";`
      anywhere in a program declares one, numbered across the program as the compiler meets it (a `static const
      uint`), and the plan lists the files (`SpinePlan.Sounds`), which `SpineSounds.Use` makes the host's bank from.
      `engine.sound` declares the engine's seven; a game adds its own the same way.

### 12.8 One runtime: the IDE preview is the game

- [x] **The game exe runs a stack** (2026-12-12): `./run.sh game --stack=game/swarm/play` (`HostStack`) shows the
      stack over the whole frame. Both it and the IDE's preview are a `SpineStage` (HostCore): the world, its target and
      canvas item, the clock, the input read and sent, the sounds and the stop when full. `SpinePreview` is that plus
      the IDE's tools (tuning, step cut, ranges, pick, snapshots, tape). The pointer comes from the UI (`PointerAt` on
      the page). `HostStack` installs the game's files (`GameFiles.Install`) as `HostGame` does: without them a
      stack's data files (swarm's binds) never load and its keys do nothing. Differences left: the IDE's builds guard loops and carry the pick; the game's don't.
- [ ] **A project above stacks**: the stack it starts from, its scenes (stacks it moves between), its settings and
      its asset folders, as one file Storage owns. Moving between scenes is a plan swap, which W7 and §12.3 already
      make keep what should be kept.

### 12.9 Order

1. ~~§12.2 binds from a data file, and pads~~ (done 2026-12-12).
2. ~~§12.5 loop guards and the edit journal~~ (done 2026-12-12); ~~lost-device recovery~~ (done 2026-12-18).
3. ~~§12.3 compiles that keep the world, then snapshots~~ (done 2026-12-12).
4. ~~§12.4 pick and inspect, the cap gauges and §10.6's overflow runs~~ (done 2026-12-12), and editing what is inspected.
5. ~~§12.2 record and replay; §12.8 the game exe running a stack~~ (done 2026-12-12), and tapes as files.
6. The rest: ~~§12.5 bounds checks and asserts, the frame ring, §12.6~~ (done 2026-12-12), §12.7.
