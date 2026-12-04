# Render graph: one path for every shader

Every shader stack runs through the graph: the renderer runs graphs and nothing else. This is how it works now. For
the host, the device layer and the resident UI's
CPU side see `Docs/host.md` (§5.3, §6).

## Rules

1. **One path.** Every stack is lowered to a `GraphPlan` (`Slang/GraphPlan.cs`), and one runner
   (`Rendering/Passes/GraphRunner.cs`) runs every plan. The editor's GRAPH board draws the same plan, so what it shows
   is what runs.
2. **The pipeline is generic; contracts live in Slang.** The C# compiler knows resources, node kinds and bindings,
   never a library type (`Camera`, `Lighting`, `Surface`). A library contract that needs pipeline help gets a generic
   feature (a draw with several outputs, an image with a clear value), not a special case.
3. **The graph says what it reads and writes; the runner decides where it runs.** Placement, scope and lifetimes come
   from declarations and from what the compiled code is scanned to touch (`SpirvScan`).
4. **The trivial graph costs nothing.** Most stacks are one draw onto the frame. A shade-only stack is one `Shade` exit,
   planned once and kept on the effect (`CanvasEffect.Plan`): no walk, no extra pass, no extra resource.
5. **It holds at the game's scale**: thousands of items, hundreds of materials, in the game as in the Lab.

Shaders don't constrain the design: one is moved onto the graph wherever the graph does its job better.

## Stacks and files

A stack is the `.slang` files in its folder, named freely (`StackFile`), composed into one body
(`ShaderStack.Compose`). What a file does is the entries it declares (`StackRole`: `Graph`, `Deform`, `Shade`), each at
most once per stack; declarations may sit in any file. The shader tool lists the files (in its explorer) and shows the graph
on its GRAPH board.

- **With `void graph()`** (also accepted as `build()`): the stack is described by its graph alone. It draws only what
  the graph draws.
- **Without one:** `shade` (and maybe `deform`) is one draw of the item's quad onto the frame. That is the only sugar
  left; pools, updates and traces are written as passes and draws.

Any stack under `Assets/Shaders/` but the library can be named by a node and is compiled on first draw
(`CommonShaders.IsKnown`). `Lab/` is the experiments folder; the shader tool gives its cards a still
(`SlangShaders.IsLabOnly`).

## The canvas is a resource

`graph()` names the canvas through three built-in resources:

| Name | What | Who may touch it |
|---|---|---|
| `frame` | the job's target as drawn so far, at the item's place in tree order | draws called as `name(frame);` write it |
| `screen` | a copy of `frame` up to this item (`sampleScreen`) | anyone reads it; it costs a screen copy, shared per pass |
| `depth` | the canvas depth up to this item (`sampleDepth`) | anyone reads it |

An **exit** is a draw onto `frame`. It runs inside the job's render pass, in plan order with the item's other exits,
depth-tested in the item's slice of the canvas depth and blended as the material (or the draw's own `blend:`) says.

## Where nodes run: prelude, mid-frame, exit

SDL_GPU can't run compute or begin another render pass inside a render pass, so each plan is split (`NodePlace`):

- **Prelude:** everything that doesn't read `frame`, `screen` or `depth`: compute, draws into the graph's own images.
  Runs before the job's render pass.
- **Exit:** the draws onto `frame`, in tree order inside the pass.
- **Mid-frame:** a `[Pixels]` pass that reads the canvas so far (`sampleDepth`, `sampleScreen`), and every item node
  after it in the plan. The pass is ended, the screen copied first if one reads it, the nodes run, and the pass starts
  again. Allowed; the board marks it `breaks pass` in red as a cost. Over an item the size of the screen this is a
  full-screen post pass (`Lab/post`).

Prelude nodes are not batched across graphs: SDL_GPU binds a compute pass's read-write resources by slot when the pass
begins, and nodes of different items or graphs never share them. Caches and per-material passes cut prelude cost
instead.

## Scope: per material or per item

`GraphNode.Scope` follows the node's kind:

- **Per material:** `[Pass]` nodes run once a frame for the material, however many items show it, on the material's
  lists and images.
- **Per item:** `[Pixels]` passes, draws and exits run once per item showing the material, on that item's images.

So two items on one material each work their own box and share one set of lists (`Lab/scene_room`).

## Declarations

Declarations say what a thing is, not its GPU type (reader: `Slang/BuildDeclarations.cs`; library side:
`xanadu.store`). Lists are reached by pointer through the device layer (`Slang/ListReach.cs`): no stage binds them.

| Declaration | What |
|---|---|
| `[Size(n)] List<T> name;` | `n` elements of any struct, zeroed when made, kept from frame to frame |
| `List<T> name;` | a list the host sizes at run time (see Host lists) |
| `Stored<T> name;` | one `T`, zero when made, used by its plain name (`book.frame += 1`); a list of one underneath. A `Stored<uint>` counts from many threads (`InterlockedAdd(name, 1)`) and can be what `copies:` draws by |
| `[History(list)] List<T> name;` | the list's last frame: swapped with it once a frame before the first node, not cleared |
| `Image<T> name;` | a storage image, the item's box by default |
| a library block | `[Size(640, 360)] Field field;`, `[Size(n)] Slots free;` (free places), `[Size(n)] Gathered<T> alive;` (a list threads add to, with its count) (see Blocks) |

Atomics on uint lists are free functions: `add(list, at, by)`, `take`, `keepLarger`, `keepSmaller`. A `Stored<T>`'s uint
fields take `InterlockedAdd` and friends.

Attributes on lists and stored values: `[Cached]`, `[Host]`, `[Shared]`, `[Reported]`; `globallycoherent` before
`List`. On images: `[Kept]`, `[Cached]`, `[History(image)]` or `[Shared]`; `[Scale(s)]` or `[Size(w, h)]`;
`[Clear(value)]`; `[Precise]` or `[Compact]`. `[View] Image<float4> name;` takes nothing else.

### Image formats

The format follows what the image holds (`Slang/Texels.cs` is the one table):

| Holds | Default | `[Precise]` | `[Compact]` |
|---|---|---|---|
| `float` | r32f | r32f | r16f |
| `float2` | rg16f | rg32f | rg8 |
| `float4` | rgba16f | rgba32f | rgba8 |
| `uint`, `uint2`, `uint4` | r32ui, rg32ui, rgba32ui | | |
| `int`, `int2`, `int4` | r32i, rg32i, rgba32i | | |

### Image sizes and addressing

- **Default:** the item's box. `[Scale(s)]` is the box times `s`, rounded up (`0 < s <= 4`). `[Size(w, h)]` is fixed.
  `ImageSize` (`Slang/BuildImage.cs`) turns a declaration and a box into texels. A history takes its source's size.
- **Per-material images:** an image a `[Pass]` touches is the material's, one for every item, and so are its history
  or source (`CompiledBuild.MaterialImages`). It must be fixed-size, since a `[Pass]` has no box. Item nodes read it;
  an item node writing it writes for every item.
- **Addressing:** `group.pixel` is the texel in the item's images, from the box's top left; `i.pixel` and the
  canvas's coordinates stay on the target. `[Shared]` and `[View]` images are read at `i.pixel`.
- **Clears:** `[Clear(value)]` on the declaration; the runner clears at first use. There is no `clear()` in the
  schedule. Lists have no `[Clear]`.

### Lifetimes

`ImageLife`:

- **Frame** (default): item images come from a pool bucketed by format and size (`Rendering/Passes/ItemImages.cs`),
  box sizes rounded up to 64 px, cleared on taking, given back when the next frame begins; a bucket unused for 120
  frames is let go. Draws get a box-sized depth from the same pool.
- **`[Kept]`:** holds its texels across frames, cleared only when made. Held per item piece, or on the material's
  entity for a material image (`Rendering/Kept/HeldImages.cs`); made again for a new compile or a new rounded size.
  A `[Kept]` image takes no history.
- **`[History(source)]`:** what `source` held at the end of last frame. The two swap textures each frame and the source
  is cleared; nothing is copied. Format and clear come from the source (`Lab/trails`).
- **`[Cached]`:** held like `[Kept]`, filled only when stale (see Caches).

### Shared and view resources

- **`[Shared]`** makes a list or image the frame's: every graph declaring one of that name and format (image) or
  element type (list) gets the same, whatever its material.
  - Images are the screen's size (`[Scale]` scales the screen, `[Size]` is fixed), taken from the pool and cleared at
    first use in the frame (`ItemImages.FrameShared`). Any pass may touch one, a `[Pass]` too. A draw can't render into
    one (its depth is the box's) and `over:` a screen-sized one is refused; `present` reads one at the pixel. A later
    declaration with another size or clear gets its own texture and says so under PROBLEMS.
  - Lists are kept across frames, as big as the biggest declaration: a bigger one remakes it and moves the holders
    over (`SharedGeneration`). They outlive the materials that declared them.
  - Neither kind may be `[Kept]`, `[Cached]`, `[Host]` or a history.
  - **Writers before readers:** `SharedUse` (Slang) lists each graph's shared writes and reads from the scanned code;
    `SharedOrder` runs the frame's preludes level by level, a material one level past the writers it reads, tree order
    within a level and in a cycle. Exits run after every prelude, so they see every writer (`Lab/shared_look` with
    `--beside=Lab/shared_paint`).
- **`[View]`** is rgba8 (the canvas's format), the screen's size, read only. The game names it per material with
  `CanvasMaterial.SetView(name, root, transform)`: the subtree under `root`, placed by the tree above it, then by
  `transform`. A view nothing names is clear. `MaterialViews` collects a job per (material, name) into a held texture,
  views inside views first, each once a frame, before the other jobs; the viewing material's own items are left out
  (`Job.Viewer`). Its preludes run, the views draw, then everyone else's preludes, so any node may read a view
  (`Lab/view_mirror` with `--beside=Lab/view_scene`).

### Host lists

- `[Host] [Size(n)] List<T> name;` is filled by the host; past its size is cut off.
- A `List<T>` with no `[Size]` (`[Host]` before it or nothing) is sized at run time (`BuildBuffer.HostSized`). The host
  side is `CanvasMaterial.Lists` (`UI/Systems/Canvas/HostLists.cs`): `Set` (whole data from the start), `Write` (a
  range, kept on the GPU between frames) and `Size` (a length; the buffer grows ×2, keeping what it held).
- **Gotcha:** only `Size` grows a host-sized list. `Set` alone sends data that is cut to the current size.
- `GraphRunner.RunHosted` runs the compute of a material no item shows (the canvas, the timelines).

## Nodes

`NodeKind` is `Compute`, `Pixels`, `Draw` and `Shade`.

### Passes

- **`[Pass(threads, over: n)] void name(uint i, …)`** runs a thread for each `i` below `n`, `threads` a group (64 when
  left out, 1 to 1024). `[Pass(threads, groups: g)]` runs `g` whole groups, every thread. `n` and `g` are worked out on
  the CPU and may read uniforms.
- **`[Pixels] void name(ItemInput i, Canvas canvas)`** runs a thread a pixel of the item's box in 8 × 8 tiles
  (`[Pixels(w, h)]` for other tiles). `[Pixels(over: image)]` runs a thread a texel of that image instead: `group.pixel`
  is the texel, `i.pixel` where its centre falls on the box (`Lab/sizes`).
- **Arguments:** a call passes up to 16 numbers after `i` (`StackBuild.MaxArguments`), uints, floats or ints; a float
  goes as its bits.

### Draws

`[Draw(across, down, shade: fn, blend: mode, copies: n)] ItemVertex name(ItemVertex v)`, with the shade
`fn(ItemInput i)`. One cell when `across, down` are left out; up to 512 a side.

- **Targets:** `name(frame);` makes it an exit; `name(a, b, …);` draws into graph images, depth-tested against a
  box-sized draw depth. A draw starts its depth test afresh when it writes different images from the draw before
  (`ItemSet.DrawnInto`), so a shadow-map draw doesn't test against the camera's depth.
- **Outputs come from the shade's return type** (`Slang/DrawOutput.cs`): a `float4` or `colour` is one target,
  discarded where alpha is 0; a bare `float`, `float2` or `uint` is one image; a struct is one target per field, in
  order. A field `float name : SV_Depth` writes the pixel's depth (pixels into the screen) into the slice rather than a
  target. Onto the frame a draw writes one colour and maybe a depth.
- **Packing past four:** SDL_GPU has four colour targets. A draw may return up to 16 outputs; `DrawLayout` keeps four or
  fewer a target each and past four packs narrow outputs of one kind into shared targets, first fit. `ImagePacking`
  turns the images one shared target holds into one texture (`a+b+c+d` on the board), read through a struct per member
  (`name[pixel]`). It refuses where packing would change what the graph does: different sizes or lifetimes, a history
  on either side, a member passed on whole, another draw writing part of a pack.
- **Draw targets are box-sized:** naming a scaled, fixed or `[Shared]` image as a target is a compile error.
- **Reads:** a draw reads graph images by name, as passes do (read-only storage textures; `group.pixel` is the texel
  under the pixel). It can't read an image it draws into, and writes none.
- **Blend:** `blend:` is `mix`, `add`, `sub`, `mul` or `premultiplied`: an exit's overrides the material's, an image
  draw's blends instead of overwriting. With `premultiplied` one draw holds normal and additive pixels:
  `float4(rgb * a, a * (1 - glow))`.
- **Copies:** `copies: n` draws the grid `n` times, `copy` its number in both stages. `n` is a number, constant or
  value, or a count the GPU writes (a uint list's first element, a `Gathered`, or a block's `[Copies]` part), drawn
  indirectly from per-material args, so it never comes back to the CPU (`Lab/copies`). A mesh draw with `task:` takes
  only a number: the task drops the rest.
- **What the shade gets:** `i.depth` (the pixel's depth, pixels into the screen; 0 outside draws), `i.world` /
  `i.normal` (from `ItemVertex`, a draw's own varyings), `i.rest` (the item's quad at rest, whatever uv the triangles
  carry), `frontFacing`.
- **Marks:** `[CoversBox]` hands the draw the item's whole box as its quad, so a turned item's images show whole.
  `[Opaque]` writes depth, no blend, never discards, so early depth stays on. A draw with a `blend:` tests depth and never
  writes it (glows add over each other instead of cutting holes); one without writes it. `[Opaque]` takes no `blend:`. `[OrderDepth]` keeps the deform's `depth` as its exact z in the slice (the canvas uses it).

### Mesh draws

`[MeshDraw(corners, triangles, shade: fn, blend:, counts: fn | pool, task: fn, copies:)] MeshPart name(MeshPart m)`
goes through the device layer's mesh shaders (`Docs/host.md` §6). Default 128 corners and triangles a workgroup (a
pool page), up to 256. `counts:` gives a workgroup's own corners and triangles (`counts: pool` reads a pool page's).
`task: fn` (`uint fn()`) adds a task stage: copies are weighed 32 to a task workgroup and each launches that many mesh
workgroups, told apart by `launch` (0 drops the copy). `[OneSided]` drops triangles facing away. A corner placed
with `m.seen(world, normal, eye)` (an `Eye`: a first-person camera, `xanadu.space`) goes to the GPU in clip space
with w its distance ahead: triangles are cut at the near plane rather than folding behind the eye, and world point,
normal and uv blend in perspective (`Games/arena`, a deferred shooter). Labs:
`Lab/mesh_shader`, `Lab/task_shader`, `Lab/culled_meshes`, `Lab/lod_meshes`, `Lab/grass_field`.

### `present`

`present(colour[, depth])` is sugar for a library draw (`Slang/PresentDraws.cs`, run first when compiling): each
distinct call becomes a generated `[CoversBox] [Draw]` onto the frame (`present_shown_depth(frame);`). It stretches
what it shows over the box: colour filtered, depth read nearest; a box-sized image reads texel for pixel.

### Reading images between texels

- `filtered(image, at, size)` (xanadu.stage): a bilinear read of a storage image by hand.
- `sampled(image, at, size)`: in a `[Pixels]` pass it goes through the GPU's filter (each float4 image gets a sampler
  companion; `CompiledPass.Sampled`); anywhere else it is `filtered`. `sampled(glow)` hands out a `Sampled` a helper can
  take (`image.at(texel, size)`), so a chain of steps shares its taps (`Lab/dual_kawase`). A pass can't read an image
  through `sampled` and touch it as an image too. float4 images only; a packed image can't be sampled.

## Schedules

`graph()` is calls, lets, `for` loops and `if`s over constants and uniforms, walked on the CPU; each call is a node, so
a node sees everything the nodes before it wrote. At most 1,024 passes a frame (`StackBuild.MaxCalls`).

- **Flattening:** lowering notes whether the walk read any value (`GraphPlan.ReadsValues`). A schedule that read none
  is lowered once per compile and kept (`LoweredGraph`); one that reads values is lowered every frame.
- **Problems:** a schedule its values make impossible keeps the reason on the plan (`GraphPlan.Problem`), shown by the
  shader tool under PROBLEMS (`CanvasRenderer.GraphProblem`). Nothing is logged per frame.
- **Library passes and schedules:** a library `[Pass]` is called by module name, lent the stack's lists and blocks; a
  library `[Schedule]` is a body of pass calls spread into the caller's schedule, each pass its own node on the board
  (`xanadu.sort`, `xanadu.bvh`). The library owns no list. A schedule takes numbers, lists, blocks and `pass` parameters,
  the caller's own `[Pass]`es run where it names them: `[Schedule] void rebuild(Meshes pool, pass claim, pass make)`,
  called `pool.rebuild(claim, make)` or `mesh.rebuild(pool, claim, make)`. A lent pass sizes itself from the stack's
  names, as it would in `graph()`.
- **Passes the GPU picks:** a `[Size(n)] Commands next;` block written by a pass (`next.set(k, pass, groups)`,
  `next.use(count)`) and run with `next.run(a, b, …);` (up to 8 passes) executes as device-generated commands: the GPU
  picks which pass and how big. The picked passes take no arguments, touch no image and read the same values. Loops on
  the GPU are a fixed number of rounds, each deciding the next (`Lab/picked_passes`, `Lab/flood_rounds`,
  `Slang/BuildPicked.cs`).

## Caches

A node fills caches when every image it touches is `[Cached]`, every list it writes is `[Cached]`, and every list it
reads is `[Cached]` or `[Host]` (`GraphNode.Fills`). It runs only when the cache is stale: just made (new compile, new
rounded size, new item) or the material's stamp moved (its values and textures `Version`, and its host lists' version).
A node reading a cache but writing anything else runs every frame: cache the surfaces, keep the lighting live
(`Lab/cached`). A fill that reads `time` freezes at the frame it filled. The stamp is the whole material's, so a value
no fill reads still refills it.

## Blocks

A **block** is a library struct marked `[Block(sizes…)]` that owns its lists, its passes and its functions, used by
declaring it (`Slang/BuildBlocks.cs`). Its parts are `uint` sizes, then `[Size(n)] List<T>`, `[History(list)] List<T>`,
`Stored<T>` and other blocks, sized from its own: `Slots(n) places;`, `[Copies] Gathered<uint>(n) alive;`.

```slang
[Size(640, 360)] Field field;           // a stack declares one at its top level
field.deposit(uv, 1);                   // its methods, from any pass or draw
void graph() { …; field.spread(fade, amount); }   // its pass, run on this declaration
```

- A declaration lays the parts out as lists named by their path (`sparks_items`, `sparks_places_given`) with a property
  by its name that builds the struct, inner blocks first. A block
  reaches the stack through a read-only property, so blocks write with methods, not subscript setters.
- A library pass takes blocks among its parameters, from any module: `[Pass(over: w * h)] void spread(uint i, Field f,
  float fade, float amount)`. It is called on its first block, `field.spread(fade, amount)` (found in whichever module
  ships it), or by its module, `field.spread(wind, fade, amount)`: one pass for each set of blocks lent. `over:` reads
  any block argument's sizes as `w.n`, the first one's bare too (`n`). The board calls it `wind.spread`.
- A generic pass takes its type from the declarations it is lent (`Gathered<Hit> hits;`); the generated entry hands
  them over and Slang infers `T`. Only library passes are generic.
- Generic over one type: `Gathered<Hit>`.
- `[Shared]` on a declaration makes every list of the block the frame's, as a `[Shared]` list is: the world's store is
  one (see The world).
- `[Cached]` on a declaration caches every list of the block, all the way down; a block holding a history anywhere
  changes every frame and refuses it.
- `[Copies]` on one part is what `copies: name` draws by; on an inner block, that block's own `[Copies]` part.
- Shipped: `Field` (`xanadu.field`), `Slots`, `Gathered<T>` and `Commands` (`xanadu.store`), `World`
  (`xanadu.world`), `Meshes` (`xanadu.mesh`).
- Blocks own storage and passes behind a receiver, which is what the world replaces for things that live and die
  (`Docs/gpu-ecs-plan.md` §7.1): `Slots` and `Gathered` stay as the world's own parts and a stack's draw lists.

## The world

One GPU world holds every entity of the running program, whichever stack made it (`xanadu.world`,
`Slang/BuildWorld.cs`; plan and progress in `Docs/gpu-ecs-plan.md`). Entities live on the GPU and never come back to the
CPU. A stack adds components, tags and systems to it, never a store of its own:

```slang
[Component] struct Particle { float2 position; float2 velocity; float age; float life; };
[Tag] struct Fountain {};

[System(Sim, over: MOST)]                 // a system over threads: births
void bear(uint i) { Entity e = world.spawn(); world.set(e, Particle(…)); world.tag<Fountain>(e); }

[System(Sim)] [With(Fountain)]            // a system over entities: each live one holding all it names
void step(Entity e, inout Particle p) { …; if (p.age > p.life) world.despawn(e); }
```

- **The store** is a `[Shared] [Size(65536)] World world;` the build declares in every stack that uses it: each place's
  generation (odd while it lives), its free places (`Slots`), and the spawns and despawns waiting for the group's end.
  Shared lists live across frames and materials, so every stack sees the same world.
- **Entities** are a place and a generation (`Entity`); a handle to a dead one reads as dead after its place is born
  again. `world.alive(e)`, `has<T>`, `get<T>`, `set`, `remove<T>`, `tagged<T>`, `tag<T>`, `untag<T>`.
- **Components and tags** are `[Shared]` columns named by their stack (`world_Lab_fountain_Particle`) with a stamp
  column beside each: the generation it was set for, so a death drops every component at once. The build makes `T :
  IComponent` (or `ITag`) so the library's generic calls reach them.
- **Systems** run in **groups**, in order: the library's `Init`, `Input`, `Sim`, `Geometry`, `Material`, `Screen`,
  `Overlay` (`[Group]` structs in xanadu.world). A stack's own group says where it goes, `[Group(after: Sim)]` (at
  the end of Sim's gap) or `[Group(before: Geometry)]`, or goes last saying neither (`Slang/WorldGroups.cs`). A system
  names its group, `Sim` when it doesn't. Each group ends in the world's flush: spawns go live, despawns die, and the
  live places and every query are listed again. Within a group a writer of a component runs before its readers; two
  writers with nothing ordering them, or a loop, is an error. `graph()` never calls a group.
- **Groups are the frame's, not a stack's.** The build puts a stack's groups at the head of its `graph()`, each ending
  in `world.flush`, `world.flushed`, `world.gathered` and its query refill; `GraphGroup` carries each one's gap (the
  library group it follows). The host (`Rendering/Passes/WorldFrame.cs`) runs every stack's groups before any
  stack's own nodes: each library group once, with every stack's systems for it in prelude order, then one flush, then
  every stack's query refill; a stack's own group in its gap. A stack whose nodes don't start as the build put them
  runs alone, in its own order.
- **A schedule system**, `[System(Collide)] void grow() { code(); sort.radix(…); }`, is calls run in its group, in
  its place among the group's systems (bvh_sparks builds its tree this way).
- **Queries** (`Slang/BuildQueries.cs`): `[With(T)] [Without(T)] Query<A, B> name;` becomes a `Gathered<Entity>` list of
  the entities holding what it asks for. A draw runs over it with `copies: name`.
- A system over entities is a pass over its own query (`over:` its list, sized on the GPU): the entities holding every
  component it takes and the tags it asks for, as the last group's end listed them. Systems asking the same share one
  list, and one asking what a declared query asks (at the world's size) runs over that. So a tag given or a component
  taken mid-group counts from the next group, as spawns and despawns do. A system over threads (`over:` or `groups:`
  after its group) is a plain pass placed in the group.
- **A group's end** is the world's flush, run once for every stack: `world.flush` (over every place: spawns go live,
  despawns die), `world.flushed` (one thread) and `world.gathered` (over every place: the live ones listed). Then each
  stack with queries lists them again from the live list, `queriesCleared` and `queriesGathered`. A stack with queries
  and no groups fills them first thing in `graph()`.
- A stack with `[Rows]` (the canvas) keeps its own systems (below) this phase.
- **Not yet:** freeing a closed stack's entities; a group anchored on another stack's group; groups merged across
  the views' preludes and everyone else's (the host runs those apart); refilling only the queries a group could change.

## Systems over rows

A stack with `[Rows]` (the canvas) runs systems over its own rows, not the world's entities: its lists are rows of
components, and it writes passes as ECS systems (`Slang/BuildSystems.cs`, lowered to plain
passes before anything else reads them):

```slang
[System(downwards)]
void place([Parent] World above, Local local, LaidBox box, Clips clipping, out World world) { … }
```

- A component is a type whose one list is its column; parameters are `in` (default), `out` or `inout`, and the graph
  orders systems by those reads and writes.
- `Row row` is the row; `[With(T)]` / `[Without(T)]` filter on tag columns.
- `[System(downwards)]` with `[Parent] T above` runs a tree level at a time from the top; `[System(upwards)]` from the
  deepest level up.
- `Children children` is walked with `foreach (Row child in children)`; `child.Get<T>()`, `child.Set<T>(v)`,
  `child.Has<T>()` (`Slang/RowSugar.cs`).
- A walk is one dispatch: one workgroup loops the levels, a group barrier between them. A generated one first touches
  its columns' rows with every thread, so the levels' reads hit the cache.
- `parents` (`[System(upwards, parents)]`) runs only the rows with children, a thread a row.
- The rows are declared once with `[Rows(over:, levels:, parent:, depth:, …)] bool rowAt(uint index, out Row row)`.

## Each

`[Each] void move(inout Spark s)` and `[Draw(each: sparks, …)] ItemVertex speck(Spark s, ItemVertex v)` are passes and
draws written for one thing of a list (`Slang/BuildEach.cs`, run after `BuildSystems`, before `present`).
The list is a `[Size(n)] List<T>`; things that are born and die are the world's
entities instead (The world).

- A pass becomes `[Pass(over: n)]` reading the thing, calling the body and writing back an `inout` / `out`; a draw
  becomes `copies: n` handing the body `list[copy]`. Nothing is added at run time.
- **Mesh draws** (`Slang/BuildMeshEach.cs`, after `BuildEach`): `[MeshDraw(each: grid(8, 6), count: starsIn, shade:
  look)] mesh.Star<6> star(Cell c, uint nth)` becomes `[MeshDraw(13, 12, …, task: star_count, copies: 8 * 6)]
  MeshPart star(MeshPart m)`. A shape (`IMeshShape` in xanadu.mesh: `mesh.Star<N>`, `Polygon<N>`, `Ring<N>`, `Quad`,
  or the stack's own) gives the sizes from its `CORNERS` and `TRIANGLES`, and `m.shaped(s)` takes the thread's corner
  and triangle. `each: grid(w, h)` hands a `Cell` (laid over `boxSize`, set in both stages); `each: list` the thing. `count: f` is the task stage; `uint nth` is `launch`.
- Next: `where:` filters (a gather, then an indirect draw) and `Cells<T>` / `Around<T>` grid neighbours.

## Probes and reports

- **`[Reported]`** on a list or stored value: the host reads it back a few frames late without waiting on the GPU, into
  `CanvasMaterial.Reports` (`Rendering/Passes/GraphReports.cs`: a ring of 4 download slots a material, growing for
  host-sized lists). Reports are read at the start of the next render from the newest finished frame
  (`FinishedFrames`), so an answer is about two frames behind.
- **Probe nodes** (`Slang/ProbeNodes.cs`): a body declaring `uniform float4 xanaduProbe;` gets a generated pass per draw
  that runs the draw's own vertex function at sampled times into the shared list `xanaduProbes`. Lowered like
  `present`, so it shows on the board and orders through `[Shared]`. The motion, colour and recorded probes are off
  (`ProbeNodes.Motion`); the clip probe runs. Details: `Docs/gpu-clips.md`.

## The mesh pool

`Meshes` (xanadu.mesh) is pages of `mesh.PAGE` (128) corners and 128 triangles, one object each: `MeshVertex`
(position, normal, uv in the object's space) and `Meshlet` (object, counts, a bounding ball and normal cone).

- `[Cached] [Size(PAGES)] Meshes pool;` for a mesh built once; without `[Cached]` it is rebuilt every frame.
- **Generators are passes** the stack writes: `pool.grid(surface, page, cells)` builds any `ISurface` as a grid;
  `pool.list(triangles, …)` any `ITriangles` (`CornerList`, `IndexedList`), `mesh.LISTED` (42) triangles a page.
- **Pages are taken as needed:** `pool.restart()` (the block's pass: every page back), then `pool.take(n)`,
  `pool.place(object, first)`, `pool.taken(i, each)`; `copies: pool` draws the pages taken (the `book` part is
  `[Copies]`). `pool.bounds()`, the block's other pass, works out the bounds of every page taken (`pool.bound(n)` one).
- **One mesh draw**, a page a workgroup, each corner placed once. Two front doors: `pool.pulled(m, placement, camera)`
  (3D, placed live by the draw, so a cached mesh still moves) and `pool.flat(m, offset, angle, scale)` (2D: pixels on
  the item, z the layer, unlit). `mesh.lit(i, camera, base)` lights a pixel.
- **Culling** is the task stage's: `pool.sees(n, placement, camera, halfView, oneSided)` per page. `halfView` is the
  author's, since nothing at material scope knows the item's box.

## Patterns: motifs laid by a symmetry group

`xanadu.tiling` builds patterns as real triangles, not as a fragment shader folding space (`Misc/patterns`).

- **`[Cached] [Size(pages)] Motif motif;`** holds one copy's triangles, 42 a page. The stack's own pass, a thread a
  piece, lays them: `motif.fill(path, piece)` (any simple outline, ear-clipped), `motif.stroke(path, width, piece,
  closed)` (mitred), `motif.strip(from, to, width, cutFrom, cutTo, piece)` (a band cut along two lines, so a strand
  meets its mirrored or turned copy without a seam), `motif.triangle`. A `Piece` is its part (what the shade colours
  by), its layer (higher over lower) and its detail (each triangle cut detail², so warps bend it smoothly). Paths are
  `IPath`: xanadu.lines' `Outline`, `paths.Polygon`, `Star`, `Rect`, `Arc`, `Along<C>` (any curve), `Joined<A, B>`.
  `motif.rebuild(make)` empties it, runs the pass and works out a bounding ball a page and one for the whole motif.
- **`Symmetry.of(group, order, ratio, angle)`**: the 17 wallpaper groups (International Tables general positions in
  lattice fractions, so one table serves every lattice), the 7 friezes and the cyclic and dihedral rosettes.
  `symmetry.P6M` and friends name them; `s.move(k)` (on a `Symmetry s`) is a move as an `Affine` (mirrors and glides included).
  `roomiest()` finds the point of a cell farthest from its own copies, and how big a motif fits there.
- **`[Size(65535)] Tiles tiles;`**: the copies of this frame. `tiles.lay(place)` empties it and runs the stack's
  `[Pass(over: 64 * 64 * 12)]` pass calling `tiles.place(i, symmetry, motif, domain, arrangement)`: a thread a (cell,
  move), every page whose ball reaches the domain gathered as an `Instance` (its affine, cell, move, page). An
  `IArrangement` drops copies or changes their move (`tiling.Picked`: one move a cell, Truchet tiles).
- **One mesh draw:** `[MeshDraw(126, 42, shade: look, counts: sizes, copies: tiles)]` with `motif.placed(m,
  tiles[copy], warp, framing)`, a workgroup a copy, launched indirectly by the GPU's count. Each corner goes through its
  copy's move, then a `Warp` (`warps.FLAT`, `POLAR`, `SPIRAL`, the complex exponential, or `WAVE`) and the `Framing`.
  `warp.domain(framing, halfView)` is the part of the plane the view needs (a polar or spiral warp wraps x, so each
  copy is kept once). The shade reads `tiling.part(i)`, `tiling.across(i)`, `tiling.mirrored(i)`, `tiling.edge(i)`
  and `tiles[copy]`.

## The shared scene

The drawing model: SDFs, meshes and anything else are makers. A maker can be the whole graph (its own quad, camera and
light) or join a scene, where every maker writes one shared `depth` (r32f) and `ids` (r32ui) and lighting runs once a
pixel whoever made it (`xanadu.light`).

- **SDFs:** xanadu.scene keeps its authoring (solids, `melt` / `cut`, `moved` / `turned`): a `[Pass]` records the
  scene once a frame into the stack's own `parts` and `objects` lists, and `scene.shoot` writes depth and ids.
- **Ids:** the maker in the top two bits, then which of its things: `makers.sdf(object)`, `makers.mesh(copy, triangle)`.
- **One resolve, in the light pass:** `Visibility.at(...)` reads a `Seen`; the maker rebuilds the surface
  (`scene.surface(...)`, `seen.onMesh(...)`), and `Lighting.deferred(...)` lights it.
- **Shadows from every maker:** `IShadows` says which light it is asked about. `ShadowMap` is one view from a light;
  `LampShadow` the six cube faces round a lamp tiled 3 × 2 in one image; `ScreenOcclusion` is screen-space AO;
  `both(a, b)` casts two together; `ShadowMask` holds soft shadows and AO at half size, read back depth-aware. SDFs cast
  through the march, not into maps.
- **Coarse to fine:** `scene.coneDepth` marches one cone per 8 × 8 block into a 1/8 image, and `scene.shoot` starts each
  pixel's march there.
- `xanadu.shape` (2D SDFs in a shade) and `xanadu.march` (one field marched in a shade) are the alone case.
  `Room(size)` (xanadu.scene) is the inside of a block, floor at y = 0. `Lab/scene_room` uses all of it.

## The post list

`CanvasRenderer.AddPost(material)` / `RemovePost` keep a full-screen rect per post material, drawn after everything
else in the main job, in the order added (`CanvasCollect.Last`). It is an ordinary item, so a post stack is any stack:
a shade reading `sampleScreen` costs one screen copy. The shader tool's `--post=<stack>` uses it (`Lab/post_grade`);
`--beside=<stack>` and `--under=<stack>` draw a second stack after or before the open one over the same quad.

## The GRAPH board

The shader tool's GRAPH view (`HostCore/Tools/ShaderEditing/StackGraphView.cs`) draws `StackGraph.Of`, the same plan the
renderer runs: laid out top to bottom as data flows, boxes coloured by kind with a key, resources with their size and
life (`r32f · box`, `0.5× box`, kept / cached / last frame / shared / one value), arrows from the scanned access, and a
frame round each world group's systems (`StackGraphGroups`). Its
wires are themselves a stack drawn under the board (`Lab/graph_board`, fed by `GraphUnderlay`).

## Limits

| What | Limit |
|---|---|
| Lists a stack | 64 (`ListReach.MaxLists`) |
| A list's bytes | 256 MB |
| Passes a frame, from one schedule | 1,024 |
| Numbers a call passes | 16 |
| Draw outputs | 16, four targets before packing |
| Threads a pass group / pixel tile | 1 to 1024 |
| Draw grid | 512 cells a side |
| Mesh draw workgroup | 256 corners and triangles |
| Passes in one `Commands.run` | 8 |

The device layer is required: the host stops at start-up without it or without buffer addresses (`Docs/host.md` §6).

## The resident UI on the graph

All plain UI drawing is one engine stack, `Assets/Shaders/Engine/canvas/`, owned and run by the renderer
(`Rendering/Passes/CanvasStack.cs`) through `GraphRunner.RunHosted`, and shown on the board like any stack. Its graph
(`graph.slang`): `layOutFast`, or `prepLarge`, `layOutLarge` and `hitLarge` (layout, place, pointer and hits; see
"Layout on the GPU"), then `resolve`, `expand` and the exits `prepass(frame)` and `ordered(frame)`.

- **Host lists** (`lists.slang`, `rows.slang`, `layout.slang`): the primitive `pool` (every recording's primitives in
  its own space, ranges sent when they change), `instances` (the CPU's placements), `slots`, the trees' `entries`,
  `runSlots`, `pieces` and `trees` (`TreeMount`), the theme table `paints`, and one column per mirrored component.
  `placed` and `opaque` are lists the passes fill.
- **Trees in one store:** `ResidentTrees` gives every tree ranges of the shared lists (a bump store; when more than half
  is waste every tree takes a fresh range). One `resolve` covers every tree's entries.
- **The draws are exits:** `prepass` (`[Opaque] [OrderDepth]`, the job's opaque rects, drawn first) and `ordered`
  (`[OrderDepth]` with `blend: mix`, a run of placed primitives), both `[Draw]`s whose deform places a copy's corners from
  `placed` / `opaque`. A run is a `StepKind.Canvas` step: a range of copies (`firstCopy`) and eight texture slots plus
  the glyph pages' layer array, which the shade's own samplers take (`ImageDraws.OwnSamplers`). `ImageDraws.Hosted`
  draws a hosted material over the whole target with no item quad.

## UI layout and hits on the GPU

The CPU's UI keeps its logic and state; the GPU owns geometry: where everything is, and what the pointer is over. GPU
work is ECS systems over component columns, one list per component, rather than one fat record.

- **Components are columns** (`rows.slang`, a type per component). Host side: `ResidentColumn<T>` (values per row and
  the rows changed, sent as runs), grouped in `ResidentRows`; every tree is a range of rows.
- **The mirror:** every column has one owner. CPU-owned columns are what the UI authors: a mirrored component is one
  declaration (`IMirrored<TComponent, TValue>` in `UI/Systems/Rendering/UiMirrored.cs`), and `UiMirror` scans its chunks
  every frame against what it last sent (layout and tweens write through `ref`, which raises no event), putting a row
  back to rest when the component is removed. Mirrored: `Position`, `Rectangle`, `Laid` (as `drawnBoxes`),
  `UiRotation`, `UiPose`, `UiTweens`, `Opacity`, `UiContainer` (clip and shape), `UiFlex`, `UiAnchor`, `Dropdown`,
  `ScrollOffset`; tags (`TakesInput`, hidden, `LayoutIgnore`) go up on tag events. Names: `ResidentColumns`.
- **GPU-owned columns** are what systems compute: `compose` makes each row's local place and fade, `place` carries them
  down the tree, layout writes boxes and places.
- The host keeps each row's depth and the tree's shape by level (`Rendering/ResidentLevels.cs`).
- **Foreign rows** (materials, particles) are placed on the CPU from the read-back layout (`ForeignPlace`) and show
  nothing until it arrives.

### Layout on the GPU

`layout.slang` holds what both paths share (reading a row, fitting, placing in a stack or grid, settling a world). The
host keeps every parent's children as one range (`childOrder`), the parents per level with their container packed
beside them (`levelParents`, `levelStarts`), and for each child the parent entry and level it hangs under
(`childEntries`; `Rendering/Kept/LevelParents.cs`). Everything worked out from those happens on the GPU. `graph.slang`
picks the path:

- **Fast** (`layout_fast.slang`; up to 512 rows, 255 parents, 30 levels, no grids): one workgroup, everything in
  groupshared memory, **a thread a child**. Load every row at once (`readRow`), then each parent tags its row's flags
  with its entry so a child finds its own without searching; fit by tree contraction (`fit.slang`: a few rounds however deep the
  tree); then each child measures what its parent's size can't change (its room along the stack and its grow), and a
  segmented wave scan over each parent's children gives the room and grow before it and each parent's sums. Placing is
  then one step a child, top down a level per barrier: `before = start + room before + each * grow before`. A parent
  whose shares aren't linear in its size (a grow cap, or lists beside growing children) is walked by a warp instead
  (`walkParent`); a frame without one takes a level loop with no walk in it. Each child keeps its laid box, place and world in registers and writes them, its `pointerIns` and its
  hit at the end.
- **Large** (more, or grids): `prepLarge` (all SMs) reads rows and packs flags, `layOutLarge` walks the levels a thread
  a parent, `hitLarge` (all SMs) tests the pointer.
  The layout itself is the library's (`ui.layout`: `prepRows`, `layOutRows`, over a `LayoutRows` of lists), so any
  stack can run it over rows of its own: `Lab/ui_wall` runs it over a 64k-row, 30-deep tree it makes on the GPU.
  Up to 1,024 rows `layOutLarge` walks every level from one group, a barrier a level (`layOutRows`). Above that the
  levels go over the whole GPU instead, a dispatch a level (`fitLarge`, `topLarge`, `arrangeLarge` over `fitLevel`,
  `placeTops`, `arrangeLevel`), a warp a parent across every SM. A dispatch costs about 11k cycles, so the spread loses
  on small trees and wins on big ones (locked clocks, k cycles for the layout):

  | Tree | One group | Whole GPU |
  |---|---|---|
  | Shader tool, 576 rows, 14 levels | 143 | 287 |
  | Wall, 1,000 rows, 31 levels | 871 | 695 |
  | Wall, 4,000 rows | 2,462 | 742 |
  | Wall, 16,000 rows | 8,320 | 830 |
  | Wall, 64,000 rows | 10,403 | 1,237 |

  The 64k wall runs at about 233 fps (4.3 ms a frame, 1.8 ms of it GPU) spread, against 155 fps (6.4 ms, 5.9 GPU) in
  one group.

**What decides a walk's cost** (xanadu.cycles laps, `XANADU_GPU_TIMES` and `XANADU_GPU_STATS`, RTX 4060 laptop,
2026-12). A level waits on the one before it, so the chain of waits is the pass, not the width:

- **A dispatch costs about 7.5k cycles** before it does anything, and one more dispatch after the layout (even an
  indirect one sized to nothing) cost the canvas about 20k, so the fast path decides everything inside its one pass.
- **Each barrier-separated phase costs 500 to 650 cycles** of dependent groupshared reads and maths. Taking barriers
  out saved nothing; making the chain shorter does.
- **The load is bytes and latency.** A list's first read costs about 760 cycles (its address from the constant buffer,
  then the data), later ones 100 to 280; a load that misses the cache about 475. So every input is read at once up
  front, and each child issues its own reads before the fit so they land while it runs.
- **A barrier waits for the thread's outstanding writes** to global memory (about 1k cycles a barrier when they are
  there), so nothing is written out between the load and the end.
- **Loads behind a branch serialise** through buffer pointers: the driver won't hoist them, so read unconditionally and
  select.
- **Wave reductions are dear** (`WaveActiveSum`/`Max`, about 700 cycles a fit level); a shuffle scan
  (`WaveReadLaneAt`) is cheaper.
- **The driver holds the fast path to 64 registers** and spills past them, into the groupshared memory left over and
  then local memory (`XANADU_GPU_STATS=1` shows both). The walk's code is what tips it over: without it the pass
  doesn't spill and runs 15 to 20% faster. Moving each child's place or pose into groupshared didn't stop the spill;
  a level loop without the walk for the frames that need none won back about 1k.

Layout in k cycles a frame (mean pass time, `XANADU_GPU_TIMES=1`):

| Scene | Before (2026-12-02) | Now |
|---|---|---|
| Song select | 25.2 | 21.0 |
| Shader tool | 42.2 | 35.2 |
| Editor | 32.8 | 27.5 |
| Showcase | 36.6 | 31.3 |

Earlier still, the first fast path had taken song select from about 140k to 30k. Most of what's left is base cost: the
dispatch, and a chain of phases each waiting on the last.

- **Asked and laid are two things.** `Rectangle` and `Position` are what the UI asks for, layout's inputs, never
  overwritten. `Laid` (box and place in its parent) is where layout put it. `compose`, `place`, `resolve` and the hit
  test read `laidBoxes` and `laidPositions`.
- **Every box comes back:** `laidBoxes` and `laidPositions` are `[Reported]` host-sized lists. `ResidentTrees` hands each
  tree its range as laid out in the frame its hit row was tested (`ResidentLaid`), only when its range didn't move
  since, and `UiResidentSync` writes them onto each entity's `Laid` after the mirror scan.
- **CPU readers read `Laid`** (`UiLayout.Box`, `UiTransform`, draw systems, slider, scroll, dropdown, focus, value
  field, tree overlay, editor and animator panels). They are two or three frames behind a change; only pointer geometry
  and popups placed by their opener notice.
- **Wrapped text** asks for its height at its laid width (`TextWrapSystem`).
- **`LayoutDirty`** means changed since the GPU last laid it out: cleared once a layout from that frame or later is back,
  so `UiLayout.Settled` says a box is current.
- **Headless tests** have no GPU, so `Laid` stays what the UI asked for.

### Drawings against their box

A recording keeps the box it was drawn against (`drawnBoxes`, from `Laid`), and its row shows in its laid box. `resolve`
hands each instance both; `expand` moves and stretches every primitive by the difference
(`UI/Systems/Canvas/CanvasAnchor.cs`), so a resize redraws nothing that frame:

- **Auto:** each edge (a triangle: each corner) follows the third of the box it was drawn in, so a fill or border
  spanning the box stretches with its padding kept and something small moves whole. Glyphs, halos and turned boxes move
  whole by their centre.
- **Pinned:** `IRectCanvas.Anchor(item, point)` moves the draws after it with one point of the box, unstretched. Text
  pins to the side it is aligned to (wrapped text to the top).

A box that changed size is drawn again by the CPU next frame; until then the GPU stretches the old drawing.

### Hits

- `findHits` (a system over rows that take input and aren't hidden: the pointer taken back into the row's space through
  its place in the tree, cut by clipping ancestors, the topmost by rank) and `nameHits` write `hits`, `[Reported]`, a
  row per tree (`MostTrees` 64), stamped with the frame tested.
- Each store has a pointer entity (`UiPointer`, `Position`). The sync points its `PointerTarget` link at what the GPU
  named, with `PointerTested` saying which position the answer is about. A row handed out again after the tested frame
  names nothing (`HostResidentTree.HeldSince`).
- `InputSystem` doesn't hit-test: it queues button edges, delivers a press only once the answer is about where it went
  down (marked as `PointerDown`), and hovers on the latest answer. Raw-pointer readers take their press from
  `PointerDown` (`DeliveredPress`), so they agree with `Pressed`.
- Headless tests stand in for the GPU with `GpuAnswer.Over(store, at, entity)` (`UI/Tests/Support/GpuAnswer.cs`).

### Hover and press on the GPU

`resolve` latches, per tree, the row the pointer is over and the row it pressed (`pointings`, two halves turn about),
straight from the frame's hit test, so a button hovers and flashes the frame it happens. A tree's `press` count (the
UI's `PointerPresses`) says when a press is new. Rows that light are those whose `takesInput` is 2: buttons and things
with tooltips. The CPU sends no hover state; it still times a press made from the keyboard. Its own `Hovered` /
`Pressed` tags (logic, not looks) still come from the read-back hit.

### The pointer on the GPU

`pointAt` (`hits.slang`), a system over every row, writes `pointerIns` (`[Reported]` with the layout): the pointer as a
fraction of the row's laid box (through turns, scales and tweens), how that fraction moves per unit of pointer, whether
the row draws, and what its clipping ancestors leave. Every UI node carries `PointerIn` (made with `Laid`):
`Over(pointer)` and `At(pointer)`. The fraction is a straight line in the pointer, so `At` carries the GPU's answer to
where the pointer is now and a drag follows with no lag, off the box too. Nothing is over until the GPU first answers.

Controls use it rather than CPU geometry (slider, colour picker, value-field reset, colour drag, scroll target, tree
overlay pick, editor view bar and panels, shader tool tabs and problems, animator panels and rig-tree labels). Left on
the CPU is geometry inside a control's own drawing: the text editor's rows, board boxes, the HUD layout editor, the
animator's viewport and bones, labs and autopsy stages.

### Games made in the graph

The goal (2026-11-29): players get no C#, but can make a game (a card game, say) entirely in a stack, with properly
shaped text and buttons of their own. Our own UI does not have to move. Built, as the `ui` library and
`Games/cards`: input, shaped and wrapped words, text the GPU writes shaped for it (`[Typeset]`), and a design space
on the item (`[Screen]`); the host fills those lists (`Rendering/Passes/HostFills.cs`).

Not built: input focus (a stack hears every click and key), images for art, running stacks with state outside the
shader editor, bounds checks on players' list reads, sound and saving.

## Timelines on the GPU

Every custom-drawn control gets its own stack that draws it and answers the pointer. The timeline that three tools
share (the animator's, the level editor's, the shader tool's clips) is `Assets/Shaders/Engine/timeline`: one stack per
timeline (`UI/Systems/Timeline/TimelineStack.cs`, on the timeline's entity as `TimelineLayer`, made by
`TimelineFrameSystem`), run hosted.

- **Marks** (`marks.slang`): everything a timeline draws but text is data in time across and pixels down, one
  instanced quad each, shaded per kind: lines, hairlines, the playhead, keys (square, diamond, circle, rings), ease
  bands and step bands, bars (offset from a time, with a minimum width, edge grips), pixel rects, outlines, vertical
  gradients, polygons from a point list. A band's thickness is its curve's speed, sampled once a frame per preset or
  clip curve into `curves`. Zoom and pan are the `axis` uniform; nothing is placed on the CPU. Tools hand marks over
  through `TimelinePainter`, between the stack's `Begin` and `Send`.
- **Layering:** the stack's item sits under its owner's canvas item (z -1); the owner draws only text.
- **Pick** (`pick.slang`): the scene's items go up as `pickables` with the panel's parts. It finds the item a press
  takes among the fixed items and the lane's (groups by rank, markers nearest within reach and the last of a tie, spans
  and which end), the bands the pointer is in and the lane under it, and what a dragged box covers. Read back as
  `TimelineAnswer`, naming items as sent; `TimelinePicks` keeps the last eight sends to resolve answers.
- **Input** (`TimelineInputSystem`): a press begins once the answer about where it went down is back; a dragged box
  takes its selection from the newest answer and settles on the answer about the released box.

## Engine stacks on the graph

Every GPU path runs through `GraphRunner` + `ImageDraws` + `ComputeNodes`:

- **Canvas** (`Assets/Shaders/Engine/canvas/`, `Rendering/Passes/CanvasStack.cs`): resident UI layout, hit testing, expansion, opaque pre-pass and ordered draws.
- **Timelines** (`Assets/Shaders/Engine/timeline/`, `UI/Systems/Timeline/TimelineStack.cs`): timeline marks and picking.
- **Particles** (`Assets/Shaders/Engine/particles/`, `Rendering/CanvasParticles.cs`): per-field `[Host] [Size(8192)] List<Particle>`, `[Pass]` simulation + `Gathered<uint>` live compaction, and GPU-counted indirect `[Draw(..., copies: live)]` exits (`quad` and `mesh`). `ComputeArena`, `particles.slang`, `particle_mesh.slang`, `StepKind.Particles`, `StepKind.MeshParticles`, and `CanvasPipelines.ParticlePipeline` are deleted.
- **Screen mips** (`Assets/Shaders/Engine/screen_mips/`, `Rendering/Passes/ScreenMipStack.cs`): six `[Pixels]` passes downsampling `screenTexture` through the 13-tap Jimenez filter into pooled images, blitted into `FrameTargets.Screen` mip levels 1..6. `ScreenMips.cs` and `screen_mips.slang` are deleted.
- **Rigs** (`Assets/Shaders/Engine/rig/`, `Model/Animation/XifRigGpu.cs`): a material per `XifDrawer`, every rig it draws in
  a frame an instance. Its local pose is worked out here too (`sample.slang`, host side `XifRigPoses`): the drawer is
  handed a `RigPlay`, a pose program of steps, each a pose from the host, the rig at rest, none or the pose so far,
  with a clip sampled over it, then replacing, crossfading into or added onto the pose (`AnimatorRuntime` builds the
  game's from its clips, fade and layers; the animator's is the pose it edits, given whole). Clips' transform
  channels and keys stay on the GPU while the clip lives; what decides what draws (art, layer, visibility, opacity)
  is still sampled on the CPU (the game's `AnimatorRuntime` is `StatesOnly`: it samples nothing else, and a fade cut
  short freezes the steps that were showing; the animator's samples whole poses, which its editors read), and from
  those part states the host says per part where a blend takes one side
  (`RigPlayChoices`). `pose` (a thread an instance) then walks the skeleton into rig space, foreshortened by depth, and carries every part onto its bone.
  `rigDraw` draws each part's triangles, kept once in the art's own space, as copies; a part clipped to another
  (`XifClipMask`) keeps the pixels inside that part's triangles, curves included. A bent part (`RigMesh`) keeps its
  skin points at rest with their weights, and `skin.slang` bends each corner into the pose as `RigSkinDeform` does
  (dual-quaternion turns, squash by depth). A stored skin brings its weights; a grid's are worked out here
  (`weigh.slang`, a workgroup a grid, host side `XifRigCorners.Grid`): each point's distance from each bone through
  the grid's covered cells, relaxed in groupshared memory until it settles, then shared out over the bones within the
  blend width, into `skinShares`. It runs when the host's stamp for the grid is new (a new grid, or its rest, bones or
  blend moved; a rebuilt material's zeroed stamps count as new too) and stops at once otherwise. `skinShares` is
  `[Reported]`, so an editor's outline of a bent part bends on the CPU with the GPU's weights. The
  drawer hands its parts over in layer order as spans and draws them as ranges (`IRectCanvas.DrawGraph`), so they
  interleave with whatever else the item draws. Every part of a rig is drawn here; the CPU only samples clips' part
  states, walks the rest pose (bent parts' rest points and the key their weights hold for) and works out where bent
  parts were drawn when an editor asks. A shaded part (its node
  names a common shader) is posed here as well: `shade.slang`'s `placeShaded` (a thread a triangle) writes its
  triangles, onto the item with their texture spots and rest frames, into `xanaduPlacedCorners`, and its shader's copy
  graph draws them (`IRectCanvas.DrawPlaced`), a bridged one's texture spots across the box its bridge made this
  frame (`bridgeBoxes`). Its bone's angle and depth and the rig's facing (`xif_bone_angle`,
  `xif_depth`, `xif_facing`) go to its shader from the GPU too (`xanaduPlacedWords`); the host sets only `xif_time`. A bridged part (`RigBridge`: torso quad, limb tube,
  pinned shape) is built each frame by `bridge.slang` (a thread a part, host side `XifRigBridges`): its cage laid out
  from the bones and triangulated as `ArtMesh` does (hull by ear clipping, a curve triangle per bent segment) into
  room the host hands out, the slots it doesn't need left empty. A part may clip to a bridged one (`maskBridged`: the
  mask's triangles are then this frame's, in rig space).
  Chains swing here too (`chain.slang`, host side `XifRigChains`): each simulation's chain points live in
  `chainState` from frame to frame, a chain run each frame carries its settings, the fixed steps its clock spent
  (`RigChainSimulation` is only that clock and the chains' shapes) and whether to settle from rest; `swing` (a thread a
  chain) anchors, steps and blends it, and lays a sheet's rows. Pieces and sheets place their art from those points, and
  the animator's guide lines through a chain are spans of the same draw. A shaded chain or cloth is placed as a
  shaded part is (a piece's texture spots shifted across by its segment, a cloth's across its art's box), its
  anchor bone's angle from the GPU (the span's `bone`).
  Cloth is the same shape (`cloth.slang`, host side `XifRigCloths`): `RigClothShape` builds a cloth's rest points,
  links and triangles once per shape, coloured so no two of a colour share a point; pins, tethers and leg capsules
  come each frame; `flutter` (a workgroup a cloth, its points shared out over the threads) steps it: links and
  triangles a colour at a time, then each row's edges against the legs with side memory in `clothSides`, then
  tethers, a barrier between.
  `clothState` is `[Reported]`, so the simulation keeps the drawn points a few frames late for picking; the animator's
  grid overlay is spans of the draw.
- **Graph ranges** (`IRectCanvas.DrawGraph`, `CopyDraw` with no mesh): a run of a graph material draws copies `first`
  to `first + count` of its exits at that point of the item's draws, placed by the item (the draw's quad is the item's
  transform). The material's passes still run once a frame.
- **Placed corners** (`IRectCanvas.DrawPlaced`, `CopyDraw.Placed`): a run of a common shader draws triangles another
  graph placed this frame in the `[Shared]` `xanaduPlacedCorners` (`SlangCopies.PlacedCorners` corners for every
  graph, handed out by the placer), through that shader's copy graph as one copy placed by the item, with the run's
  values. A placed draw may name values that come from the GPU (`PlacedValue`: a name and a word of the shared
  `xanaduPlacedWords` the placer wrote): the copy graph loads the run's values, then sets those words over them
  (`xanaduCopyPatches`, through a generated `xanaduSetWord`). It may also be clipped to triangles the placer wrote
  to `xanaduPlacedMasks` in the item's space, curves included, tested per pixel as `rigLook` clips (the rig's
  `placeMasks` writes a clipped shaded part's mask there). The placer writes these lists, so `SharedOrder` runs its
  passes first. Curve triangles go as copies go: the
  bulging ones dropped, the cut-in ones drawn whole.
- **Gridded deforms** (`Slang/DeformGrid.cs`): `[Grid(c, r)]` on a shade-only `deform` lowers to a 1-node `[Draw(c, r, shade: shade)]` exit on the graph. `GridCutter.cs`, `grid_cut.slang`, `Rendering/Compute/`, and `Step.Grid` are deleted.
- **Copy draws** (`Slang/SlangCopies.cs`, `Rendering/Passes/CopyGraphSteps.cs`): shade-only stacks lower to a 1-draw `[Draw(..., copies: xanaduTotalCopies)]` graph reading `[Host]` lists (`xanaduCopies`, `xanaduCopyValues`, `xanaduCorners`). `CopyDraws.cs`, `CopiesPipelines.cs`, `CopySteps.cs`, `CopiedMeshes.cs`, and `StepKind.Copies` are deleted.
- **Unified exits** (`Rendering/Passes/ImageDraws.cs`, `Rendering/CanvasEffect.cs`): `ImageDraws` is the single graphics path (handling both `[Draw]` and item-mesh exits via `CanvasEffect.ExitPipeline`). `ExitDraws.cs`, `canvas.slang`, `CanvasPipelines.Pipeline`, and `NodeKind.Shade` are deleted.
- **Internal primitives kept as-is:** `Rendering/Shaders/dispatch_args.slang` (`GraphResources.PrepareDispatch`), `HostCore/HostSplash.cs` (startup clear), and `Rendering/Passes/ItemImages.cs` / `Rendering/Gpu/FrameTargets.cs`.

## Still open

- A `Stored<T>` can't be lent to a library pass as itself. `Lab/swarm`, `Lab/klein_swarm` (`made[0]`) and
  `Lab/raymarch_tiled` (`tiles[0]`) still use one-element lists.
- Lists have no `[Clear]` or frame lifetime.
- A mid-frame `[Shared]` writer isn't ordered against other materials' preludes; a shared image is never drawn into.
- `[View]` draws single-sampled at the screen's size, no `[Scale]`.
- `[Pass]`es filter images by hand; `sampled` can't read a packed image.
- The cache stamp is the whole material's (narrowing it needs per-pass uniform use from reflection).
- The game puts nothing on the post list; a post item is always the window's size.
- A host-sized list never shrinks.
- A canvas run binds as any graph draw does, a CPU cost per run (`Docs/host.md` §6, "Resident UI, left over").
- Timelines: labels are still shaped and placed on the CPU, colours resolved on the CPU, and a press waits on both the
  UI's hit and the timeline's answer.
- Parked: other stacks writing the canvas's records to draw UI.
