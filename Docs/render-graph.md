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

A stack is the `.xs` files in its folder, named freely (`StackFile`), composed into one body
(`ShaderStack.Compose`). They are XSlang (`Docs/xslang/grammar.md` has every construct and what it lowers to;
`Docs/xslang/README.md` why). Plain Slang modules live only in the library (`Assets/Shaders/Library`). The shader tool
lists the files (in its explorer) and shows the plan on its GRAPH board.

- **With systems or declarations** (`system`, `image`, `list`, `present(…);`, …): the stack is what its systems do,
  ordered by what they read and write. It draws only what its draws merge into the frame and what it presents.
- **With only `shade`** (and maybe `deform`): one draw of the item's quad onto the frame, the stage contract's short
  form.

Any stack under `Assets/Shaders/` but the library can be named by a node and is compiled on first draw
(`CommonShaders.IsKnown`).

## The canvas is a resource

A stack names the canvas through three built-in resources:

| Name | What | Who may touch it |
|---|---|---|
| `frame` | the job's target as drawn so far, at the item's place in tree order | draws that `merge … into frame` write it |
| `screen` | a copy of `frame` up to this item (`sampleScreen`) | anyone reads it; it costs a screen copy, shared per pass |
| `depth` | the canvas depth up to this item (`sampleDepth`) | anyone reads it |

An **exit** is a draw onto `frame`. It runs inside the job's render pass, in plan order with the item's other exits,
depth-tested in the item's slice of the canvas depth and blended as the material (or the draw's own blend) says.

## Where nodes run: prelude, mid-frame, exit

SDL_GPU can't run compute or begin another render pass inside a render pass, so each plan is split (`NodePlace`):

- **Prelude:** everything that doesn't read `frame`, `screen` or `depth`: compute, draws into the graph's own images.
  Runs before the job's render pass.
- **Exit:** the draws onto `frame`, in tree order inside the pass.
- **Mid-frame:** a pixel system that reads the canvas so far (`sampleDepth`, `sampleScreen`), and every item node
  after it in the plan. The pass is ended, the screen copied first if one reads it, the nodes run, and the pass starts
  again. Allowed; the board marks it `breaks pass` in red as a cost. Over an item the size of the screen this is a
  full-screen post pass.

Prelude nodes are not batched across graphs: SDL_GPU binds a compute pass's read-write resources by slot when the pass
begins, and nodes of different items or graphs never share them. Caches and per-material passes cut prelude cost
instead.

## Scope: per material or per item

`GraphNode.Scope` follows the node's kind:

- **Per material:** systems over numbers (`once`, `each i < n`) run once a frame for the material, however many items show it, on the material's
  lists and images.
- **Per item:** pixel systems, draws and exits run once per item showing the material, on that item's images.

So two items on one material each work their own box and share one set of lists.

## Declarations

Declarations say what a thing is, not its GPU type: `list`, `image`, `resource`, `inbox`, `outbox`, `block`,
`texture`, with attributes for how it is kept and sized (grammar.md §2 has the table; reader `XSlang/Parser.cs`,
lowering `Slang/XsBuild.cs`). Lists are reached by pointer through the device layer (`Slang/ListReach.cs`): no stage
binds them.

- A **list** is `n` rows of any struct, zeroed when made, kept from frame to frame; `list T name[];` is sized by the
  host each frame (see Host lists). A **resource** is one row, used by its plain name (`book.frame += 1`); a uint one
  counts from many threads (`InterlockedAdd(name, 1)`).
- An **image** is a storage image, the item's box by default.
- A **block** is library storage with its own lists and passes (see Blocks).
- **Inboxes** are rows the host hands in, **outboxes** rows the host reads back (see Probes and reports).

Atomics on uint lists are free functions: `add(list, at, by)`, `take`, `keepLarger`, `keepSmaller`. A resource's uint
fields take `InterlockedAdd` and friends.

Attributes on lists and resources: `[Cached]`, `[Host]`, `[Shared]`, `[History(list)]`; `globallycoherent` before
`list`. On images: `[Kept]`, `[Cached]`, `[History(image)]` or `[Shared]`; `[Scale(s)]` or a fixed size
(`image T name[w, h];`); `[Clear(value)]`; `[Precise]` or `[Compact]`. `[View]` takes nothing else.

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

- **Default:** the item's box. `[Scale(s)]` is the box times `s`, rounded up (`0 < s <= 4`). `image T name[w, h];` is fixed.
  `ImageSize` (`Slang/BuildImage.cs`) turns a declaration and a box into texels. A history takes its source's size.
- **Per-material images:** an image a system over numbers touches is the material's, one for every item, and so are
  its history or source (`CompiledBuild.MaterialImages`). It must be fixed-size, since such a system has no box. Item nodes read it;
  an item node writing it writes for every item.
- **Addressing:** `group.pixel` is the texel in the item's images, from the box's top left; `i.pixel` and the
  canvas's coordinates stay on the target. `[Shared]` and `[View]` images are read at `i.pixel`.
- **Clears:** `[Clear(value)]` on the declaration; the runner clears at first use. Lists have no `[Clear]`.

### Lifetimes

`ImageLife`:

- **Frame** (default): item images come from a pool bucketed by format and size (`Rendering/Passes/ItemImages.cs`),
  box sizes rounded up to 64 px, cleared on taking, given back when the next frame begins; a bucket unused for 120
  frames is let go. Draws get a box-sized depth from the same pool.
- **`[Kept]`:** holds its texels across frames, cleared only when made. Held per item piece, or on the material's
  entity for a material image (`Rendering/Kept/HeldImages.cs`); made again for a new compile or a new rounded size.
  A `[Kept]` image takes no history.
- **`[History(source)]`:** what `source` held at the end of last frame. The two swap textures each frame and the source
  is cleared; nothing is copied. Format and clear come from the source.
- **`[Cached]`:** held like `[Kept]`, filled only when stale (see Caches).

### Shared and view resources

- **`[Shared]`** makes a list or image the frame's: every graph declaring one of that name and format (image) or
  element type (list) gets the same, whatever its material.
  - Images are the screen's size (`[Scale]` scales the screen, `[Size]` is fixed), taken from the pool and cleared at
    first use in the frame (`ItemImages.FrameShared`). Any system may touch one. A draw can't merge into
    one (its depth is the box's); a pixel system over one writes the screen's pixel under the box's; `present` reads one at the pixel. A later
    declaration with another size or clear gets its own texture and says so under PROBLEMS.
  - Lists are kept across frames, as big as the biggest declaration: a bigger one remakes it and moves the holders
    over (`SharedGeneration`). They outlive the materials that declared them.
  - Neither kind may be `[Kept]`, `[Cached]`, `[Host]` or a history.
  - **Writers before readers:** `SharedUse` (Slang) lists each graph's shared writes and reads from the scanned code;
    `SharedOrder` runs the frame's preludes level by level, a material one level past the writers it reads, tree order
    within a level and in a cycle. Exits run after every prelude, so they see every writer.
- **`[View]`** is rgba8 (the canvas's format), the screen's size, read only. The game names it per material with
  `CanvasMaterial.SetView(name, root, transform)`: the subtree under `root`, placed by the tree above it, then by
  `transform`. A view nothing names is clear. `MaterialViews` collects a job per (material, name) into a held texture,
  views inside views first, each once a frame, before the other jobs; the viewing material's own items are left out
  (`Job.Viewer`). Its preludes run, the views draw, then everyone else's preludes, so any node may read a view
 .

### Host lists

- An `inbox T name[n];` (or `[Host] list T name[n];`, which the systems write too) is filled by the host; past its
  size is cut off.
- Without a size (`inbox T name;`, `[Host] list T name[];`) it is sized at run time (`BuildBuffer.HostSized`). The host
  side is `CanvasMaterial.Lists` (`UI/Systems/Canvas/HostLists.cs`): `Set` (whole data from the start), `Write` (a
  range, kept on the GPU between frames) and `Size` (a length; the buffer grows ×2, keeping what it held).
- **Gotcha:** only `Size` grows a host-sized list. `Set` alone sends data that is cut to the current size.
- `GraphRunner.RunHosted` runs the compute of a material no item shows (the canvas, the timelines).

## Nodes

`NodeKind` is `Compute`, `Pixels`, `Draw` and `Shade`. Every system lowers to one node (grammar.md §3, §4): its
domain says which kind and how many threads or copies.

### Compute and pixels

- **`each i < n`** runs a thread for each `i` below `n` in groups of 64 (`in groups of k` for others, 1 to 1024);
  `each i in g groups of k` runs `g` whole groups, every thread, `g` a list's first row when the GPU counts them (an
  indirect dispatch). `once` is one thread. `n` and `g` are worked out on the CPU and may read uniforms.
- **`each row k (inout T t) in list`** is a thread a row of a list, the row read in and written back.
- **`each pixel px in image`** runs a thread a texel of the image, in 8 × 8 tiles: the box for a box-sized image,
  the image itself for a scaled or fixed one. `px.at` is the texel, `px.value` that texel to read or write; the stage
  library adds `px.canvas`, `px.uv`, `px.screenPixel` and the rest (grammar.md §3, the pixel row).
- **Rounds:** a system that `repeat`s passes its round `r` as a call argument; a call carries up to 16 numbers
  (`StackBuild.MaxArguments`), uints, floats or ints, a float as its bits.

### Draws

A system whose body holds a `raster` is a draw (grammar.md §4): `raster 4 corners of corner as strip` or
`raster grid(c, r) of corner` (up to 512 cells a side), then `each fragment ItemInput i { merge … into … ; }`.

- **Targets:** `merge c into frame` makes it an exit; `merge a into albedo; merge m into mask;` draws into the
  stack's images (the system `writes` them), depth-tested against a box-sized draw depth. A draw starts its depth test
  afresh when it writes different images from the draw before (`ItemSet.DrawnInto`), so a shadow-map draw doesn't
  test against the camera's depth. A draw merged into the frame runs after the presents.
- **Outputs** (`Slang/DrawOutput.cs`): a `float4` or `colour` merged is one target, discarded where alpha is 0; a
  bare `float`, `float2` or `uint` is one image. A depth merged into the frame (`present(shown, depth)`) writes the
  pixel's depth (pixels into the screen) into the slice. Onto the frame a draw writes one colour and maybe a depth.
- **Packing past four:** SDL_GPU has four colour targets. A draw may merge up to 16 outputs; `DrawLayout` keeps four or
  fewer a target each and past four packs narrow outputs of one kind into shared targets, first fit. `ImagePacking`
  turns the images one shared target holds into one texture (`a+b+c+d` on the board), read through a struct per member
  (`name[pixel]`). It refuses where packing would change what the stack does: different sizes or lifetimes, a history
  on either side, a member passed on whole, another draw writing part of a pack.
- **Draw targets are box-sized or the same size:** images merged into by one draw share a size (scaled or fixed
  ones too); different sizes are a compile error, and a `[Shared]` image can't be merged into.
- **Reads:** a draw reads the stack's images by name, as systems do (read-only storage textures; `group.pixel` is the
  texel under the pixel). It can't read an image it merges into.
- **Blend:** `merge … with blend mode`, `mix`, `add`, `sub`, `mul` or `premultiplied`: an exit's overrides the
  material's, an image draw's blends instead of overwriting. With `premultiplied` one draw holds normal and additive
  pixels: `float4(rgb * a, a * (1 - glow))`.
- **Copies:** the domain gives them: `each i < n`, `each row k … in list`, `each entity e … in query`, `each k given
  by host`; `copy` is the copy's number in both stages. A count the GPU writes (a list's first row, a `Gathered`, a
  block's `[Copies]` part) is drawn indirectly from per-material args, so it never comes back to the CPU.
- **What the fragment gets:** `i.depth` (the pixel's depth, pixels into the screen; 0 outside draws), `i.world` /
  `i.normal` (from `ItemVertex`, a draw's own varyings), `i.rest` (the item's quad at rest, whatever uv the triangles
  carry), `frontFacing`.
- **Marks:** `[Opaque]` writes depth, no blend, never discards, so early depth stays on. A draw with a blend tests
  depth and never writes it (glows add over each other instead of cutting holes); one without writes it. `[Opaque]`
  takes no blend. `[OrderDepth]` keeps the corner's `depth` as its exact z in the slice (the canvas uses it).

### Mesh draws

`each meshlet m (corners, triangles)` (or a shape type, `(mesh.Star<6>)`), `raster m`, then the fragment block
(grammar.md §4, `Slang/XsMeshDraws.cs`) goes through the device layer's mesh shaders (`Docs/host.md` §6). Default 128
corners and triangles a workgroup (a pool page), up to 256. `launch grid(w, h) cell c` launches a copy a cell,
`launch row t in list` one a row (indirect when a block counts its rows on the GPU); `count f(c)` adds a task stage:
copies are weighed 32 to a task workgroup and each launches that many mesh workgroups, told apart by `m.nth` (0 drops
the copy). `[OneSided]` drops triangles facing away. A corner placed with `m.seen(world, normal, eye)` (an `Eye`: a
first-person camera, `xanadu.space`) goes to the GPU in clip space with w its distance ahead: triangles are cut at the
near plane rather than folding behind the eye, and world point, normal and uv blend in perspective.

### `present`

`present(colour[, depth]);` at the top level is a library system (`xanadu.stage`) made into a draw
(`Slang/PresentDraws.cs`): each distinct call becomes a generated draw onto the frame covering the item's box. It
stretches what it shows over the box: colour filtered, depth read nearest; a box-sized image reads texel for pixel.
`present(x) when v;` presents only while `v` isn't 0.

### Reading images between texels

- `filtered(image, at, size)` (xanadu.stage): a bilinear read of a storage image by hand.
- `sampled(image, at, size)`: in a pixel system or a draw it goes through the GPU's filter (each float4 image gets a
  sampler companion; `CompiledPass.Sampled`); anywhere else it is `filtered`. `sampled(glow)` hands out a `Sampled` a
  helper can take (`image.at(texel, size)`), so a chain of steps shares its taps (`Misc/dual_kawase`). A system can't
  read an image through `sampled` and touch it as an image too. float4 images only; a packed image can't be sampled.

## Schedules

There is no schedule to write: the compiler orders the systems from their `reads` and `writes`, a writer before its
readers (grammar.md §3, "Order comes from data"; `Slang/XsOrder.cs`). `after` orders by hand; two writers with nothing
ordering them is an error. Then the plan is walked on the CPU; each step is a node, so a node sees everything the
nodes before it wrote. At most 1,024 passes a frame (`StackBuild.MaxCalls`).

- **Rounds and conditions:** `repeat r < n` runs a system n times in a row; `when v` runs it only while a value
  (uniforms and constants) isn't 0, asked each round on a repeated system.
- **Flattening:** lowering notes whether the walk read any value (`GraphPlan.ReadsValues`). A plan that read none
  is lowered once per compile and kept (`LoweredGraph`); one that reads values is lowered every frame.
- **Problems:** a plan its values make impossible keeps the reason (`GraphPlan.Problem`), shown by the shader tool
  under PROBLEMS (`CanvasRenderer.GraphProblem`). Nothing is logged per frame.
- **Library passes and schedules:** a block's library pass is used at the top level, `field.spread(fade, amount);`,
  lent the block and the numbers written. A library `[Schedule]` is a body of pass calls spread into the plan, each
  pass its own node on the board (`xanadu.sort`, `xanadu.bvh`), and may be lent a system of the stack:
  `motif.rebuild(make);` runs `make` where the schedule calls it. The library owns no list.
- **Systems the GPU picks:** a `block Commands next[1];` filled by a system (`next.set(k, pass, groups)`,
  `next.use(count)`) launches the systems marked `launched by next` as device-generated commands: the GPU picks which
  and how big. They take no `repeat` or `when`, touch no image and read the same values (`Slang/BuildPicked.cs`).

## Caches

A node fills caches when every image it touches is `[Cached]`, every list it writes is `[Cached]`, and every list it
reads is `[Cached]` or `[Host]` (`GraphNode.Fills`). It runs only when the cache is stale: just made (new compile, new
rounded size, new item) or the material's stamp moved (its values and textures `Version`, and its host lists' version).
A node reading a cache but writing anything else runs every frame: cache the surfaces, keep the lighting live.
A fill that reads `time` freezes at the frame it filled. The stamp is the whole material's, so a value
no fill reads still refills it.

## Blocks

A **block** is a library struct marked `[Block(sizes…)]` that owns its lists, its passes and its functions, used by
declaring it (`Slang/BuildBlocks.cs`). Its parts (library Slang, so in the library's own spelling) are `uint` sizes,
then lists, histories, single rows and other blocks, sized from its own.

```
block Field field[640, 360];            // a stack declares one at its top level
field.deposit(uv, 1);                   // its methods, from any system or draw
field.spread(fade, amount);             // its pass, used at the top level on this declaration
```

- A declaration lays the parts out as lists named by their path (`sparks_items`, `sparks_places_given`) with a property
  by its name that builds the struct, inner blocks first. A block
  reaches the stack through a read-only property, so blocks write with methods, not subscript setters.
- A library pass takes blocks among its parameters, from any module. It is used on its first block,
  `field.spread(fade, amount);` (found in whichever module ships it): one pass for each set of blocks lent, ordered
  like a system that writes the block (`field_spread` for an `after`). The board calls it `field.spread`.
- A generic pass takes its type from the declarations it is lent (`block Gathered<Hit> hits[n];`); the generated entry
  hands them over and Slang infers `T`. Only library passes are generic.
- `[Shared]` on a declaration makes every list of the block the frame's, as a `[Shared]` list is: the world's store is
  one (see The world).
- `[Cached]` on a declaration caches every list of the block, all the way down; a block holding a history anywhere
  changes every frame and refuses it.
- `[Copies]` on one part is what a draw over the block counts its copies by; on an inner block, that block's own
  `[Copies]` part.
- Shipped: `Field` (`xanadu.field`), `Slots`, `Gathered<T>` and `Commands` (`xanadu.store`), `World`
  (`xanadu.world`), `Meshes` (`xanadu.mesh`).
- Blocks own storage and passes behind a receiver, which is what the world replaces for things that live and die
  (`Docs/gpu-ecs-plan.md` §7.1): `Slots` and `Gathered` stay as the world's own parts and a stack's draw lists.

## The world

One GPU world holds every entity of the running program, whichever stack made it (`xanadu.world`,
`Slang/XsWorld.cs`; plan and progress in `Docs/gpu-ecs-plan.md`). Entities live on the GPU and never come back to the
CPU. A stack adds components, tags and systems to it, never a store of its own:

```
component Particle { float2 position; float2 velocity; float age; float life; };
tag Fountain;

system bear in Sim each i < births.due max MOST reads births   // a system over numbers: births
{ Entity e = spawn Fountain; add Particle(…) to e; }

system step in Sim each entity e (inout Particle p) with Fountain   // over each live entity holding all it names
{ …; if (p.age > p.life) despawn e; }
```

- **The store** is a `[Shared] block World world[65536];` the build declares in every stack that uses it: each place's
  generation (odd while it lives), its free places (`Slots`), and the spawns and despawns waiting for the group's end.
  Shared lists live across frames and materials, so every stack sees the same world.
- **Entities** are a place and a generation (`Entity`); a handle to a dead one reads as dead after its place is born
  again. `world.alive(e)`, `has<T>`, `get<T>`, `set`, `remove<T>`, `tagged<T>`, `tag<T>`, `untag<T>`.
- **Components and tags** are `[Shared]` columns named by their stack (`world_Lab_fountain_Particle`) with a stamp
  column beside each: the generation it was set for, so a death drops every component at once. The build makes `T :
  IComponent` (or `ITag`) so the library's generic calls reach them.
- **Systems** run in **groups**, in order: the library's `Init`, `Input`, `Sim`, `Geometry`, `Material`, `Screen`,
  `Overlay` (`[Group]` structs in xanadu.world). A world system names its group (`system move in Sim …`); one over
  entities must. Each group ends in the world's flush: spawns go live, despawns die, and the
  live places and every query are listed again. Within a group a writer of a component runs before its readers; two
  writers with nothing ordering them, or a loop, is an error. 
- **Groups are the frame's, not a stack's.** The build puts a stack's groups at the head of its plan, each ending
  in `world.flush`, `world.flushed`, `world.gathered` and its query refill; `GraphGroup` carries each one's gap (the
  library group it follows). The host (`Rendering/Passes/WorldFrame.cs`) runs every stack's groups before any
  stack's own nodes: each library group once, with every stack's systems for it in prelude order, then one flush, then
  every stack's query refill; a stack's own group in its gap. A stack whose nodes don't start as the build put them
  runs alone, in its own order.
- **Queries** (`Slang/BuildQueries.cs`): `query name = entity with A, B max n;` becomes a `Gathered<Entity>` list of
  the entities holding what it asks for. A draw runs over it with `each entity e (in A a) in name`.
- A system over entities is a pass over its own query (its list, sized on the GPU): the entities holding every
  component it takes and the tags it asks for, as the last group's end listed them. Systems asking the same share one
  list, and one asking what a declared query asks (at the world's size) runs over that. So a tag given or a component
  taken mid-group counts from the next group, as spawns and despawns do. A system over numbers (`each i < n` after its group) is
  a plain pass placed in the group.
- **A group's end** is the world's flush, run once for every stack: `world.flush` (over every place: spawns go live,
  despawns die), `world.flushed` (one thread) and `world.gathered` (over every place: the live ones listed). Then each
  stack with queries lists them again from the live list, `queriesCleared` and `queriesGathered`. A stack with queries
  and no groups fills them first thing in its plan.
- **Not yet:** a stack's own group (only the library's are named); freeing a closed stack's entities; groups merged across
  the views' preludes and everyone else's (the host runs those apart); refilling only the queries a group could change.

## Probes and reports

- **Outboxes** (`outbox T name[n];`, `outbox T name;` for one row): the host reads them back a few frames late without waiting on the GPU, into
  `CanvasMaterial.Reports` (`Rendering/Passes/GraphReports.cs`: a ring of 4 download slots a material, growing for
  host-sized lists). Reports are read at the start of the next render from the newest finished frame
  (`FinishedFrames`), so an answer is about two frames behind.
- **Probe nodes** (`Slang/ProbeNodes.cs`): a body declaring `uniform float4 xanaduProbe;` gets a generated system per draw
  that runs the draw's own corner function at sampled times into the shared outbox `xanaduProbes`. It shows on the
  board and orders through `[Shared]`. The motion, colour and recorded probes are off
  (`ProbeNodes.Motion`); the clip probe runs. Details: `Docs/gpu-clips.md`.

## The mesh pool

`Meshes` (xanadu.mesh) is pages of `mesh.PAGE` (128) corners and 128 triangles, one object each: `MeshVertex`
(position, normal, uv in the object's space) and `Meshlet` (object, counts, a bounding ball and normal cone).

- `[Cached] block Meshes pool[PAGES];` for a mesh built once; without `[Cached]` it is rebuilt every frame.
- **Generators are systems** the stack writes: `pool.grid(surface, page, cells)` builds any `ISurface` as a grid;
  `pool.list(triangles, …)` any `ITriangles` (`CornerList`, `IndexedList`), `mesh.LISTED` (42) triangles a page.
- **Pages are taken as needed:** `pool.restart()` (the block's pass: every page back), then `pool.take(n)`,
  `pool.place(object, first)`, `pool.taken(i, each)`; `launch row t in pool` draws the pages taken (the `book`
  part is `[Copies]`). `pool.bounds()`, the block's other pass, works out the bounds of every page taken (`pool.bound(n)` one).
- **One mesh draw**, a page a workgroup, each corner placed once. Two front doors: `pool.pulled(m, placement, camera)`
  (3D, placed live by the draw, so a cached mesh still moves) and `pool.flat(m, offset, angle, scale)` (2D: pixels on
  the item, z the layer, unlit). `mesh.lit(i, camera, base)` lights a pixel.
- **Culling** is the task stage's: `pool.sees(n, placement, camera, halfView, oneSided)` per page. `halfView` is the
  author's, since nothing at material scope knows the item's box.

## Patterns: motifs laid by a symmetry group

`xanadu.tiling` builds patterns as real triangles, not as a fragment shader folding space (`Misc/patterns`).

- **`[Cached] block Motif motif[pages];`** holds one copy's triangles, 42 a page. The stack's own system, a thread a
  piece, lays them: `motif.fill(path, piece)` (any simple outline, ear-clipped), `motif.stroke(path, width, piece,
  closed)` (mitred), `motif.strip(from, to, width, cutFrom, cutTo, piece)` (a band cut along two lines, so a strand
  meets its mirrored or turned copy without a seam), `motif.triangle`. A `Piece` is its part (what the shade colours
  by), its layer (higher over lower) and its detail (each triangle cut detail², so warps bend it smoothly). Paths are
  `IPath`: xanadu.lines' `Outline`, `paths.Polygon`, `Star`, `Rect`, `Arc`, `Along<C>` (any curve), `Joined<A, B>`.
  `motif.rebuild(make);` empties it, runs the system and works out a bounding ball a page and one for the whole motif.
- **`Symmetry.of(group, order, ratio, angle)`**: the 17 wallpaper groups (International Tables general positions in
  lattice fractions, so one table serves every lattice), the 7 friezes and the cyclic and dihedral rosettes.
  `symmetry.P6M` and friends name them; `s.move(k)` (on a `Symmetry s`) is a move as an `Affine` (mirrors and glides included).
  `roomiest()` finds the point of a cell farthest from its own copies, and how big a motif fits there.
- **`block Tiles tiles[65535];`**: the copies of this frame. `tiles.lay(place);` empties it and runs the stack's
  system (`each i < 64 * 64 * 12`) calling `tiles.place(i, symmetry, motif, domain, arrangement)`: a thread a (cell,
  move), every page whose ball reaches the domain gathered as an `Instance` (its affine, cell, move, page). An
  `IArrangement` drops copies or changes their move (`tiling.Picked`: one move a cell, Truchet tiles).
- **One mesh draw:** `launch row t in tiles each meshlet m (126 corners, 42 triangles)` with `motif.placed(m, t,
  warp, framing)`, a workgroup a copy, launched indirectly by the GPU's count. Each corner goes through its
  copy's move, then a `Warp` (`warps.FLAT`, `POLAR`, `SPIRAL`, the complex exponential, or `WAVE`) and the `Framing`.
  `warp.domain(framing, halfView)` is the part of the plane the view needs (a polar or spiral warp wraps x, so each
  copy is kept once). The shade reads `tiling.part(i)`, `tiling.across(i)`, `tiling.mirrored(i)`, `tiling.edge(i)`
  and the copy's row.

## The shared scene

The drawing model: SDFs, meshes and anything else are makers. A maker can be the whole graph (its own quad, camera and
light) or join a scene, where every maker writes one shared `depth` (r32f) and `ids` (r32ui) and lighting runs once a
pixel whoever made it (`xanadu.light`).

- **SDFs:** xanadu.scene keeps its authoring (solids, `melt` / `cut`, `moved` / `turned`): a system records the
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
  `Room(size)` (xanadu.scene) is the inside of a block, floor at y = 0.

## The post list

`CanvasRenderer.AddPost(material)` / `RemovePost` keep a full-screen rect per post material, drawn after everything
else in the main job, in the order added (`CanvasCollect.Last`). It is an ordinary item, so a post stack is any stack:
a shade reading `sampleScreen` costs one screen copy. The shader tool's `--post=<stack>` uses it;
`--beside=<stack>` and `--under=<stack>` draw a second stack after or before the open one over the same quad.

## The GRAPH board

The shader tool's GRAPH view (`HostCore/Tools/ShaderEditing/StackGraphView.cs`) draws `StackGraph.Of`, the same plan the
renderer runs: laid out top to bottom as data flows, boxes coloured by kind with a key, resources with their size and
life (`r32f · box`, `0.5× box`, kept / cached / last frame / shared / one value), arrows from the scanned access, and a
frame round each world group's systems (`StackGraphGroups`). Its
wires are themselves a stack drawn under the board (`Editor/graph_board`, fed by `GraphUnderlay`).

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
(`Rendering/Passes/CanvasStack.cs`) through `GraphRunner.RunHosted`, and shown on the board like any stack. Its systems
(`graph.xs` and beside it): `layOutFast`, or `prepLarge`, `layOutLarge` and `hitLarge` (layout, place, pointer and hits; see
"Layout on the GPU"), then `resolve`, `expand` and the draws `prepass` and `ordered`, merged into the frame.

- **Host lists** (`lists.xs`, `rows.xs`, `layout.xs`): the primitive `pool` (every recording's primitives in
  its own space, ranges sent when they change), `instances` (the CPU's placements), `slots`, the trees' `entries`,
  `runSlots`, `pieces` and `trees` (`TreeMount`), the theme table `paints`, and one column per mirrored component.
  `placed` and `opaque` are lists the systems fill.
- **Trees in one store:** `ResidentTrees` gives every tree ranges of the shared lists (a bump store; when more than half
  is waste every tree takes a fresh range). One `resolve` covers every tree's entries.
- **The draws are exits:** `prepass` (`[Opaque] [OrderDepth]`, the job's opaque rects, drawn first) and `ordered`
  (`[OrderDepth]` with `blend mix`, a run of placed primitives), both draws `each k given by host` whose corner
  function places a copy's corners from `placed` / `opaque`. A run is a `StepKind.Canvas` step: a range of copies (`firstCopy`) and eight texture slots plus
  the glyph pages' layer array, which the shade's own samplers take (`ImageDraws.OwnSamplers`). `ImageDraws.Hosted`
  draws a hosted material over the whole target with no item quad.

## UI layout and hits on the GPU

The CPU's UI keeps its logic and state; the GPU owns geometry: where everything is, and what the pointer is over. GPU
work is ECS systems over component columns, one list per component, rather than one fat record.

- **Components are columns** (`rows.xs`, a type per component). Host side: `ResidentColumn<T>` (values per row and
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

`layout.xs` holds what both paths share (reading a row, fitting, placing in a stack or grid, settling a world). The
host keeps every parent's children as one range (`childOrder`), the parents per level with their container packed
beside them (`levelParents`, `levelStarts`), and for each child the parent entry and level it hangs under
(`childEntries`; `Rendering/Kept/LevelParents.cs`). Everything worked out from those happens on the GPU. `graph.xs`
picks the path:

- **Fast** (`layout_fast.xs`; up to 512 rows, 255 parents, 30 levels, no grids): one workgroup, everything in
  groupshared memory, **a thread a child**. Load every row at once (`readRow`), then each parent tags its row's flags
  with its entry so a child finds its own without searching; fit by tree contraction (`fit.xs`: a few rounds however deep the
  tree); then each child measures what its parent's size can't change (its room along the stack and its grow), and a
  segmented wave scan over each parent's children gives the room and grow before it and each parent's sums. Placing is
  then one step a child, top down a level per barrier: `before = start + room before + each * grow before`. A parent
  whose shares aren't linear in its size (a grow cap, or lists beside growing children) is walked by a warp instead
  (`walkParent`); a frame without one takes a level loop with no walk in it. Each child keeps its laid box, place and world in registers and writes them, its `pointerIns` and its
  hit at the end.
- **Large** (more, or grids): `prepLarge` (all SMs) reads rows and packs flags, `layOutLarge` walks the levels a thread
  a parent, `hitLarge` (all SMs) tests the pointer.
  The layout itself is the library's (`ui.layout`: `prepRows`, `layOutRows`, over a `LayoutRows` of lists), so any
  stack can run it over rows of its own.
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
- **Every box comes back:** `laidBoxes` and `laidPositions` are host-sized outboxes. `ResidentTrees` hands each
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
  its place in the tree, cut by clipping ancestors, the topmost by rank) and `nameHits` write `hits`, an outbox, a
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

`pointAt` (`hits.xs`), a system over every row, writes `pointerIns` (an outbox, with the layout): the pointer as a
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

- **Marks** (`marks.xs`): everything a timeline draws but text is data in time across and pixels down, one
  instanced quad each, shaded per kind: lines, hairlines, the playhead, keys (square, diamond, circle, rings), ease
  bands and step bands, bars (offset from a time, with a minimum width, edge grips), pixel rects, outlines, vertical
  gradients, polygons from a point list. A band's thickness is its curve's speed, sampled once a frame per preset or
  clip curve into `curves`. Zoom and pan are the `axis` uniform; nothing is placed on the CPU. Tools hand marks over
  through `TimelinePainter`, between the stack's `Begin` and `Send`.
- **Layering:** the stack's item sits under its owner's canvas item (z -1); the owner draws only text.
- **Pick** (`pick.xs`): the scene's items go up as `pickables` with the panel's parts. It finds the item a press
  takes among the fixed items and the lane's (groups by rank, markers nearest within reach and the last of a tie, spans
  and which end), the bands the pointer is in and the lane under it, and what a dragged box covers. Read back as
  `TimelineAnswer`, naming items as sent; `TimelinePicks` keeps the last eight sends to resolve answers.
- **Input** (`TimelineInputSystem`): a press begins once the answer about where it went down is back; a dragged box
  takes its selection from the newest answer and settles on the answer about the released box.

## Engine stacks on the graph

Every GPU path runs through `GraphRunner` + `ImageDraws` + `ComputeNodes`:

- **Canvas** (`Assets/Shaders/Engine/canvas/`, `Rendering/Passes/CanvasStack.cs`): resident UI layout, hit testing, expansion, opaque pre-pass and ordered draws.
- **Timelines** (`Assets/Shaders/Engine/timeline/`, `UI/Systems/Timeline/TimelineStack.cs`): timeline marks and picking.
- **Particles** (`Assets/Shaders/Engine/particles/`, `Rendering/CanvasParticles.cs`): per-field `[Host] list Particle particles[8192]`, a simulation system + `Gathered<uint>` live compaction, and GPU-counted indirect draws over `live` (`quad` and `mesh`). `ComputeArena`, `particles.slang`, `particle_mesh.slang`, `StepKind.Particles`, `StepKind.MeshParticles`, and `CanvasPipelines.ParticlePipeline` are deleted.
- **Screen mips** (`Assets/Shaders/Engine/screen_mips/`, `Rendering/Passes/ScreenMipStack.cs`): six pixel systems downsampling `screenTexture` through the 13-tap Jimenez filter into pooled images, blitted into `FrameTargets.Screen` mip levels 1..6. `ScreenMips.cs` and `screen_mips.slang` are deleted.
- **Rigs** (`Assets/Shaders/Engine/rig/`, `Model/Animation/XifRigGpu.cs`): a material per `XifDrawer`, every rig it draws in
  a frame an instance. Its local pose is worked out here too (`sample.xs`, host side `XifRigPoses`): the drawer is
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
  skin points at rest with their weights, and `skin.xs` bends each corner into the pose as `RigSkinDeform` does
  (dual-quaternion turns, squash by depth). A stored skin brings its weights; a grid's are worked out here
  (`weigh.xs`, a workgroup a grid, host side `XifRigCorners.Grid`): each point's distance from each bone through
  the grid's covered cells, relaxed in groupshared memory until it settles, then shared out over the bones within the
  blend width, into `skinShares`. It runs when the host's stamp for the grid is new (a new grid, or its rest, bones or
  blend moved; a rebuilt material's zeroed stamps count as new too) and stops at once otherwise. `skinShares` is
  an outbox, so an editor's outline of a bent part bends on the CPU with the GPU's weights. The
  drawer hands its parts over in layer order as spans and draws them as ranges (`IRectCanvas.DrawGraph`), so they
  interleave with whatever else the item draws. Every part of a rig is drawn here; the CPU only samples clips' part
  states, walks the rest pose (bent parts' rest points and the key their weights hold for) and works out where bent
  parts were drawn when an editor asks. A shaded part (its node
  names a common shader) is posed here as well: `shade.xs`'s `placeShaded` (a thread a triangle) writes its
  triangles, onto the item with their texture spots and rest frames, into `xanaduPlacedCorners`, and its shader's copy
  graph draws them (`IRectCanvas.DrawPlaced`), a bridged one's texture spots across the box its bridge made this
  frame (`bridgeBoxes`). Its bone's angle and depth and the rig's facing (`xif_bone_angle`,
  `xif_depth`, `xif_facing`) go to its shader from the GPU too (`xanaduPlacedWords`); the host sets only `xif_time`. A bridged part (`RigBridge`: torso quad, limb tube,
  pinned shape) is built each frame by `bridge.xs` (a thread a part, host side `XifRigBridges`): its cage laid out
  from the bones and triangulated as `ArtMesh` does (hull by ear clipping, a curve triangle per bent segment) into
  room the host hands out, the slots it doesn't need left empty. A part may clip to a bridged one (`maskBridged`: the
  mask's triangles are then this frame's, in rig space).
  Chains swing here too (`chain.xs`, host side `XifRigChains`): each simulation's chain points live in
  `chainState` from frame to frame, a chain run each frame carries its settings, the fixed steps its clock spent
  (`RigChainSimulation` is only that clock and the chains' shapes) and whether to settle from rest; `swing` (a thread a
  chain) anchors, steps and blends it, and lays a sheet's rows. Pieces and sheets place their art from those points, and
  the animator's guide lines through a chain are spans of the same draw. A shaded chain or cloth is placed as a
  shaded part is (a piece's texture spots shifted across by its segment, a cloth's across its art's box), its
  anchor bone's angle from the GPU (the span's `bone`).
  Cloth is the same shape (`cloth.xs`, host side `XifRigCloths`): `RigClothShape` builds a cloth's rest points,
  links and triangles once per shape, coloured so no two of a colour share a point; pins, tethers and leg capsules
  come each frame; `flutter` (a workgroup a cloth, its points shared out over the threads) steps it: links and
  triangles a colour at a time, then each row's edges against the legs with side memory in `clothSides`, then
  tethers, a barrier between.
  `clothState` is an outbox, so the simulation keeps the drawn points a few frames late for picking; the animator's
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
- **Gridded deforms** (`Slang/DeformGrid.cs`): `[Grid(c, r)]` on a shade-only `deform` lowers to one draw over a `c` × `r` grid onto the frame. `GridCutter.cs`, `grid_cut.slang`, `Rendering/Compute/`, and `Step.Grid` are deleted.
- **Copy draws** (`Slang/SlangCopies.cs`, `Rendering/Passes/CopyGraphSteps.cs`): shade-only stacks lower to one draw of `xanaduTotalCopies` copies reading `[Host]` lists (`xanaduCopies`, `xanaduCopyValues`, `xanaduCorners`). `CopyDraws.cs`, `CopiesPipelines.cs`, `CopySteps.cs`, `CopiedMeshes.cs`, and `StepKind.Copies` are deleted.
- **Unified exits** (`Rendering/Passes/ImageDraws.cs`, `Rendering/CanvasEffect.cs`): `ImageDraws` is the single graphics path (handling both stack draws and item-mesh exits via `CanvasEffect.ExitPipeline`). `ExitDraws.cs`, `canvas.slang`, `CanvasPipelines.Pipeline`, and `NodeKind.Shade` are deleted.
- **Internal primitives kept as-is:** `Rendering/Shaders/dispatch_args.slang` (`GraphResources.PrepareDispatch`), `HostCore/HostSplash.cs` (startup clear), and `Rendering/Passes/ItemImages.cs` / `Rendering/Gpu/FrameTargets.cs`.

## Still open

- A `resource` can't be lent to a library pass as itself; one-element lists stand in.
- Lists have no `[Clear]` or frame lifetime.
- A mid-frame `[Shared]` writer isn't ordered against other materials' preludes; a shared image is never drawn into.
- `[View]` draws single-sampled at the screen's size, no `[Scale]`.
- Systems over numbers filter images by hand; `sampled` can't read a packed image.
- The cache stamp is the whole material's (narrowing it needs per-pass uniform use from reflection).
- The game puts nothing on the post list; a post item is always the window's size.
- A host-sized list never shrinks.
- A canvas run binds as any graph draw does, a CPU cost per run (`Docs/host.md` §6, "Resident UI, left over").
- Timelines: labels are still shaped and placed on the CPU, colours resolved on the CPU, and a press waits on both the
  UI's hit and the timeline's answer.
- Parked: other stacks writing the canvas's records to draw UI.
