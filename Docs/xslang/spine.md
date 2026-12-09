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

## 2. File-Keeping: Separating Systems from Fragments

Because **Systems (Doll 1 World/Compute + Doll 2 Geometry/Meshlets)** and **Fragments / Looks (Doll 3 Fragment)** are architecturally decoupled on the Spine, they must be kept conceptually and physically separate on disk — never mashed into monolithic per-feature shader files:

```text
Assets/Shaders/Spine/
  Systems/          # Doll 1 (simulation, layout, picking, cloth, spawning) & Doll 2 (meshlets)
    ui2d.xs
    ui3d.xs
    backdrop_mips.xs
    engine/
      canvas.xs
      particles.xs
      rig.xs
      timeline.xs
  Fragments/        # Doll 3 (materials, surface looks, widget shading — pure pixel appearance)
    frosted_glass.xs
    holo_panel.xs
    engine/
      canvas.frag.xs
      particles.frag.xs
      rig.frag.xs
      timeline.frag.xs
```

- **Why keep them separate:**
  - **Reuse & swapping:** Any Doll 3 fragment (`Fragments/frosted_glass.xs`, `Fragments/holo_panel.xs`) can be attached to any Doll 1/2 entity via component, `MaterialRef`, or `Theme` without dragging in or duplicating simulation/meshlet code.
  - **Hot-reload isolation:** Editing a file in `Fragments/` only invalidates Doll 3 SPIR-V entries in `SlangCache` and rebuilds graphics pipelines — Doll 1 compute systems and GPU World state stay untouched.
  - **Clear mental model for tooling & authors:** `Systems/` answers *"what exists, how it moves, and what geometry it emits"* (Dolls 1 & 2); `Fragments/` answers *"what pixels it paints"* (Doll 3). Shared data contracts (`component`, `tag`, `struct`) live in the owning `Systems/` module and are imported via `use` by `Fragments/`.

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
   `Fragments/engine/canvas.frag.xs` (Loop–Blinn curves) and `Fragments/engine/rig.frag.xs` (mask clipping) require hardware barycentric interpolation and derivatives on Doll 2 → Doll 3 Varyings; derivatives must stay in uniform control flow before early branches/discards.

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
  simulation are Doll 1 systems; geometry is Doll 2; looks are Doll 3 fragments in `Fragments/`.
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
      `Spine/Systems` + `Spine/Fragments` (Learn tutorials rewritten for the Spine dialect), or deleted if dead.

  The shape of a port: the stack's uniforms become a component in `Systems/<group>/<name>.xs` (field defaults as `= v`),
  its `shade` a look in `Fragments/<group>/<name>.frag.xs` that reads it plus `Modulate`/`Unit` (`Systems/look.xs`) and
  starts with `ItemInput i = itemInput(px, m.colour, u.pixels);`. A look that returns early keeps its `shade` as a helper
  and merges its result. A look that reads the screen `reads backdrop` and wraps it as `Behind()` (`Systems/behind.xs`).

  - [ ] **Mesh stacks:** decided in §9.3 item 3 (library shapes / `each point … of grid` / `each meshlet`), waiting on
        that compiler work. Every Learn tutorial is written as several files (§9.3 item 5).
  - [ ] **Needs a decision first** (see §9.3):
        Layers/* (13) and Ui/text_gradient — a look that changes the colour *so far* of another look or of an item's
        recorded primitives; Game/grass and Layers/sway — `deform` over an item's (instanced) mesh; the mesh stacks
        (Learn beat_tunnel, fold_on_beat, ocean, planet, tour_bends, tour_mesh, tour_mesh_2d, tour_mesh_more,
        tour_mesh_overlap; Misc ghost_trail, patterns) — built on `xanadu.mesh`'s `block` pools; text in a look
        (Editor perf_lanes, probe_lanes); the old `ui.kit` app Misc/ui_wall (its Spine rewrite exists, the old one is
        not deleted); Editor graph_board (`[Host]` list) and image_view (screen + outboxes), which move with their IDE
        panels (§8.5).
  - Ported looks are not drawn by anything yet: the CPU side that spawns their entities is §8.6 stage 2.

### 8.5 Tools
- [ ] Labs, `Tools/Shaders`, `Tools/Bench`, visual tests on the Spine.
- [ ] The IDE's `StackGraphView` / `PlanInspector` / `DataTableView` on `SpinePlan` steps, `DebugStepCut` and
      `ReadOutbox`; `WorkspaceExplorer` / `ShaderStacks` opening Spine modules (one file a module, `use` imports) and
      `ShaderStack.NewStack()`'s template.

### 8.6 The switch and the deletion (staged, decided 2026-12-09)

Still missing on the CPU side: nothing spawns an entity for an item with a material, `CanvasMaterial.SyncTo` sends
global scalars where the looks read components, and only SpineLab feeds `engine.particles`.

**Staged by UI layer, top down.** The old path draws first and the Spine draws over it (`over: true`), so "layers ≥ k
on the Spine, the rest on the old path" keeps the draw order right at every stage. The line is `UiLayers.OnSpine`
(now `Confirmation`, 970). Each stage moves it down and ends with shots compared and the tests green.

1. **Left open from stage 1** (top layers):
   - A *foreign* item above the line (one with a material, runs, children, mounts, particles or copies:
     `ForeignPlace.Is`) stays on the old path, so it draws under the Spine's items, even ones below its z. Stage 2's
     materials as entities fix this.
   - Every drawn row's recordings go up every frame; send only the changed ones once that costs anything.
2. **Menus and screens.** Each step ends green, and the line moves only once nothing *foreign* is left above it.
   1. **The CPU writes components by name.** The bridge carries only inboxes and scalars, and a look reads its own
      component.
      - Every plan gets a generated `cpuComponents` inbox of records: entity, kind, op (add or remove), then the
        component's bytes. A generated first step plays them back as `add`/`remove`, the way `ui2d_ingest` does.
      - `ISpineWorld` gets `Add(entity, component, bytes)` and `Remove`. A field is written by name, at the offset
        `SpirvLayouts.Members` reads.
   2. **A material is a look on its row's entity.** A row above the line whose material has a port draws on the
      Spine.
      - **Finding the port:** the old path `Assets/Shaders/<Group>/<name>` is the Spine module `<group>.<name>` with
        its `.frag`. The look's component is that module's one component, or its tag.
      - **What the row's entity gets:**
        - its values, a material value going to the field of the same name;
        - `Modulate` (the item's tint) and `Unit`;
        - `Target(FinalFrame)` and a `DrawOrder` (step 3).
      - A material with no port yet stays on the old path. `SpineUi` counts these per shader, and F3 shows the count.
      - **`canvas_look_rects`** (in `engine.canvas`) gives each such row its `DrawRect` from its laid world, as
        `ui2d_fill_rects` does: the box placed by mount ∘ laid place ∘ the item's own transform.
      - **Not covered:** `DrawRect` is axis-aligned, so a turned item draws its bounds, and the row's clip doesn't
        cut a look. Both are noted, not built, until something needs them.
   3. **One paint order with looks in it.** Today the canvas is one ordered draw entity (and one opaque one). `SpineUi`
      already sorts the rows it draws, so it cuts that order into runs at each look:
      - run `k`'s primitives draw from their own entity, a `DynamicMesh` slice of `placed`, at `DrawOrder` 2k;
      - the look after run `k` draws at 2k + 1.
      - The runs' ranges go up like the item bases do, since the CPU sizes lists.
      - A look's quad draws at depth 0, so rows painted after the first look leave the opaque pre-pass (their
        `AllowOpaque` bit is cleared). Otherwise an opaque rect above a look would be painted under it.
   4. **The engine plan takes every ported look the menus use.** Compile time and the pipeline count are checked
      with the bench before and after.
   5. **Layers as function chains** (§9.3 item 1). `Layers/*` and `Ui/text_gradient` become pure functions of a colour
      in `Systems/layers/`. An item's look calls its chain. A plain item (canvas primitives) with layers takes a
      look of its own: the canvas look with the chain applied, one generated look per chain in use.
   6. **Offscreen views and the post list.** `CanvasMaterial.Views` become `Surface` entities: the subtree is drawn
      into the surface (its rows' `Target`), and the look reads it. The post list becomes looks with `reads backdrop`
      over the stage.
   7. **Move the line** to `MenuBackground` (99), comparing shots of every visual test and of the menus.
3. **Game and stage layers:** particles, notes, rig.
4. **Delete the old path** and close the `Xanadu.Spine.Device` doorway (§11):
   - [ ] `CanvasRenderer.Draw` → `SpineHost.RunFrame` only.
   - [ ] Delete: `Rendering/Passes/*`, `Rendering/Frame/{MaterialViews,StepBuilder,CanvasFrame,CanvasCollect}`,
         `CanvasEffect`, `EffectCompute`, `CanvasPipelines`, `CanvasParticles`, `Resident*`, legacy `Slang/` lowering
         (`StackLowering`, `StackBuild`, `XsAccess`, `Build*`, `*Wrap*`, `WatchNodes`, `XsFixtures`, …), the old stacks,
         and their tests (replaced by Spine snippet tests).

### 8.7 World viewer
- [ ] **W7 The shader IDE in the one world.** Previews stop owning `SpineHost`s: each open IDE tab's content is entities
      in the host world, disabled or deleted when you switch tabs (a stress test of insertion and deletion). Open
      point: a preview brings new components, so the world must survive a plan swap that changes its layout.

---

## 9. Handoff for the Next Agent

### 9.2 How the Ports Are Written
- `Systems/look.xs`: `Modulate { float4 colour; }` and `Unit { float pixels; }`, written by the CPU for every item. A
  missing one reads as zero (an invisible look), so the cutover must write both.
- Component fields default with `= value` (Slang member initialisers); a field defaulting to a library value
  (`colours.gold`) needs `import xanadu.colours;` in the Systems file, since each file compiles alone in the sweep.
- Names that clash with the library are renamed (`Spike` → `SpikeCell`); check `struct|namespace <Name>` in
  `Assets/Shaders/Library` before naming a component.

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
      in `Systems/engine/mesh.xs` and evaluate `xanadu.surfaces` in the mesh shader. Nothing is stored, so "cached vs
      live" goes away: a shape that only turns changes its `Placement` (a Doll 1 system), and one that moves reads `time`.
   2. **Your own shape, one point at a time:** `each point v of grid (32, 32) of entity e (in Flag f) { v.place(p); }`.
      The compiler lowers it to a meshlet system: it splits the grid, counts meshlets per entity on the GPU, sets
      `primId`, applies `Placement` and derives normals unless given. Primitive lists already have this level:
      a `DynamicMesh` list placed by a corner system (notes, timeline, rig).
   3. **Full control:** `each meshlet m (N corners, M triangles) of entity e`, for culling, LOD, shared memory across a
      group or custom topology. Level 1 is written this way.

   Compiler work: a meshlet clause giving meshlets per entity, computed on the GPU (draw prep keeps a running total
   and hands the body `m.part`), since today an entity gets one workgroup (`_wg.x` in `SpineDrawCodegen.Doll2`);
   a `primId` per triangle (`makeCorner` sets 0); geometry matched by the entity's geometry component (`Sphere`,
   `DynamicMesh`, `DrawRect`) and not by a look's first component (`cols[0].Type == component` in
   `SpineRuntimeCodegen.Prep`); the `each point … of grid` domain. The mesh tutorials teach levels 1 and 2; one
   "going further" tutorial teaches level 3. The old `xanadu.mesh` pools, `MeshPage`, `launch grid … counts` and the
   shape-number `switch` are deleted with the cutover.
4. **Text in looks — decided 2026-12-09: looks print with `engine.text`** (the GPU font strip F3's GPU tab uses).
   `xanadu.text` reads host `[Global]` font buffers; Editor perf_lanes/probe_lanes print numbers.
5. **Learn tutorials span several files — decided:** Learn is where habits form, so a tutorial is written the way real
   content is: components and systems in `Systems/learn/`, looks in `Fragments/learn/`, a shared helper in its own
   module, joined by `use`. Never one file to keep it short. A tutorial is named by its entry module, and its `use`
   closure is the set of files it shows. The tools must open it that way: `DocPage.Shader(path)`, the shader shelf
   (`ShelfComponents`, `Name` = path) and `WorkspaceSignals`' open-by-path take one stack path today and become
   "open this module and the files it uses", as tabs (§8.5). `Learn/README.md` moves with the tutorials and lists the
   files each one has.

### 9.4 Remaining Work (Ordered)
0. **§10's open steps** (overflow runs, the bench against the baseline), then **§8.7 W7** (the shader IDE in the one
   world).
1. The mesh library (§9.3 item 3): the compiler work, then `Systems/engine/mesh.xs`, then the mesh tutorials as
   multi-file tutorials (item 5). The other §9.3 questions, then the rest of §8.4.
2. **§8.5 remaining tools.**
3. **§8.6 cutover**, stage by stage.

### 9.5 Known Spine Authoring Gotchas (Save Yourself Time)
- **One `merge` per target slot:** every `merge` in a Doll 3 fragment takes the next target (MRT). Compute one colour
  across branches and merge it once.
- **Doll 2 corner systems return `SpineCornerOut`:** never write bare `return;` inside `each corner`.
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
- **Not verified:** an actual overflow. Write a run that spawns past each cap (`idCap`, `archCap`, heap pool, command
  stream, query lists, `Draws`, `MeshEntities`, `Statements`) and see `SpineWorldFullException` name it.
- Nodes past `UiMostNodes` are dropped without an error word. Content has no way to raise one yet.

### 10.7 Out of scope for the first pass (note, don't build)

Friflo's events (`OnComponentChanged`, `EventRecorder`), signals, relations (`IRelation`, `ILinkRelation`), indexed
components, the entity tree (`TreeNode`; ui2d keeps `UiNode.parentId` as a plain id for now), `SoA` heaps, and
`EntityBatch`. Each is a later mirror of the matching Friflo file.

### 10.9 Open steps

1. **The UI wall** (`Systems/misc/ui_wall.xs`, bench spec `Tools/Bench/Spine/ui_wall.json`):
   1. **Perf, if wanted past the old wall:** settle and gather are the component round trip the old wall didn't have;
      arrange_branches is the depth chain.
   2. At 1M rows the 2D version drew only captions. A cap may be hit late in growth. Check whether the bench surfaces
      `SpineWorldFullException`.
   3. The shaders tool (`--open=Spine/Fragments/misc/ui_wall.frag --fill`) shot an empty canvas. A Spine plan there
      needs looking at.
   4. Not ported from the old wall: per-kind blend materials, box stripes, caption text, pointer hits and controls.
   5. Old `Misc/ui_wall` is not deleted yet.
   6. **Temporary WASD:** `Tools/Bench/BenchTarget.cs` `SpineTarget.Keys` writes the keyboard into a `walkKeys`
      uniform, for plans that declare it. Remove it once Spine plans read input.
2. **The host's idle Spine world** costs 0.59 ms a frame, mostly barriers (~2 µs each). Next levers: one args pass for
   every step whose args read only the archetype table (no `when`, literal rounds), ~0.07 ms; fewer playbacks than one
   per recording step, up to ~0.2 ms.
3. Slang tests have one or two `DocShadersCompile` (ui_2d) failures that change run to run and pass alone: a race on
   `ui.kit`'s constants (`UiDefaultLevels`).
4. **Overflow runs** for every cap (§10.6), each throwing loudly.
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
`Bridge`, `Active`, `Problem`, `World`, `Font`, `Boot`, `Load`, `LoadSources` and `RunFrame`. These data types go with
it: `SpineWorldView`, `SpineFontStrip` (with the font's bridge names), `DebugStepCut` and `SpineWorldFullException`.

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
- Tools: `Labs/RadianceLab`.
