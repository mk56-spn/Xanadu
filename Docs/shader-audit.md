# Shader DSL and library audit (2026-11-27)

**Decided 2026-11-27:**
- Done: `[Instance]` (with `ShaderSourceUniforms`; per-item values are copies), `xanadu.tween` (with `TweenPool`'s GPU
  upload), `Lab/zz_knot_test`, and the stale `[Draws]` text (docs, `stage.slang`, the XS008/XS009 lint test).
- Done: defaults. `[Pass(over: n)]` is 64 threads, `[Pixels]` / `[Pixels(over: x)]` 8 × 8 tiles, `[Draw(shade: f)]` one
  cell, `[MeshDraw(shade: f)]` 128 corners and triangles; `counts: pool` reads a mesh pool page (17 `parts()` gone).
- Done 2026-11-28: slice 4, `Meshes` ships `restart` and `bounds` as block passes (`pool.restart()`, `pool.bounds()`).
- Done 2026-11-28: slice 5's `mesh` part. `space` (turns, `Placement3`, `Camera`, `SurfacePoint`, `lights.`), `surfaces`,
  `bends` and `mesh` (pool, mesh draws, shapes). `lights` went to `space`, not `light`: `march` needs it and `light` imports `mesh`.
- Done 2026-11-28: slice 5's `shape` part. `shape` (what a shape is and can do: placement, anchors, `sdf.`, joins and
  changes, `Measured`), `prims` (`Circle` .. `Egg`) and `lines` (`Outline`, `Polyline`, `Arrow`, `Digits`); `scene` keeps solids and recording,
  `shooting` shoots it, both in the `scene.` namespace (Slang merges a namespace across modules).
- Done 2026-11-28: slice 6. `colours` (the named colours), `tonemap` in `filter`, `shadows` (the casters; `IShadows`
  stays in `light`), `attributes` (re-exported by `stage`). Not done: `stage`'s compute side, which reads `ItemInput`,
  `frame` and `Canvas`, so it can't be re-exported by `stage`, and nine code generators import `stage` alone.
- Done 2026-11-28: slice 7, `Counter` is gone (`Stored<uint>`, which `copies:` and `[Copies]` take), and `swarm`,
  `klein_swarm`, `raymarch_tiled` keep `Stored` values. `[Kept]` stays: it is written only where something lands,
  while a `[History]` pair rewrites every pixel each frame and holds two images.
- Done 2026-11-28: slice 8's `slot`: `inGrid(k, cells, apart)` in `space`. The tours' `remake` / `kept` / `live`
  stay: stacks share no include, and tour code doesn't belong in the library.
- Done 2026-11-28: slice 9. `particles.lived`, `rotation3`; labs call `lights.rim` / `lights.diffuse` (already there).
- Done 2026-11-28: slice 10. A draw with `blend:` never writes depth; `[Translucent]` is `deform`'s alone.
- Done 2026-11-28: slice 11. `MeshPart.at(uv)` is `place(uv)`, `bvh.IVisit.leaf` is `reach`; the tense rule is
  `shader-style.md` XS010. Open: whether the shape joins (`and`, `minus`) keep operator names.
- Waiting on the user: slice 12 (block language) and 13 (pruning vocabulary).
- Keep: named colours (for beginners), `[Precise]` / `[Compact]` (a cheap format knob, nobody needs it yet).


Read-only audit of the stack DSL (`Slang/`, `Rendering/`) and the Slang library
(`Assets/Shaders/Library`). Nothing is shipped, so every row may be deleted, merged or renamed.

How the numbers were made:

- **Uses** are attribute or name occurrences on non-comment lines of `Assets/Shaders/**.slang`,
  split into **user** (everything outside `Library/`) and **lib** (inside it). **Stacks** = how many
  stack folders use it. There are 144 `.slang` files in `Assets/Shaders` in 90 stack folders
  (Lab 35, Learn 25, Game 16, Ui 5, Layers 4, Editor 2, Engine 1, Misc 1, `new_shader` 1).
- **Unused** library names: no match in any stack, tour, `Rendering/Shaders/*.slang`,
  `Tools/Labs/Shaders/*.slang` or `Slang/StackPresets.cs`. Tests were not searched, and some
  of these are used by C# generated code (probes) or are deliberate vocabulary (colour names).
  Unused is a prune *candidate*, not a verdict.
- Import counts are not useful: 103 of 183 imports are `import xanadu;`. Use is judged by names.

---

## 1. Language surface

Where the compiler reads each word: `Slang/BuildDeclarations.cs` (declaration words), `BuildPasses.cs`
(`[Pass]`, `[Pixels]`, `[Draw]`, `[MeshDraw]` and their flags), `BuildBlocks.cs` / `BuildBundle.cs`
(blocks, `Slots`, `Gathered`), `StackLibrary.cs` (`[Schedule]`, `[Block]`), `ImageDeclarations.cs`
(image life and format), `DeformGrid.cs` (`[Grid]`), `ShaderSourceUniforms.cs` / `stage.slang` (`[Default]` family).

### 1.1 Nodes: things that run

| Word | What it does | User uses (stacks) | Verdict |
|---|---|---|---|
| `[Pass(threads, over: n \| groups: g)]` | 1D compute pass; `graph()` calls it | 68 (31); lib 6 | **keep**, make `threads` optional (default 64). See 1.4 |
| `[Pixels(w, h[, over: image])]` | 2D compute over the item's pixels, or an image's texels | 25 (11) | **keep, drop the tile args**: all 25 are `(8, 8)`. `[Pixels]`, `[Pixels(over: img)]` |
| `[Draw(cols, rows, shade:, blend:, copies:)]` | graph draw: vertex stage over a grid, instanced by `copies` | 15 (13) | **keep**, make the grid optional: 11 of 15 are `(1, 1)` |
| `[MeshDraw(corners, tris, shade:, blend:, counts:, task:, copies:)]` | graph draw through the mesh (and task) stage | 22 (16) | **keep**, defaults for the sizes and `counts:`. See 1.4 |
| `[Schedule]` | library routine that expands into graph() steps (`sort`, `bvh.build`) | 0; lib 2 (`sort.slang:107`, `bvh.slang:153`) | **keep**, but it cannot call block passes (3.2) |
| `[Grid(cols, rows)]` | on `deform`: cut each level-item rect into cells | 1 (`Lab/zz_knot_test`); `StackPresets.cs` | **keep, low value**. Lint XS008/XS009 exist for it; overlaps `[Draw(c, r)]` (1.4) |
| `Commands` (+ `.set/.use/.run`) | GPU-written list of passes; graph() runs it through generated commands | 2 (2): `picked_passes`, `flood_rounds` | **keep** (just built; `BuildPicked.cs`) |
| `[Translucent]` | draw's triangles test depth, never write it | 2 (2): `bvh_march/sparks`, `Engine/canvas/draws` | **merge** with `[Opaque]` (1.5) |
| `[Opaque]` | draw writes depth | 1 (`Engine/canvas`) | **merge** (1.5) |
| `[OrderDepth]` | draw orders by depth for the engine's canvas | 2 (1): `Engine/canvas/draws.slang` | **keep, engine-only**; hide from the editor's hints |
| `[OneSided]` | mesh draw drops back-facing triangles | 2 (2): `culled_meshes`, `lod_meshes` | **keep**; compiler refuses it on `[Draw]` |
| `[CoversBox]` | draw covers the item's box, not its quad | 0 (written by `present` lowering, `stage.slang:117`) | **keep, internal**; do not document as authorable |

### 1.2 Resources: things that live

| Word | What it does | User uses (stacks) | Verdict |
|---|---|---|---|
| `List<T>` | GPU buffer; `Ptr<T>` under the device layer | 58 (20) | keep |
| `[Size(n)]` | list length; image `[Size(w, h)]`; block sizes | 73 (32); lib 12 | keep |
| `Image<T>` | texture, frame life by default | 35 (11) | keep |
| `[Scale(s)]` | image size as a fraction of the box/screen | 11 (4) | keep. 7 of them are `dual_kawase`: a chain of halvings, a hint of a wanted `[Mip]` (3.4) |
| `[Clear(v)]` | image clear value | 3 (2) | keep; lists lack it (3.2) |
| `[Precise]` / `[Compact]` | image texel width (r32f / r16f, rg8 etc., `Texels.cs`) | **0** / **0** | **delete both** from the declaration grammar; nobody sets them. Default formats are enough until one stack asks |
| `[Kept]` | image survives frames (per material/item) | 1 (`Lab/trails/build.slang:8`) | **prune candidate**: lists are always kept, so `[Kept]` exists only for images. Try `[History]` alone in `Lab/trails`; delete `Kept` if it does the job |
| `[Cached]` | resource filled once per stamp of its inputs | 13 (11): 8 `Meshes` pools, 1 list, 2 images | keep. The word clash with `Kept` is the real cost; if `Kept` goes, none |
| `[History(x)]` | last frame's copy, swapped by the runner | 1 user (`trails`); lib 2 (`field`, `Events`) | keep |
| `Stored<T>` | one T, used by plain name; `typealias` of `List<T>` | 6 (4) | keep; 3 stacks still hand-roll one-element lists (3.3) |
| `Counter` | `typealias` of `List<uint>` | 2 (2): `particles`, `copies` | **merge into `Stored<uint>`**; let `copies:` take a `Stored<uint>` |
| `[Host]` | list the CPU fills | 10 (3): `Engine/canvas` 8, `graph_board`, `notes` | keep |
| `[Shared]` | one frame-wide resource by name across materials | 11 (3): `probe_lanes`, `shared_look`, `shared_paint` | keep (the probes need it) |
| `[View]` | image filled by drawing a canvas subtree | 1 (`Lab/view_mirror`) | keep; a Stage F feature with one lab user |
| `[Reported]` | list read back to the CPU a few frames late | 4 (2): `probe_lanes`, `chess` | keep |
| `Slots` | free-place bundle (built in, `BundleKinds`) | **0** in stacks; lib 1 (`Pool`) | **merge into blocks** when blocks may hold blocks (3.2); the user kept it built in on 11-26, a scoped call |
| `Gathered<T>` | append-list plus count (built in) | 1 (`Lab/particles`); lib 1 (`Pool.alive`) | same as `Slots` |
| `[Block(sizes)]` | library struct owning lists, passes and functions | 0 user; lib 6 (`Meshes`, `Events`, `Pool`, `Commands`, `Field`, `Trails`) | keep: the right unit. The layer the rest should fold into |
| `[Copies]` | marks the block part `copies: block` draws by | 0 user; lib 2 (`Meshes.book`, `Pool.alive`) | keep |

### 1.3 Uniform marks

| Word | What it does | User uses (files) | Verdict |
|---|---|---|---|
| `[Default(...)]` | uniform's default, 1 to 4 numbers | 183 (61) | keep |
| `[Options("a\|b")]` | named choices for an int | 4 (4) | keep |
| `[Fit]` | uniform takes the item's shape size | 1 (`Game/flare`) | keep (editor FIT) |
| `[Global]` | library-declared read-only buffer every shader sees | 0 user; lib 4 | keep, library-only |
| `[Instance]` | uniform keyable per item by a group track | **0** in `Assets/Shaders`; read by `ShaderSourceUniforms.cs` | **prune candidate**: either some level shader uses it or delete the reader |

### 1.4 The overlaps

**`[Draw]` vs `[MeshDraw]`.** Different pipelines (vertex-pulled grid versus mesh/task stage), same
options (`shade`, `blend`, `copies`). Keep both. Share the option parser (`DrawDeclaration` and
`MeshDrawDeclaration` in `BuildPasses.cs` are two near-identical regexes) and remove the
boilerplate every user writes:

- 17 of 22 `[MeshDraw]` use `(128, 128, …)`, the page size from `xanadu.mesh`. Default it.
- 15 stacks define the same line, `uint2 parts() { return pool.counts(); }` (22 lines in all, e.g.
  `Lab/meshes/meshes.slang:64`, the four `Learn/tour_mesh*`). When `copies:` names a `Meshes` block,
  `counts:` should default to its counts. Or allow `counts: pool.counts`.
- 11 of 15 `[Draw]` are `(1, 1)` instanced quads. `[Draw(shade: f, copies: n)]`.
- The four tours also repeat `kept` / `live` shade wrappers, `remake` and `slot(k)` (3.1).

**`[Pass]` vs `[Pixels]` vs `[Grid]`.** `[Pass]` is 1D over a count, `[Pixels]` is 2D over the
box or an image (`over:` means a count in one and an image in the other). `[Grid]` is a
vertex-cut, not a pass at all; it is a second spelling of `[Draw(cols, rows)]` that only a graph-less level
item can use. Smallest fix: optional thread counts and a default 8x8 tile. Later: `[Pass(over: image)]`
replaces `[Pixels(over: image)]` (parameter lists differ, so medium risk). `[Grid]` stays while level items
without a graph need inner corners.

**Persistence words.** Several words say "survives a frame" and each means something else:

| Word | Resource | Survives | Refilled |
|---|---|---|---|
| (none) | image | no, pooled | every frame |
| (none) | list | yes | by passes |
| `[Kept]` | image | yes | by passes |
| `[Cached]` | list/image/block | yes | only when its inputs' stamp changes |
| `[History(x)]` | copy of x | yes, swapped | never; it is last frame's |
| `Stored<T>` | list of one | yes | by passes |
| `[Host]` | list | yes | by the CPU |

Plan: `[Kept]` goes if `[History]` can replace it, `Counter` folds into `Stored<uint>`, `[Precise]` and
`[Compact]` go. That leaves `[Cached]`, `[History]`, `Stored`, `[Host]`, each with its own mechanism.

**Bundles vs blocks.** `Slots` and `Gathered` are compiler-built (`BundleKinds`, bookkeeping list, `book`
offsets) while `Meshes`, `Pool`, `Events`, `Field`, `Trails`, `Commands` are library blocks. There is no stack
use of `Slots` and one of `Gathered`; they live inside `Pool` and `Events`. Every library block is the
simpler mechanism. Folding them in needs nested blocks (3.2).

### 1.5 Small merges and stale text

- `[Translucent]` and `[Opaque]` are two spellings of "write depth or not". Derive it from `blend:` (a blended
  draw never writes depth, an overwrite draw does) and keep one override. `Engine/canvas/draws.slang:119,165`
  then loses both words.
- `Docs/shader-style.md` XS008/XS009 and `stage.slang:138` still mention a `[Draws]` buffer. The compiler
  has no `[Draws]` (grep of `Slang/` and `Rendering/` is empty); the old `[Pages(n)]` is gone too (`BundleKinds`
  keeps Slots and Gathered only). Fix the text.

---

## 2. Library modules

Lines are `wc -l`. "Unused" counts public names with no match outside their own module (see the
method note). Many are vocabulary (colour names, blend modes, shape types the tours do not show).

| Module | Lines | Public names | Unused | Notes and verdict |
|---|---|---|---|---|
| `shape` | 1532 | 108 | 29 | **split.** See 2.1 |
| `mesh` | 1507 | 129 | 30 | **split.** See 2.1 |
| `scene` | 1056 | 54 | 20 | **split.** 800 lines are one `namespace scene` |
| `light` | 706 | 47 | 10 | split shadows out (2.1) |
| `colour` | 650 | 212 | 120 | 141 named colours; **split** names and `tonemap` out |
| `stage` | 637 | 39 | 20 | split the compute side out (2.1) |
| `rhythm/play` | 445 | 57 | 38 | game API; only `Game/hit_bar` imports `rhythm`. The other 38 names are unused |
| `noise` | 452 | 28 | 10 | `Warped`, `Octaves`, `Fractal`, `worley` unused outside |
| `filter` | 445 | 43 | 7 | `dither`, `bayer`, `deband` unused |
| `pattern` | 527 | 26 | 6 | `Cells`, `Columns`, `Rows`, `hexDistance`, `scattered` unused |
| `anim` | 386 | 61 | 8 | `probeClip`, `probeKey`, `xanaduSited` are generated-code hooks |
| `looks` | 383 | 27 | 0 | ok |
| `store` | 338 | 21 | 3 | `keepLarger/keepSmaller` unused |
| `curve` | 327 | 17 | 1 | ok |
| `march` | 298 | 24 | 2 | `Footprint`, `joined` unused |
| `particles` | 288 | 38 | 9 | `attracted`, `carried`, `flowed`, `limited`, `steered`, `flowAt` unused: Lab/particles uses its own `Book` data |
| `math` | 280 | 48 | 4 | `angleTo`, `cos01`, `randomIn`, `remapped` unused (`remapped` is in shader-gaps.md "Fixed") |
| `gradient` | 259 | 20 | 5 | `Conical`, `Diamond`, `Focal`, `Spiral`, `Square` have no stack |
| `ease` | 199 | 35 | 0 | ok |
| `bvh` | 213 | 14 | 2 | ok |
| `tween` | 185 | 12 | 11 | **dead: delete.** Not in `xanadu.slang`, imported by nothing, no C# loads it. `Core/Tweens/Tween.cs` only mentions it in a comment |
| `blend` | 163 | 23 | 11 | 11 blend modes unused: it is the mode list, fine |
| `paint` | 145 | 6 | 1 | ok |
| `sort` | 121 | 9 | 4 | one `[Schedule]`; used by `bvh_march` only |
| `steps` | 118 | 7 | 1 | `slideshow` unused |
| `sprite` | 102 | 7 | 2 | ok |
| `field` | 93 | 10 | 2 | block, one user (`Lab/particles`) |
| `probe` | 81 | 7 | 7 | generated-code hooks (`ProbeNodes.cs`); not dead |

### 2.1 Splits (modules over about 600 lines)

By what the parts do. Each new file is a module re-exported from `xanadu.slang`, so no stack changes.

**`shape` (1532)**

| New | Lines now | Holds |
|---|---|---|
| `shape` | 33-202 (about 200) | `side`, `anchor`, `sdf` namespaces, `Placement`, `IPlaced`, `IMeasurable`, `IShape` |
| `shape.prims` | 203-822 (about 620) | `Circle` .. `Arch` |
| `shape.lines` | 823-1111 (about 290) | `Outline`, `Polyline`, `Arrow`, `Digits` |
| `shape.ops` | 1112-1532 (about 420) | `Union` .. `Swirled`, the `P`/`S` extension chain, `Measured` |

**`mesh` (1507)**

| New | Lines now | Holds |
|---|---|---|
| `space` (new) | 1-159 | `Placement3`, `IPlaced3`, `Camera`, `rotate3`: used by `march`, `light`, `scene`, so it should not live in the surface module. Today `march` imports `mesh` for `Camera` |
| `mesh.surfaces` | 160-841 (about 680) | `Sheet` .. `Tapered`, placed/surface extensions |
| `bends` (new) | 842-988 | the `ItemVertex` 2D bends (`curl`, `wave`, `twist`, `sway`, `jitter`): what XS008 lints; needs no mesh |
| `lights` namespace | 989-1047 | move to `light.slang`; it is the grid's lighting |
| `mesh` (pool) | 1048-1507 (about 460) | `MeshVertex`, `Meshlet`, `ITriangles`, `Meshes` block, `MeshPage` |

**`scene` (1056)**: `scene.solids` (`Solid`, 51-147), `scene.record` (`Scene`, `Part`, `Object`, `partOf`,
148-330), `scene.shot` (distances, `marched`, `shoot`, `surface`: about 500).

**`light` (706)**: `light.shadows` takes 299-644 (about 345: `IShadows`, `Unshadowed`, `BothShadows`,
`ShadowMap`, `LampShadow`, `ScreenOcclusion`, `ShadowMask`). The rest is 360 lines.

**`colour` (650)**: `colour.names` (the `colours` namespace 262-588; 141 constants, about 120 never used),
`tonemap` (589-650) moves to `filter` (it is a picture op). Keep the `float4`/`colour` ops (20-261) as `colour`.

**`stage` (637)**: the compute side (`Group`, `Dispatch`, `Sampled`, 423-637) becomes `stage.compute`;
the eight attribute structs (30-128) are editor hints and move to a small `attributes` file.

### 2.2 Dead and duplicate

- **Delete:** `tween.slang` (185 lines, no user). If the GPU tween read is wanted later, `Core/Tweens` keeps the layout.
- **Delete unless the completion list is meant to teach them** (no stack or tour uses them): `ShadowMap`,
  `Unshadowed`, `BothShadows`, `fogged`, `glowing`, `sunFrom`, `dither`, `bayer`, `deband`, `Spiral`, `Square`,
  `Diamond`, `Conical`, `Focal`. Say which in `shader-gaps.md`.
- **Particle moves** (`attracted`, `carried`, `flowed`, `limited`, `steered`, `flowAt`): no lab calls them. Use them in
  `Lab/particles` or delete.
- **Duplicate constants:** `bvh.NONE` and `scene.NONE` are both `0xFFFFFFFFu` (`bvh.slang:32`, `scene.slang:804`).
  `bvh.STACK`, `sort.DIGITS`, `sort.SCAN` are internal and should be private.
- **Same name, two modules** (checked: all namespaced, so no clash): `wrap` (math vs particles), `pulse`
  (math vs looks), `plasma` (colour vs looks), `contrast`/`contrasted` (colour float4 vs math float),
  `curl` (noise vs mesh), `tile` (light vs pattern). The real overlap is `stage.filtered(image, at, size)` and
  `stage.sampled(image, at, size)`: the second is the first outside a `[Pixels]` pass. One name would do (3.4).
- **`public` that should be hidden:** `stage.slang` exports `canvasOf`, `restCanvasOf`, `pixelAt`, `vertexClock`,
  `varyings`, `overlayTriangles`, `overlayUvLines`, `xanaduHandle`, `xanaduSampled`: compiler hooks. Mark them `/// @hidden`.

### 2.3 Naming and the tense rule

The tense rule (imperative mutates, past participle returns) holds almost everywhere: a script over all
`public` functions found no `[mutating]` function named `-ed`. Exceptions:

| Name | Where | Problem | Proposed |
|---|---|---|---|
| `and`, `minus`, with `meltedAnd`, `meltedMinus` | `shape.slang` extensions | imperative name returns a new shape | `joined` / `cutBy`. They read as operators, so decide once: write the exception in `shader-style.md` or rename |
| `at`, `leaf` | `stage.slang`, `bvh.slang` | the same name is a mutator and a returning function in one file | rename the mutator |
| `saturateBy`, `shiftHue` | `colour.slang` | mutators with no returning twin | `saturate` / `saturated`, `shifted` |
| `probeClip`, `probeKey`, `probeClock` | `anim`, `probe` | prefix naming | leave: generated hooks |
| `shader-style.md` | | has XS001-XS009 only; the tense rule is not written there | add it as a style rule |

---

## 3. Gaps

### 3.1 Helpers stacks write by hand that belong in the library

| Hand-written | Where | Proposed home |
|---|---|---|
| `uint2 parts() { return pool.counts(); }` | 15 stacks, 22 lines | default in `[MeshDraw]` when `copies:` names a pool (1.4) |
| `void restart(uint i) { pool.clear(); }` | `culled_meshes:68`, `lod_meshes:48` | block pass `Meshes.restart` (the language allows it: a block pass takes the block first) |
| `void bounds(uint i) { pool.bound(i); }` | `culled_meshes:88`, `lod_meshes:68` | block pass `Meshes.bounds`, `[Pass(64, over: most)]` |
| `claim` passes | `culled_meshes:71`, `lod_meshes:52` | stays user (asks `pagesFor` per object). The old `seen`/gather passes are already gone with `pool.sees` and `task:` |
| `slot(k)` grid layout of items | `meshes`, `tour_mesh*` (4), `planet`, `ocean` (six copies, different constants) | `layout.grid(k, columns, size)` beside `Placement3` |
| `remake(uint i)` plus `kept`/`live` shade pair | 4 `Learn/tour_mesh*` stacks | one shared tour include |
| `float lived() = saturate(age / max(life, 1e-4))` | `Lab/fountain/look.slang:17`, `Lab/particles/look.slang:37` | `particles.lived(age, life)` |
| rim/Fresnel `pow(1 - saturate(-dot(n, view)), k)` | `raymarch_tiled:140`, `bvh_march:510`, `ocean:77` | `lights.rim(n, view, power)` |
| Lambert `saturate(dot(n, sun))` | `raymarch_tiled:139`, `bvh_march:372,508`, `cached/terrain:79` | `Lighting.diffuse(n)` |
| 3D turn matrix `turnOf(float3)` | `Lab/klein_swarm/bottles.slang:28` | `space.rotation3(angles)` beside `rotate3`; `math` has `rotationMatrix` (2D) only |
| `rayOf(canvas)` camera | `Lab/cached/terrain.slang:23` | `Camera.ray` exists (`march`) and 4 stacks use it; give `Camera` a pitch |
| one-time `ready(uint i) { made[0] = 1; }` | `Lab/swarm`, `Lab/klein_swarm` | `Stored<uint>`, or a `first` frame value |
| `bear` (pool births) | `Lab/fountain/pool.slang:92` | `Pool.bear`; blocked (3.2) |
| `rnd(seed, salt)` wrapper | `Lab/particles/build.slang:195` | `random(uint3)` exists; call it |
| chess `hashOf`, `play`, `choose` | `Lab/chess` | stays: a finished curiosity (`host.md` §6) |

No stack hand-rolls a pcg hash or a 2D rotation any more. Hashes (`random`, `pcg3`) and 2D `rotate` are covered.

Passes that predate `Commands`: the 12 `[Pass(1, over: 1)]` one-thread passes (`bear`, `plan`, `finish`, `play`,
`choose`, `record`, `place`, `bin`, `ready` x2, `restart` x2) are mostly deciders. Only `flood_rounds` and
`picked_passes` use `Commands`. Candidates to move: `Lab/raymarch_tiled/bin`, `Lab/copies/place`.

### 3.2 Language gaps noted as "Not yet" and which module each blocks

| Gap | Source | Blocks in the library |
|---|---|---|
| A block's pass is called on one block, by its first parameter | `render-graph.md` "Still open" | `sort(keys, values)`, a scene that also uses a `Meshes` pool, `Field` plus `Events` in one pass |
| A library `[Schedule]` cannot call block passes | `render-graph.md` "Still open" | `bvh.build` and `sort` stay raw-list schedules; `Meshes.rebuild()` (`restart`, `bounds`) cannot be one call |
| Block passes cannot be generic | `render-graph.md` "Still open" | `Pool<T>`, `Events<T>`, `Gathered<T>` cannot ship their passes; each stack writes them |
| Blocks cannot hold blocks (`BuildBlocks.cs:49` part grammar: `List`, `Stored`, `Counter`, `Slots`, `Gathered`, `uint`) | inferred | `Slots`/`Gathered` as plain blocks (1.4); `Scene` as a block (it keeps its own record buffers, `render-graph.md` "The shared scene") |
| A stored value cannot be lent to a library pass as itself | `render-graph.md` "Still open" | block passes taking a `Stored<T>` argument |
| Lists have no `[Clear]` or frame lifetime | `render-graph.md` "Still open" | scratch lists (`tiles`, scene's lit lists) live for ever and are zeroed by passes |
| Shared mid-frame writer not ordered; shared image never drawn into | `render-graph.md` "Still open" | cross-material effects beyond `probe_lanes` |
| `[View]` single-sampled, no `[Scale]` | `render-graph.md` "Still open" | a cheap reflection or minimap |
| Draws and `[Pass]`es filter by hand; float4 images only; packed images cannot be sampled | `render-graph.md` "Still open" | `filter` pictures on stack images; `dual_kawase` |
| Picked (generated) passes take no arguments and touch no image | `host.md` §6 B.10 | any library routine meant to run at a GPU-chosen size (`sort` of a GPU count) |
| `counts:` names a free function, not a block method | found here | the 22 `parts()` lines (1.4) |
| The game's post list is empty | `render-graph.md` "Still open" | `post_grade` and friends |

### 3.3 Conversions that need no language change

- `swarm`, `klein_swarm` (`made[0]`) and `raymarch_tiled` (`tiles[0]`) still use one-element lists: the
  `Stored<T>` conversion `render-graph.md` "Still open" lists as pending.
- `Lab/zz_knot_test` (the only `[Grid]` user, 19 lines) and `new_shader/shade.slang` (a scratch template that
  `Tools/Shaders/ShaderFiles.cs` names) are leftovers. Delete or move under `Learn`.

### 3.4 Library features not yet there

- A stack-level `[Mip]` chain: `dual_kawase` declares seven scaled images by hand.
- One image-read name: `filtered` / `sampled` (2.2).
- `Camera` pitch, `layout.grid`, `rim`, `diffuse`, `lived` (3.1).

---

## 4. `shader-gaps.md` staleness

| Row | Status | Move to Fixed as |
|---|---|---|
| "No 3D: distances, a camera ray, a field's normal, a march loop" (proposed `xanadu.space`) | **fixed**: `xanadu.march` (`Ray`, `Ball`, `Camera.ray`, `Hit`), `xanadu.mesh` (surfaces, `Camera`), `xanadu.scene` (solids, `shoot`), `xanadu.light`. No module is named `space`; the proposal text is dead | "3D from `march` / `mesh` / `scene` (2026-11-21 to 27)" |
| "Particles from the grid: no cell can fly off on its own" (proposed unshared quads) | **fixed**: `pool.list(CornerList, …)` builds any triangle list, `[MeshDraw]` with `task:` amplifies (`Lab/grass_field` grows blades from patches, `Lab/task_shader`), `[Draw(1, 1, copies:)]` instances quads | "`CornerList`, `[MeshDraw]` + `task:`" |
| "Mouse button state (`iMouse.z`)" | **still open**: `mouse` is a host uniform; no button state in `Library/` or `Slang/` | stays |

Other things to record:

- The file only holds gaps found by shadertoy ports (11-21). It has no row for the DSL itself since graphs,
  blocks and device passes arrived. Add a **language** kind: this audit's 3.2.
- Stale claims in other docs found while reading: `shader-style.md` XS008/XS009 and `stage.slang:138` talk about a
  `[Draws]` buffer; `mesh.slang:1257` comments `[Draw(64, 1, shade: look, copies: pool)]` for what is now a
  `[MeshDraw]`.

---

## 5. Proposed slices

Ordered by payoff over cost. Each is small and ends with a build plus one shot of a touched lab; run the Slang
suite only when the compiler changes.

| # | Slice | Changes | Files | Risk |
|---|---|---|---|---|
| 1 | **Pool draw boilerplate.** Optional `[MeshDraw]` sizes (default 128, 128) and a default `counts:` for a `copies:` pool | compiler defaults; delete 22 `parts()` lines | `Slang/BuildPasses.cs`, 15 stacks (`Lab/meshes`, `culled_meshes`, `flat_meshes`, `lod_meshes`, `scene_room`, the four `Learn/tour_mesh*`, `beat_tunnel`, `ocean`, `planet`, `fold_on_beat`) | low; `BlockTests` |
| 2 | **Optional tile and thread counts.** `[Pixels]`, `[Pixels(over: img)]`; `[Pass(over: n)]` defaults to 64 threads; `[Draw(shade:, copies:)]` defaults to `(1, 1)` | parser defaults; the long forms still parse | `BuildPasses.cs`; 25 `[Pixels]`, 62 `over:` passes, 11 `[Draw(1, 1, …)]` | low |
| 3 | **Prune dead.** Delete `tween.slang`, `Lab/zz_knot_test`, `new_shader`, `[Precise]`/`[Compact]` from the grammar, the `[Instance]` reader if no level uses it, the `[Draws]` text | | `Library/xanadu/tween.slang`, `Texels.cs`, `ShaderSourceUniforms.cs`, `Docs/shader-style.md`, `stage.slang` | low |
| 4 | **Block passes in `Meshes`.** Add `[Pass] restart`, `bounds`; stacks call `pool.restart()`, `pool.bounds()` | library only (the language allows it) | `mesh.slang`, `culled_meshes`, `lod_meshes` | low |
| 5 | **Split the three giants** with re-exports so no stack changes: `shape` (4 files), `mesh` (+ `space`, `bends`), `scene` (3) | move text; `xanadu.slang` re-exports | `Library/xanadu/{shape,mesh,scene}.slang`, `xanadu.slang`; module lists in `SlangModules.cs` and completion hints if they name files | medium: `march` imports `mesh` for `Camera`, doc line references |
| 6 | **Split `light`, `colour`, `stage`**: `light.shadows`, `colour.names` + `tonemap`, `stage.compute` | same | `light.slang`, `colour.slang`, `stage.slang` | low |
| 7 | **Persistence words.** Try `[History]` for `Lab/trails`; if it works delete `[Kept]`. `Counter` into `Stored<uint>`. Convert `swarm`, `klein_swarm`, `raymarch_tiled` one-element lists to `Stored` | | `BuildDeclarations.cs`, `ImageDeclarations.cs`, `Lab/trails`, `Lab/particles`, `Lab/copies`, 3 stacks | medium: `trails` must match by eye |
| 8 | **Tour kit** for the four `Learn/tour_mesh*`: `remake`, `slot`, `kept`/`live` once; `layout.grid` | | `Learn/tour_mesh*`, `planet`, `ocean`, `meshes` | low |
| 9 | **Library helpers** stacks hand-wrote: `particles.lived`, `lights.rim`, `Lighting.diffuse`, `space.rotation3`, `Camera` pitch | add; stacks call them | `particles`, `light`, `mesh`, `march`, 6 labs | low |
| 10 | **Merge `[Translucent]`/`[Opaque]`** into a depth default from `blend:` | `BuildPasses.cs` (`Opaque`/`Translucent` checks) | `Engine/canvas/draws.slang`, `bvh_march/sparks` | low |
| 11 | **Tense and naming**: `shiftHue`/`saturateBy`, shape joins; write the tense rule into `shader-style.md` | renames with `SlangRename` | `colour.slang`, `shape.slang`, tests | low |
| 12 | **Language: block passes on many blocks, from schedules, generic; blocks holding blocks.** Unblocks `Pool<T>` passes, `bvh` and `sort` as blocks, then `Slots`/`Gathered` as library blocks (delete `BundleKinds`) | compiler | `BuildBlocks.cs`, `StackBuild.cs`, `StackLibrary.cs`, `BuildBundle.cs` | high; the biggest simplification, last because it needs design first |
| 13 | **Prune unused vocabulary** once it is decided what the completion list is for: gradients, particle moves, `ShadowMap`, `dither` | delete | per 2.2 | low, a taste call: ask first |

Not proposed: merging `[Draw]` and `[MeshDraw]` (different pipelines; `Draw(1, 1)` quads are cheap instancing), and
removing `[Grid]` (presets and XS008/XS009 depend on it).
