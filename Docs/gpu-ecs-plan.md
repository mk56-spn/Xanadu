# Plan: GPU ECS (`SystemRoot` + Visibility Buffer), Mathematical Mesh Assets, Vulkan Bindless Textures & 3D RTS

> **Handoff note for fresh context window:** All architectural decisions below are locked in by the user. Follow `agents.md` ("Nothing is shipped"): **do not** spend usage mass-converting old stacks or keeping compatibility shims — **wipe anything that is annoying to convert** (see §5 Wipe/Keep Policy).

> **Syntax (2026-12-05):** the stack syntax below (`[System]`, `[With]`, `Query<…>`, `void graph()`, `[Pixels]`,
> `[MeshDraw]`) is the old attribute DSL, deleted in XSlang's phase 10. What was built from this plan is spelled in
> `Docs/xslang/grammar.md` (`component`, `tag`, `query`, `system … in Sim each entity …`, `spawn`, `despawn`) and lowered
> by `Slang/XsWorld.cs`; ordering by reads and writes replaced `graph()`. The plan's reasoning and progress logs stand.

---

## 1. The Core Architectural Problem: Reconciling ECS with Vertex & Fragment Time

The render graph should live **inside the ECS**, representing its `SystemRoot` and `SystemGroup`s (mirroring CPU Friflo ECS in `Docs/data-centric-ecs.md`).

The conceptual friction is that **not all GPU stages operate in the same domain**:
- **Simulation (`[System]`):** 1-to-1 over **World Entities** matching a component/tag query (`Query<Transform, Velocity>.AllTags(Unit)`). Pure ECS.
- **Vertex / Mesh time:** Still queries **World Entities**, *but* different entities choose **different geometry programs** (rigid meshlet, terrain patch, swaying banner, procedural ring) and expand **1 entity → N meshlets → M triangles**.
- **Fragment / Pixel time:** No longer iterates World Entities at all — it iterates **Screen Pixels** (a 2D rasterized projection). Yet each pixel must execute the **material program chosen by whichever entity landed at that pixel**.

In a traditional forward or coupled G-buffer renderer, this forces a `Geometry × Material` cross-product of pipelines, couples shading to vertex varyings (causing `m.corner.colour` data smuggling and per-pixel recomputation like `arena/creatures.slang:306`), and makes the render graph read like a monolithic imperative script of draw calls.

### The Reconciliation: Two Domains Bridged by a Visibility Buffer

Keep **Geometry choice** and **Material choice** as **orthogonal tags/components on the entity**, and use a **Visibility Buffer** as the explicit link from the **Pixel domain** back into the **Entity domain**:

```mermaid
flowchart LR
    subgraph EntityDomain["Entity Domain (GPU Store)"]
        Sim["SimGroup: [System]\n1 thread / entity"]
        Geom["GeometryGroup: [MeshSystem]\nquery by Geometry Tag\n(RigidMesh, Terrain, Cloth)"]
    end

    Vis[("Visibility Buffer\nEntityId + PrimitiveId + Depth")]

    subgraph PixelDomain["Pixel Domain (Screen Grid)"]
        Classify["Material Classify\nbin pixels by hit Entity's Material Tag"]
        Mat["MaterialGroup: [MaterialSystem]\nPixel → Entity link\n(Metal, Foliage, Masonry, Water)"]
        Screen["ScreenGroup: [PixelSystem]\nShadows, SSAO, Lighting, Fog, Bloom"]
    end

    Overlay["OverlayGroup: [DrawSystem]\nCoupled Geometry+Shade\n(Translucent, Tracers, Rings, HUD)"]

    Sim --> Geom --> Vis --> Classify --> Mat --> Screen --> Overlay
```

#### How each stage fits cleanly into ECS
1. **`SystemRoot` & `SystemGroup`s *are* the render graph.**
   - Just like CPU Friflo (`SystemRoot` → `SystemGroup`s → `System`s), the GPU stack is declared as ordered `SystemGroup`s:
     - `InitGroup` (runs once / on `CacheDeps` uniform change — bakes procedural/parametric meshlets & maps)
     - `InputGroup` (camera, raycast, selection, orders)
     - `SimGroup` (spatial grid, flowfields, steering, combat, `CommandBuffer` flush)
     - `GeometryGroup` (`[MeshSystem]`s writing the Visibility Buffer)
     - `MaterialGroup` (`[MaterialSystem]`s shading pixels by hit entity's material tag)
     - `ScreenGroup` (`[PixelSystem]`s: shadows, SSAO, lighting, fog-of-war, bloom, tonemap)
     - `OverlayGroup` (`[DrawSystem]`s for translucent/UI layers that cannot live in one opaque visibility layer)
   - Within each group, the compiler topologically orders systems by their `in` / `out` / `inout` component and image declarations. No manual 60-line imperative `void graph()` script.

2. **Vertex/Mesh time = Entity query by Geometry Tag (`[MeshSystem]`).**
   - An entity's geometry paradigm is just a tag (`tag RigidMesh; tag TerrainPatch; tag FlagCloth;`) + data component (`MeshRef`, `Transform`).
   - Each `[MeshSystem]` queries its geometry tag (auto-compacted via `Gathered<uint>` into an indirect mesh/task draw) and rasterizes **only** `(EntityId, PrimitiveId)` + hardware `Depth` into the shared Visibility Buffer.
   - Consecutive `[MeshSystem]`s in `GeometryGroup` share **one open Vulkan `RenderPass`**.

3. **Fragment/Material time = Pixel→Entity query by Material Tag (`[MaterialSystem]`).**
   - An entity's material paradigm is an independent tag (`tag MatMetal; tag MatFoliage; tag MatTerrain; tag MatWater;`) + data component (`MaterialRef`, `Team`, `Health`).
   - A lightweight tile/pixel classify pass reads `EntityId` from the Visibility Buffer, inspects that entity's tag bitmask in the `Store`, and builds per-material worklists (or indirect `Commands.run` via existing `VK_EXT_device_generated_commands`).
   - Each `[MaterialSystem]` runs **only** on pixels whose hit entity carries its material tag, reconstructs interpolated vertex attributes (position, normal, UV, derivatives) from `(EntityId, PrimitiveId)` + the meshlet store, and reads any ECS component directly (`in Transform`, `in Team`, `in Health`, `in MaterialRef`) to write `Surface` (`Albedo`, `Normal`, `RoughnessMetal`, `Emissive`).
   - **Zero `Geometry × Material` pipeline explosion**, **zero vertex-to-fragment data smuggling**, and **fragment time stays 100% pure ECS**.

4. **Translucent / Overlay / HUD = Coupled `[DrawSystem]`.**
   - Multi-layer transparency (smoke, tracers, selection rings, health bars, HUD) cannot collapse into one opaque Visibility Buffer pixel.
   - In `OverlayGroup`, a `[DrawSystem]` is explicitly a coupled `(Geometry, Shade)` query over a tag (`[With(Tracer)]`, `[With(Selected)]`) that depth-tests against the Visibility Buffer's `[DepthStencil]` depth.

5. **Per-System Separate Compilation (kills Rust-tier compile times).**
   - Because every `[System]`, `[MeshSystem]`, `[MaterialSystem]`, and `[PixelSystem]` declares its exact `in`/`out`/`inout` components, tags, and images, each system file compiles independently against only the shared component/tag declarations + its own file — never a 6.7k-line concatenated `effect0` blob.

---

## 2. GPU ECS Core Primitives

Present at the time of writing in `Slang/BuildSystems.cs` (deleted with the old DSL): `[System]`, `[With(T)]`, `[Without(T)]`, `in`/`out`/`inout` column lowering, `[Parent]`, `Row`, `Children`.

What to add:
1. **GPU-Owned `Store`:** `[Size(65536)] Store entities;` backed by `Slots` (free-list allocator), a `uint2` tag bitmask column (up to 64 zero-size `tag`s per entity), and live-entity tracking.
2. **Store-Bound Components:** `Component<Transform> transforms;` automatically sized to `Store`'s capacity (no manual `[Size(...)]` sync).
3. **GPU `CommandBuffer`:** Deferred structural mutations (`cmd.spawn()`, `cmd.despawn(e)`, `cmd.addTag<Selected>(e)`, `cmd.removeTag<Selected>(e)`, `cmd.set(e, component)`), flushed automatically at `SystemGroup` boundaries (mirroring Friflo's `CommandBuffer.Playback()`).
4. **Auto-Compacted Queries:** `[MeshSystem]` and `[DrawSystem]` auto-generate a `Gathered<uint>` compaction pass over matching `[With]`/`[Without]` entities and dispatch indirectly (never dispatching `copies: 65536` over empty slots).
5. **`ImageBundle`:** Group related screen targets (`struct Surface { Image<float4> albedo; Image<float4> normal; Image<float4> pbr; }`) so systems declare `in Surface` / `out Surface` identically to ECS components.

---

## 3. Unified Asset Core: Mathematical-First Custom Mesh Format + Full Vulkan Bindless Textures

### 3.1 Custom 3D Mesh Format (Mathematical Formulations + Hand Shaping)
**Philosophy:** Xanadu is oriented toward **mathematical / parametric formulations with optional hand-shaped overrides**, *not* polygon-soup `.glb` imports first.

- **Format (`.xshape` / `.xmesh3d`, parallel to 2D `.xif`):**
  - **Source representation (data-centric, tiny on disk):** A compositional tree/list of mathematical primitives and operations:
    - Parametric surfaces (`ISurface`: revolved profiles, swept splines, superquadrics, chamfered lofts, terrain heightfields)
    - Implicit SDF / CSG ops (`union`, `smoothUnion`, `subtract`, `mirror`, `polarRepeat`)
    - Symmetry / tiling / instanced sub-parts (e.g., turret + hull + treads, modular castle towers)
    - **Optional hand-shaping layer:** Sparse control-point deltas, vertex sculpt offsets, crease weights, or painted material/UV masks applied on top of the mathematical base.
  - **Compiled GPU representation (unified meshlet store):**
    - Both `.xshape` assets and runtime `InitGroup` procedural generators evaluate/tessellate (at load time or in `InitGroup`, with binary `.xmesh` disk caching in `Storage`) into **one resident meshlet pool**:
      - `MeshVertex` (position, normal, uv, tangent) + `Meshlet` pages (**128 corners / 128 triangles**, bounding sphere + normal cone for task culling, plus LOD chain).
      - Referenced by a plain ECS component: `struct MeshRef { uint firstMeshlet; uint meshletCount; float4 bounds; uint lodOffset; };`
    - Because the Visibility Buffer's `[MaterialSystem]` reads the meshlet vertices back by `(MeshRef, PrimitiveId)`, both procedural and hand-shaped assets work seamlessly with zero special cases.
- **File I/O boundary (`agents.md`):** Parsing/serialization in `Serialisation/`, disk loading & `.xmesh` cache in `Storage/`, GPU upload via `Rendering/Passes/HostFills.cs`.

### 3.2 Full Vulkan Descriptor-Indexing Bindless Textures
Implement real Vulkan bindless textures in [HostCore/Native/device_layer.c](/var/home/dhs/xanadu/HostCore/Native/device_layer.c) + [Rendering/HostTextures.cs](/var/home/dhs/xanadu/Rendering/HostTextures.cs):
- **Vulkan extensions/features:** `VK_EXT_descriptor_indexing` (`descriptorBindingPartiallyBound`, `descriptorBindingSampledImageUpdateAfterBind`, `descriptorBindingVariableDescriptorCount`, `shaderSampledImageArrayNonUniformIndexing`).
- **One global bindless descriptor set** bound once per command buffer (e.g., dedicated set with a large `UPDATE_AFTER_BIND` sampled-image array `Texture2D xanaduTextures[]` + a small static table of samplers: `LinearClamp`, `LinearRepeat`, `PointClamp`, `PointRepeat`, `AnisoRepeat`, `ShadowCompare`).
- **Slang DSL surface (`xanadu.stage`):**
  - `struct TextureHandle { uint index; };` (plain `uint` storable in any ECS component or `Material` struct!)
  - `sampleBindless(TextureHandle tex, float2 uv, uint sampler = LinearRepeat)` (emitting `NonUniformResourceIndex` safely for divergent material pixels).
  - `[Asset("Assets/Textures/...")] TextureHandle name;` auto-loaded by `Storage` → `HostTextures` → `HostFills`.
- **Why this pairs with `[MaterialSystem]`:** Any pixel in a `[MaterialSystem]` can sample any texture referenced by `MaterialRef` on the hit `Entity` with **zero** per-draw texture binding, **zero** 8-slot sampler limits, and **zero** uniform-size `Texture2DArray` constraints.

---

## 4. Proving Ground: 3D RTS (`Assets/Shaders/Games/rts/`)

Every file is ~100–200 LOC, owns 1–2 focused systems, and compiles independently:

| File | Group(s) | Responsibility |
|---|---|---|
| `components.slang` | — | Data-only components (`Transform`, `Velocity`, `Health`, `Team`, `UnitSpecRef`, `MeshRef`, `MaterialRef`, `Target`, `MoveOrder`, `Projectile`) + `tag`s (`Unit`, `Building`, `Selected`, `Dead`, `Hostile`, `CastsShadow`, `RigidMesh`, `TerrainPatch`, `MatMetal`, `MatTerrain`, `MatEnergy`) |
| `assets.slang` | `Init` | Mathematical-first unit/building `.xshape` assets (hull/turret/treads/barracks/tower) + procedural terrain/ring/tracer meshlets + `UnitSpec` data table + bindless texture handles |
| `terrain.slang` | `Init`, `Geometry` | Parametric heightfield + slope/nav-cost bake; `[MeshSystem]` writing terrain patches to Visibility Buffer |
| `camera_input.slang` | `Input` | 3D RTS camera (pan/zoom/orbit), ground raycast, click & marquee box selection (`cmd.addTag<Selected>`), right-click move/attack orders |
| `spatial_flow.slang` | `Sim` | Spatial hash grid + GPU flowfield relaxation toward active orders / control sites |
| `movement.slang` | `Sim` | `[System]` flowfield steering, local separation via spatial grid, terrain height clamping |
| `combat.slang` | `Sim` | `[System]` target acquisition, firing (`cmd.spawn()` projectiles), atomic damage, death (`cmd.despawn()`), production/respawn |
| `geometry.slang` | `Geometry` | `[MeshSystem]`s for `[With(RigidMesh)]` (task-culled meshlets → Visibility Buffer) + shadow depth pass |
| `materials.slang` | `Material` | `[MaterialSystem]`s for `MatMetal`, `MatTerrain`, `MatEnergy` reading hit `Entity` components + bindless textures → `Surface` |
| `lighting.slang` | `Screen` | `[PixelSystem]`s: sun shadow, deferred lighting, fog-of-war, bloom, tonemap (depth reconstructed from `[DepthStencil]` — no 128-bit `gWorld`) |
| `overlays.slang` | `Overlay` | `[DrawSystem]`s: selection rings (`[With(Selected)]`), health bars, tracers, minimalist RTS HUD + minimap |

**Scale target:** 10,000–50,000 live 3D meshlet units/buildings/projectiles on Vulkan at 60+ FPS.

---

## 5. Wipe / Keep Policy (No Mass-Conversion Tax)

Per `agents.md` ("Nothing is shipped") and user direction (**wipe anything annoying to convert**):
- **Wipe / archive freely if it gets in the way of the new model:**
  - `Assets/Shaders/Games/arena/` and `Assets/Shaders/Games/world/` (they served their purpose exposing the DSL/graph gaps; do not spend tokens migrating them to GPU ECS).
  - `Tools/Labs/Experiments/RtsLab.cs` and `Tools/Labs/Shaders/rts_lab.slang` once the new 3D RTS stack supersedes them.
  - Any `Assets/Shaders/Lab/*` experiment that breaks under a cleaner core and isn't worth migrating.
- **Keep working (engine essentials):**
  - `Assets/Shaders/Engine/canvas/`, `Engine/timeline/`, `Engine/particles/`, `Engine/screen_mips/` (resident UI & engine stacks).
  - Simple shade-only / single-pass effects used by the game (`Assets/Shaders/Game/*`, `Assets/Shaders/Ui/*`).
  - Existing `Xanadu.Slang.Tests` for retained features; delete/replace tests for removed legacy paths.

---

## 6. Phased Execution Roadmap

### Phase 1: Vulkan Descriptor-Indexing Bindless Textures (`HostCore/Native/` + `Rendering/` + `Slang/`)
- Add global `UPDATE_AFTER_BIND` bindless texture set + static sampler table in `HostCore/Native/device_layer.c` and `Rendering/DeviceLayer.cs` / `Rendering/HostTextures.cs`.
- Expose `TextureHandle` + `sampleBindless(...)` in `Assets/Shaders/Library/xanadu/stage.slang` and `[Asset("...")] TextureHandle` in `Slang/`.
- **Verify:** Unit test + live screenshot sampling multiple textures by dynamic `uint` handle in one pass.

### Phase 2: GPU ECS Core (`Store`, `tag`, `Component<T>`, `CommandBuffer`, `SystemGroup` DAG) (`Slang/` + `Rendering/`)
- Extend `Slang/BuildSystems.cs` + `Assets/Shaders/Library/xanadu/ecs.slang` with GPU `Store`, bitmask `tag`s, `CommandBuffer` + automatic flush, `SystemGroup` phases, topological ordering by `in`/`out`/`inout`, and `ImageBundle` with merged `RenderPass` execution in `Rendering/Passes/ImageDraws.cs`.
- **Verify:** Unit tests for spawn/despawn, tag queries, DAG ordering, cycle errors, and pass merging.

### Phase 3: Visibility Buffer + `[MeshSystem]` + `[MaterialSystem]` + Per-System Separate Compilation (`Slang/` + `Rendering/`)
- Implement auto-compacted `[MeshSystem]` (writing `EntityId` + `PrimitiveId` + `Depth`), Material Classify pass (binning pixels by hit entity's material tag via `Commands.run` / tile lists), `[MaterialSystem]` (Pixel→Entity component reads + vertex attribute reconstruction), and coupled `[DrawSystem]` for overlays.
- Split per-system compilation in `Slang/` so editing one system file recompiles only that system.
- **Verify:** Minimal test stack with 2 geometry tags × 2 material tags, verifying zero cross-product pipelines and <1 s incremental recompile.

### Phase 4: Mathematical-First Custom Mesh Format (`.xshape` → Meshlet Store) (`Serialisation/` + `Storage/` + `Slang/` + `Rendering/`)
- Define `.xshape` parametric + hand-shaped delta format in `Serialisation/`, disk loader + `.xmesh` meshlet cache in `Storage/`, and unified `MeshRef` upload via `HostFills.cs`.
- Ensure procedural `InitGroup` meshlets and `.xshape` assets write the exact same `MeshVertex` + `Meshlet` layout and `MeshRef` handle.
- **Verify:** Test stack rendering a hand-shaped parametric `.xshape` unit beside a procedural meshlet through the same `[MeshSystem]` + `[MaterialSystem]`.

### Phase 5: 3D RTS Proving Ground (`Assets/Shaders/Games/rts/`)
- Build the modular 3D RTS stack (terrain, 3D camera + marquee selection, spatial hash + flowfields, steering/separation, combat/spawning, unified meshlet geometry + visibility-buffer material shading + bindless textures, lighting/fog-of-war, overlays/HUD).
- **Verify:** Live Vulkan `--shot` screenshots at 10k+ units + `./run.sh devtools autopsy` frame timing check.

---

## 7. Second pass (Claude, 2026-12-02)

§1–6 are Gemini's draft, unchanged. This section adds to it and changes it. **Where they disagree, §7 wins once the user
has said yes to the point**; points still waiting on the user are marked *(user)*. Facts below were checked against the
tree on 2026-12-02.

### 7.1 Name the disease first: what "fake OOP" means here

The draft adds a new paradigm but never says what it replaces, so the next agent could end up with both. These are the
object-shaped things in the graph today, and each one needs a stated fate:

| Today | Why it's OOP-shaped | Fate under GPU ECS |
|---|---|---|
| **Blocks** (`[Block]`: `Pool<T>`, `Slots`, `Gathered`, `Events`, `Field`, `Meshes`, `Trails`), which own lists, passes and methods (`sparks.blow(wind)`, `pool.rebuild(claim, make)`) | data, behaviour and private storage in one capsule, called through a receiver | Data becomes components or resources. Passes become library systems over those components. Storage primitives (`Slots`, `Gathered`) stay as the **implementation** of the Store and query compaction, and are no longer the authoring model. |
| `IPooled` with `born` / `[mutating] lived` | virtual methods on the element type | a spawn system and a step system with a `[With(Alive)]` query |
| `use singleton` / `use stack` with `alias.member` | stack instances as objects | **Used by 0 stacks.** Delete it. Sharing is through the store: shared components and shared groups. |
| `copy / CreatureParts`, `copy % CreatureParts` (world, arena) | "which one" as index arithmetic | entities, with parts as children (`[Parent]` / `Children` already exist in `BuildSystems`) |
| `s.mat == PartMetal ? … : …` and `albedo.a >= Water` (900 as a sentinel) inside looks | an enum selector, plus data smuggled through G-buffer channels | material tags (§1.3), which is exactly what the visibility buffer fixes |
| `void graph()` (world: 60 hand-ordered calls) | an imperative script | the SystemRoot: groups plus ordering by reads and writes |

**Not the disease:** value structs with methods and interfaces stay exactly as they are. That covers SDF shapes,
`ISurface`, `IField`, `ICurve2/3`, `IGradient`, `IArrangement`, the extensions, and chains like
`Circle(9).moved(…).filled(p)`. They are plain values: no identity, no storage of their own, nothing kept between
frames. Slang resolves them at compile time, so there is no runtime dispatch. They describe how a thing is shaped or
computed, and that maths is what the pure `corner()` and material functions will be written in. The line is
**ownership and identity**: a type that owns GPU storage, keeps state between frames, or is reached as an instance
(`sparks.blow`, `alias.member`, `IPooled.lived`) is a candidate for the table. A value you build, transform and evaluate
is not.

Make this table the acceptance list. The work isn't done while a row still has a live second path (agents.md: no
legacy beside the new).

### 7.2 Keep the compiler generic (render-graph.md rule 2; decided 2026-12-02)

As drafted, `[MeshSystem]`, `[MaterialSystem]`, `[PixelSystem]`, `[DrawSystem]`, `Surface`, the visibility buffer and the
seven named groups would all become concepts the C# compiler knows about. That is the same mistake rule 2 forbids
(`Camera`, `Lighting` and `Surface` must stay out of C#). Proposed split:

- **The compiler knows** stores, components, tags, `[System]` with queries, user-declared groups, the command buffer, and
  the node kinds it already has (pass, draw, mesh draw, pixels, picked commands).
- **The library knows** (`xanadu.vis` or similar, written in Slang): the visibility buffer images, the classify pass,
  per-material tile lists, `Surface`, and the standard group set as a library schedule a stack opts into.
  `Init/Input/Sim/Geometry/Material/Screen/Overlay` is a convention in the library, not a keyword list.

### 7.3 One idea instead of four system kinds: rows that link to an entity

"Pixel → Entity" is just a row type with a link. A material pass is a `[System]` over **work rows** that the classify pass
writes (`(pixel, cluster)`, one list per material tag). Each row's link reaches the hit entity, and the system reads that
entity's components through the link, the same way `[Parent] T above` already reads another row's column:

```slang
[System] void metal(PixelHit hit, [Linked] Transform t, [Linked] Team team, out Surface s) { … }
```

This keeps the CPU rule that "which one" is a link (agents.md). It also means overlays, tracers and selection rings all
fit the same shape, with no special system kinds.

### 7.4 Visibility buffer details the draft gets wrong or skips

- **The id has to be a cluster, not an entity.** One entity expands to N meshlets, so `EntityId + PrimitiveId` can't say
  which meshlet was hit. Use Nanite's layout instead: the task stage appends each visible `(entity, meshlet)` to a
  per-frame `drawnClusters` list, and the pixel stores `clusterIndex << 7 | triangle` (128 triangles a meshlet, so 7
  bits). Entity and meshlet come back through that list.
- **Geometry is a pure function. This is the main conceptual change.** "Reconstruct attributes from the meshlet store"
  only works for stored meshlets. Most of world is procedural, animated vertex code: grass sway, flag cloth, birds,
  creature segments, leaf cards. The rule: a geometry program is `MeshVertex corner(Entity e, uint meshlet, uint corner)`
  with no side effects. The mesh system calls it to rasterise, and the material system calls it three times to rebuild
  the triangle and its barycentrics/derivatives. Stored meshlets are then the special case, a `corner()` that reads the
  pool. This removes vertex-to-fragment smuggling for real and covers `.xshape` and procedural meshes with one path.
- **Alpha-masked geometry.** Leaf cards (trees, 2026-12-02) have to discard during raster, before the material is known.
  A geometry tag can provide a cheap `bool covers(Entity, meshlet, triangle, bary)` that the raster pass calls. Without
  this, the trees break on day one.
- **Classify with tiles, not per-pixel bitmask scans.** Read the entity's material once per tile with a small per-entity
  `materialSlot` column (kept up to date when material tags change), build per-material tile lists, then dispatch
  indirectly (`Commands` already does device-generated dispatch).
- **Exactly one material tag.** Tags allow zero or several, but a drawn entity needs exactly one. Declare material tags
  as a mutually exclusive tag set that the compiler checks. That is the §11 "variant" shape in `data-centric-ecs.md`.

### 7.4b Scope: one global GPU world, not a store per shader

**Decided by the user 2026-12-02:** a single global GPU ECS world is required, for perf and for logic.

§2's `[Size(65536)] Store entities;` reads as a store **declared inside a stack**, which would give every shader its own
private ECS. That is the wrong scope. There is **one GPU world** for the running game (or tool), and every stack plugs
into it:

- **A stack contributes declarations, not a world:** components, tags, systems and geometry/material programs. The
  world owns the columns, the tag bitmask, the free list, the command buffer and the one SystemRoot that runs each frame.
- **Systems from every stack join shared groups.** Ordering by reads/writes happens across stacks, so world's lamps and
  another stack's sparks can both write `lit` and still be ordered (or reported as a clash).
- **One visibility buffer, one classify, one material dispatch** for everything opaque on screen. This is the reason for
  doing it at all: hundreds of materials from many stacks, with no cross-product of pipelines.
- **Component and tag names are global.** That needs namespacing by module, and the tag budget belongs to the world. 64
  bits won't hold every stack's tags, so the world assigns bits at link time from the tags actually in use, or widens
  the mask.
- **Stacks come and go.** Loading a stack registers its systems and columns, and unloading removes them and frees its
  entities (each stack's entities carry an owner tag/link). Hot reload is just unload and load.
- **This makes per-system separate compilation mandatory, not optional (§7.9).** Every stack's systems can't be composed
  into one body.
- **No private stores.** A Lab experiment that wants its own particles uses entities in the world with its own tags. A
  second store kind would be the legacy path beside the new one.
- **CPU ↔ GPU is one world mirrored, not N.** Friflo's world and the GPU world line up one to one (§7.5).

What render-graph.md calls **scope** ("per material or per item") changes with this. Per-item instancing becomes
"entities", and the item/material split moves onto tags and links.

### 7.5 GPU only: no CPU land

**Decided by the user 2026-12-02:** this is a GPGPU program. Every entity lives on the GPU and stays there. There is no
Friflo mirror, no upload of CPU-authored entities and no readback into CPU logic. The CPU's job is to launch the graph,
pass input and time, and fill files. Manual authoring (editor-placed entities) is **the last step** and is out of scope
until then; when it comes, it must not reintroduce a CPU copy of the world.

- **Handles carry a generation.** `Target`, `MoveOrder` and similar are links. Once a despawned slot is reused, a bare
  index points at the wrong unit, so the GPU `Entity` is `(index, generation)` and reading a link checks the generation.
- **World content is made on the GPU:** Init systems spawn it from seeds, uniforms and asset data (as world's
  `planWorld`/`plantTrees` already do).
- **Singletons.** `Sky`, `Eye`, `plan` and other `Stored<T>` values are **resources** of the world, not components on a
  fake entity.
- **The GPU walks the graph; the CPU only submits it** (user, 2026-12-02: "ideally it should all be walked on the GPU,
  CPU minimisation"). Today `graph()` is walked on the CPU, every frame when it reads values. The goal:
  - **CPU, once per compile:** lower the SystemRoot to a fixed **skeleton** (render pass begin/end, barriers and layout
    transitions, one device-generated-commands slot per group), record it once, and resubmit it unchanged every frame.
    Per frame the CPU writes time and input into a buffer and submits. No walk, no binding, no per-frame recording.
  - **GPU, every frame:** a scheduler pass at the head of each group reads the group's systems, its query counts and
    its material tile counts, and writes the commands: which systems run, how big, which pipeline (DGC
    indirect-execution sets on `VK_EXT_device_generated_commands`, which the device layer already has), and empty ones
    skipped. `if`/`for` in a schedule over values become GPU decisions inside that slot.
  - **The hardware limit to plan around:** DGC can generate dispatches, draws, mesh draws and pipeline switches, but not
    barriers or render pass begin/end. So the skeleton's barrier and pass structure is fixed per compile, and only the
    content inside it is GPU-chosen. Barriers go between groups (and between systems with a read/write edge), and a
    skipped system costs an empty command, not a branch on the CPU. Work graphs (`VK_AMDX_shader_enqueue` / D3D12 work
    graphs) would lift this, but they aren't portable yet. Note them as the endgame, not the plan.
  - Bindless graph images (§7.8) are what lets a GPU-chosen command run without the CPU binding anything, which moves
    bindless up the priority list.
- **Debugging and probes** read GPU state for display only (GRAPH board, probes). They never feed back into logic.

### 7.6 Ordering and the command buffer

- Ordering by `in/out/inout` within a group is fine. **Two writers of the same component or image in one group with no
  edge between them is a compile error**, not "declaration order wins silently". Additive image writes (lamps into `lit`)
  can be ordered with `[Blend(add)]` writes, and the error should say which systems clash and in which group.
- Flushing the command buffer at group boundaries invalidates compaction lists. Rebuild only the queries whose tags
  changed (the flush knows which tags it touched), not every query every group.
- Concurrent `cmd.set` on the same entity from two threads: define it as last-writer-undefined, and make `atomic`
  explicit (`Health -= dmg` must go through `InterlockedAdd` or an `Events<Damage>` row).

### 7.7 Reuse what exists instead of drafting it fresh

- **Init = `[Cached]`.** Fills that run "once / on a CacheDeps change" are what `[Cached]` already does (plus the new
  `Slang/CacheDeps.cs` in the working tree). One caching concept. The Init group is just the systems whose writes are all
  cached.
- **The meshlet store already exists.** `Meshes` (xanadu.mesh) has 128/128 pages, `MeshVertex`, `Meshlet` with ball and
  cone, task culling, and `ISurface` generators (`pool.grid(surface)`). Extend it with LOD, global residency and
  `MeshRef`. Don't start a parallel store. The Weber-Penn tree forms baked on 2026-12-02 are the first real `Init`
  customer.
- **`.xshape` should be 3D Xif, not a sibling format** (memory: `xif-everything-direction`, `binary-file-formats`).
  Versioned binary, `Serialisation` / `Storage` split as drafted.
- **Hand-shaping deltas key on surface parameters (u, v), not vertex indices.** Change a parametric base's tessellation
  and index-keyed deltas land on the wrong vertices. Deltas stored in parameter space survive retessellation.

### 7.8 Bindless: widen it, and move it later

- World samples **no textures** today. It is procedural, and `frame.slang` is the only `sampled(` user, reading graph
  images. Asset textures don't block anything in the paradigm work, so Phase 1 shouldn't be bindless asset textures.
- What bindless *would* fix now: **graph images**. `host.md` §6 lists "a canvas run binds as any graph draw does, a CPU
  cost per run". Put graph `Image<T>` (storage and sampled) into the same global descriptor heap, with asset textures
  joining later. The SDL_GPU device layer has to own a fixed set index for it; check that before designing the DSL
  surface.

### 7.9 Separate compilation is its own track

This is a real win, but it is a compile-pipeline change (`ShaderStack.Compose` → per-system modules with a shared
declarations module, using Slang's module linking), not part of the paradigm. Measure first: where the time goes in a
world compile today, and how big the composed body is. Then do it after Phase 2, when systems declare their reads and
writes and the split points exist.

### 7.10 Proving ground: world first, RTS second (decided 2026-12-02)

The draft wipes `Games/world` and `Games/arena` and proves the model on a new RTS. I'd turn that around:

- world is the stack that **exposed** the problem: the 60-call `graph()`, G-buffer smuggling, `s.mat` selectors,
  `copy /` index arithmetic. It already has a G-buffer, mesh draws per kind, stencil shadow volumes, smoke with blending,
  water and leaf cards. If the new model carries world, it carries the game. A green-field RTS designed around the model
  proves less.
- world also has today's commits and uncommitted edits. Deleting it is the user's call, not a handoff default.
- Suggested order: port world's geometry kinds onto mesh systems + the visibility buffer + material systems (arena can
  go, since world supersedes it), then build the RTS for scale (10k–50k entities, GPU spawn/despawn, links with
  generations).

### 7.11 Revised phases

1. **Global GPU world core** (§7.4b): stacks register into it; `Store`, `Entity(index, gen)`, columns, tag bitmask, resources, command buffer, user-declared
   groups, ordering by reads/writes with clash errors, incremental compaction. The GRAPH board draws groups and systems.
   Retire `use stack`. Port `Pool<T>`/`IPooled` users onto systems (Lab/particles, Lab/fountain).
2. **Visibility buffer as a library** (`xanadu.vis`): pure `corner()` geometry programs, `covers()` for masks,
   `drawnClusters`, tile classify, work rows with `[Linked]` reads, exactly-one material tag. A test stack with 2
   geometry kinds × 2 materials, one masked.
3. **world onto it**: geometry kinds → entities + mesh systems, looks → material systems, `graph()` → groups. The
   G-buffer, `Water = 900` and `copy /` are gone.
4. **Bindless graph images**, then asset textures. Needed for a GPU-walked graph (§7.5), so this may move to sit
   right after Phase 1.
5. **Separate compilation** (measure first).
6. **Mesh assets:** extend `Meshes` with LOD and residency, 3D Xif with (u, v)-keyed deltas.
7. **RTS at scale.**

### 7.12 Questions for the user before Phase 1

1. ~~world?~~ **Decided 2026-12-02: keep world, port it first** (§7.10 overrides §5's wipe for world).
2. ~~CPU/GPU ownership?~~ **Decided 2026-12-02: GPU only, never back to CPU land; manual authoring last** (§7.5).
3. ~~One global GPU world?~~ **Decided 2026-12-02: yes, for perf and for logic** (§7.4b).
4. ~~Library or compiler?~~ **Decided 2026-12-02: library.** System kinds, the visibility buffer, `Surface` and the named groups are Slang on the GPU side; the C# compiler stays a thin generic lowering (§7.2). Nothing goes back to CPU land.

### 7.13 Phase 1 decisions (user, 2026-12-02)

1. **The world is built on `[Shared]` now.** `xanadu.world` (Slang) holds the store as a `[Shared]` block; every
   component is a `[Shared]` column, every tag a `[Shared]` stamp column. Stacks still compile alone; shared lists already
   live across frames and materials and order writers before readers (`SharedOrder`). Separate compilation (§7.9) later
   swaps the plumbing, not the authoring.
2. **The canvas keeps its `[Rows]` systems this phase.** It is a live second path, listed in §7.1's table to retire; a
   stack with `[Rows]` lowers through `BuildSystems`, any other stack's `[System]`s run over the world.
3. **Lab/fountain is the first port**, then Lab/particles, then `Pool` / `IPooled` / `Lives` go.
4. **The host owns the frame's group order** (user, 2026-12-02). The order is still written in Slang: the library's
   groups in `xanadu.world`, a stack's own placed with `[Group(after: X)]` / `[Group(before: X)]`. The host merges
   every open stack's groups and runs each library group once for all of them, with one flush. `graph()` no longer
   calls groups; work that has to sit between groups is a schedule system (`[System(Collide)] void grow() { … }`).

### 7.14 Phase 2 progress (2026-12-02)

Slice 1 is built: `xanadu.vis` (library) and `Lab/vis` (2 geometry kinds × 2 materials, the leaf masked).

- **Geometry kinds are tags with pure functions** (`IGeometry`: `meshlets`, `counts`, `corner`, `triangle`, `covers`).
  The raster and the materials call the same functions; nothing rides from raster to material but the id.
- **Which kinds a stack draws is a link-time type.** The library declares `extern struct Geometries : IGeometries`;
  the stack exports `struct Geometries : IGeometries = vis.Kinds<Slab, Leaf>;` (a variadic generic that dispatches by
  kind number). The compiler's only part is lifting `export` lines out of the stack's namespace; it never names a vis
  type (§7.2).
- **Clusters:** `Clusters` (every kind's `(entity, meshlet, kind)` for the frame) and `Drawn<G>` (the ones kind G draws,
  its mesh draw's copies). The id is `makers.cluster(index, triangle)`: `CLUSTER << 30 | index << 7 | triangle`.
- **Raster:** one mesh draw per kind, placed in perspective through the orbit camera (`m.seen(world, normal, camera)`,
  new beside the Eye form, so depth tests per pixel), its shade discarding where `covers` says no.
- **Materials are `[Pixels]` passes** over the whole image: `VisPoint p = seen().at(…).on<Stone>(clusters);` rebuilds
  the triangle through `Geometries` and meets the pixel's ray with it (`crossing`, shared with `Seen.onMesh`).

Slice 2, same day:

- **Tile classify, with no graph change.** `TileLists` (block) holds each material's 8 × 8 tiles. A `[Pixels]` pass calls
  `tiles.classify(seen(), clusters)`: a tile's threads OR their entity's material slot in groupshared, then append the
  tile once per material. `tiles.queued(work)` writes one `Commands` entry a material, sized to its tile count, and
  `work.run(stone, paint)` runs the material passes as GPU-picked `[Pixels]`: a workgroup per tile, the pixel from
  `tiles.pixel<Stone>(canvas)`.
- **Materials are a link-time list too:** `export struct Materials : IMaterials = vis.Tags<Stone, Paint>;`. A
  material finds its own slot by comparing tag stamp columns (`List` is a pointer), so nothing is numbered by hand.
- **Exactly one material, by construction:** `world.material<Stone>(e)` takes the stack's other materials off as it
  gives Stone. `world.tag` still adds beside them; an entity with none is drawn but shown by no material.
- **Listing runs in the Geometry group:** a schedule system, `[System(Geometry)] void listing() { … }`.

Left:

1. **Init after a hot reload** spawns the lab's entities again (the world outlives the stack): Phase 1's "free a
   closed stack's entities".
2. A material pass still reads `canvas.size` for the box; a box over 1920 × 1080 needs a bigger `TileLists`.
3. Then Phase 3: world onto it.

### 7.15 Phase 3 progress: world onto the visibility buffer (2026-12-02)

The port goes one geometry kind at a time, each slice checked by eye against the same view before and after.

**How a ported kind sits in world while the rest are not ported yet:** the kinds on vis are entities, drawn after every
other G-buffer draw into `visDepth` / `visIds`, sharing `gDepth`, so an id lands only where its kind is nearest. Their
materials are GPU-picked `[Pixels]` over their own tiles and write the G-buffer at those pixels, so lighting, AO and
shadows read them as before. When every kind is on vis, the materials light directly and the G-buffer goes.

**Slice 1, rocks:** `Boulder` (component) + `Lump` (geometry kind) + `Rocky` (material). `plantRocks` still bakes the
cached list (collision reads it); an Init system makes an entity per planted rock and despawns the old ones when another
world is planted (`rocksPlanted` / `rocksMade`). `Lump.shows` is the old task-stage cull; listing runs in `graph()`
after `play()` so it culls with this frame's eye. Rocks look the same as before (falls lookout, `viewFrom` 11).

Found on the way:

- `BuildWorld` blanked `[Tag]` / `[Component]` marks at offsets from before it renamed entity systems: a tag declared
  after an entity system came out garbled. Fixed (marks first).
- Library names lose to a stack's: world's `Drawn` flag hid `vis.Drawn<G>`, and `world` was a local name in four files.
  Renamed in world (`Visible`, `place`).
- `xanadu.vis` grew first-person forms: `Drawn.drawn(m, all, eye)`, `Visibility.at(pixel, eye, centred)`, `Eye.ray` /
  `Eye.along`; `IGeometry.shows(e)` for culling; `VisPoint.facet` (the flat normal, for faceted looks that used `ddx`).

**Slice 2, haystacks:** `Haystack` (component) + `Dome` (geometry kind) + `Straw` (material), made by Init systems
from `stackAt` like rocks (`stacksMade`); collision still reads `stackAt`. The planted stamp is the world's now,
`planted` in world.slang (set by `plantRocks`, the last planting pass), each kind keeping its own made stamp. Rocks and
haystacks share their 26-corner shell (`shellTriangle`). `viewFrom` 32 stands over a field's haystacks. Same look as
before.

Found on the way: a stack's lists past the 64th (`ListReach.MaxLists`) were silently given no address, so the next
query list in world (`unmakeStacks`'s) lost the device. The cap is 256 now, a stack pushes only the part of the
addresses' block it declares, and going over is a build problem naming the list. World's columns, stamps and queries
all count, so this will come back as more kinds land; past 256 the answer is fewer lists (one column per component
family), not a bigger block.

**Archetype world store (2026-12-02):** replaced per-component/per-tag world lists with a fixed set of 16 shared lists (archetypes, double-buffered word heap, homes, rows, command buffer). Systems dispatch over world rows via `over: world`; column starts and payload slots are 4-word (16-byte) aligned for `SpirvAlignment`; `commands` capacity is `n * 4`.

**Slice 3, arches, windmill sails, and flags (2026-12-02):**
- `Arch` (`BridgeArch` + `BridgeStone`), `WindmillSail` (`SailWing` + `SailCloth`), and `Flag` (`Banner` + `FlagCloth`), each spawned by `Init` systems on `planted` (`archesMade`, `sailsMade`, `flagsMade`).
- Sails and flags use 2 meshlets per entity (`meshlets => 2`): meshlet 0 solid (spar / pole), meshlet 1 alpha-masked via `covers()` (open lattice + half-furled canvas / swallowtail notch), eliminating `m.corner.colour.a` part smuggling.
- Verified with `VisTests` and live GPU views (windmill `viewFrom` 6, bridge `viewFrom` 12).

**Slice 4, birds, church spire, and fences (2026-12-02):**
- `Flock` (`BirdFlock` + `Feather`), `ChurchSpire` (`Spire` + `SlateSpire`, 2 meshlets: slate faces + gilt ball/cross), and `FenceRun` (`PicketFence` + `TimberFence`, 2 meshlets: 80/112 pickets + 32/48 rails so both fit `vis.MOST = 128`).
- Verified with `VisTests` and live GPU views (`viewFrom` 1 Upper Village: picket fences and wheeling birds; `viewFrom` 31 church).
**Slice 5, 32-material cap + roofs and lamp bulbs (2026-12-02):**
- Raised `SET_MOST` (`device_layer.c`), `BuildPicked.MostPasses` (`BuildPicked.cs`), and `vis.MATERIALS` (`vis.slang`) from 8 → 32, storing `PickedPasses` on `StackBuild.Run` so `PassUniforms` stays 16 uints.
- Fixed `vis.Tags.only<T>` to only untag materials a live entity actually holds (1 command for newborns instead of `MATERIALS + 1`), preventing `world.commands` overflow during `Init`.
- `Roof` (`GableRoof` + `RoofTile`, part resolved from `p.triangle` with finite-difference relief normals, no `ddx`/`colour.r` smuggling) and `LampBulb` (`BulbSphere` + `LampGlow`, reading the 4 stored meshlet pages from `pool`, proving §7.4's stored-meshlet `corner()` path).
- Verified with `VisTests` + `PickedPassTests` (11/11) and live GPU views (Town + Upper Village).

**Slice 6, masonry (`solids[]`) (2026-12-02):**
- `BuildingSolid` (`BoxSolid` + `Masonry`, 112/60 chamfered/octagonal loft), spawning every visible solid from `solids[]` on `planted` (`solidsMade`). Bumped `MostClusters` to `32768`.
- Verified with `VisTests` (2/2) and live GPU Town render (timber-framed houses, windows, stone well, market stalls, distant castle — pixel-identical).

**Slices 7 & 8, creatures, projectiles, and trees (2026-12-02):**
- `Creature` (`CreatureBody` + `CreatureMat`, 16 meshlets per mob — retires `copy / CreatureParts` arithmetic) and `Projectile` (`ShotBolt` + `ShotGlow`).
- `PlantedTree` (`TreeMesh` + `TreeFoliage`, dynamic-LOD meshlets for crown core, trunk, branches, twigs, and alpha-masked leaf cards via `covers()`, with finite-difference bark furrow normals and zero `colour` smuggling). Bumped `MostClusters` to `65536`.
- Verified with `VisTests` (2/2) and live GPU Bridge view (`viewFrom` 12: birches, oaks, bark, branches, leaf cards, bridge masonry & arches, hilltop cottages & fences).

**Slices 9 & 10, grass and terrain — all 16 opaque kinds on `xanadu.vis` (2026-12-03):**
- `GrassPatchSlot` (`GrassClump` + `GrassMat`, 1,600 sliding patches, 1..16 meshlets each by distance, zero `colour` smuggling).
- `TerrainPatch` (`TerrainMesh` + `SoilMat`, 1,792 clipmap patches, 2 meshlets: 8×8 grid 81/128 + four skirts 72/64).
- `river(...)` now runs right after `work.run(...)`, depth-testing against the vis-rendered riverbed.
- **Every opaque surface in `Games/world` (16 geometry kinds × 16 materials) is now on the GPU archetype ECS + `xanadu.vis` visibility buffer.** Water (`river`) and `smoke` stay forward draws; shadow volumes stay stencil-only.
- Verified with `VisTests` (2/2) and live GPU Town render (cobbles, hillside, grass, houses, roofs, well, stalls, bulbs, castle).
- Compile note: with 16 material passes each expanding `Geometries.corner`/`triangle` over all 16 kinds (256 inlined instantiations in one monolithic module), compile + pipeline creation takes ~40s + driver time. Next tracks: **Phase 3 cleanup** (dropping the intermediate G-buffer / `Water = 900` or separate compilation §7.9 / `Geometries` dispatch optimization).

### 7.16 Phase 4 progress — Vulkan Descriptor-Indexing Bindless Graph Images & Asset Textures (2026-12-03)

- **Global bindless descriptor set (set 4)** in [HostCore/Native/device_layer.c](/var/home/dhs/xanadu/HostCore/Native/device_layer.c) + [Rendering/DeviceLayer.cs](/var/home/dhs/xanadu/Rendering/DeviceLayer.cs):
  - Set 4 (`UPDATE_AFTER_BIND | PARTIALLY_BOUND`): binding 0 = `SAMPLED_IMAGE[4096]`, binding 1 = 6 static samplers (`LinearClamp`, `LinearRepeat`, `PointClamp`, `PointRepeat`, `AnisoClamp`, `AnisoRepeat`), binding 2 = `STORAGE_IMAGE[4096]`.
  - `CreatePipelineLayout` pads every compute and graphics pipeline layout to 5 sets (`empty_set_layout` for gaps, `bindless_set_layout` at set 4); `CmdBindPipeline` binds set 4 automatically on every pipeline bind.
  - `CreateImage` / `DestroyImage` + `CmdPipelineBarrier` track every `VkImage`, its current layout, and auto-reclaim views/slots on destroy; `xdv_bindless_sampled`, `xdv_bindless_storage`, and `xdv:bindless_ready` resolve SDL 3.2 `VulkanTextureContainer` (offset 40 → `activeTexture` → offset 24 `VkImage`) safely.
- **Slang DSL & compiler** ([stage.slang](/var/home/dhs/xanadu/Assets/Shaders/Library/xanadu/stage.slang), [attributes.slang](/var/home/dhs/xanadu/Assets/Shaders/Library/xanadu/attributes.slang), [ListReach.cs](/var/home/dhs/xanadu/Slang/ListReach.cs), [SlangReflection.cs](/var/home/dhs/xanadu/Slang/SlangReflection.cs)):
  - `TextureHandle`, `SamplerLinearClamp`..`SamplerAnisoRepeat`, `sampleBindless`, `sampleBindlessLevel`, `loadBindless`, `storeBindless` (all using `NonUniformResourceIndex`).
  - `[Asset("path")] uniform TextureHandle` auto-loaded via `HostTextures.LoadBindless` → `ShaderParams`.
  - `bindlessSampled(img)` and `bindlessStorage(img)` for graph `Image<T>`s packed into uniform slot 3 (`ListReach` / `ListAddresses`) right after buffer addresses, with automatic layout transitions in `ComputeNodes` / `ImageDraws` and zero per-pass SDL_GPU image/sampler bindings.
- **Verified**: `BindlessTests` (4/4) and live Vulkan GPU render of [Lab/bindless](/var/home/dhs/xanadu/Assets/Shaders/Lab/bindless/bindless.slang) composing 2 procedural graph images + 2 `[Asset]` SVG textures dynamically in one zero-binding compute pass.
