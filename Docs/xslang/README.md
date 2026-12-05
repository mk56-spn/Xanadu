# XSlang: an ECS-first GPU language

> Working name. Being rewritten section by section, together (started 2026-12-05). Nothing is decided until it says
> so. Background: `Docs/gpu-ecs-plan.md` (the GPU world, §7 especially), `Docs/data-centric-ecs.md` (the CPU side's
> rules), `Docs/render-graph.md`.

1. **The guiding principle**: no fiction.
2. **What the code looks like**: one whole program.
3. **The ECS**: data, systems, structural change, links.
4. **The classic pipeline**: vertex and fragment, told truthfully.
5. **The mesh pipeline**: task and mesh, told truthfully.
6. **The whole game**: the CPU as the I/O processor.

---

## 1. The guiding principle: no fiction

**A GPU runs your functions over rows of data, many copies at once, plus a handful of fixed-function circuits that
do one job each. There is nothing else.** No stage is magic, and the language never pretends one is.

The usual vocabulary hides this. "Vertex shader", "fragment shader", "pipeline" and "draw" are the API's paperwork,
names left over from GPUs before 2006, when vertex and pixel programs really did run on separate hardware. Since
then every programmable stage has run on the same cores, as the same kind of thing: a function, run in waves of
32 or 64 copies, over whatever rows it was handed. A vertex shader is a function over corners. A fragment shader is
a function over the rows the rasterizer made. A compute shader is a function over rows you chose. They differ only
in where their rows come from.

The fixed-function hardware is real, and there is not much of it:

| Circuit | What it does, as a function |
|---|---|
| rasterizer | triangles in, one fragment row per covered pixel out, packed in 2×2 quads, corner values blended across |
| merger | fragment results in, folded into an image in draw order: depth test, blend, write |
| texture sampler | a coordinate in, a filtered value out: a few reads and a `lerp` |
| launcher | a count in, that many workgroups started (dispatches, draws, task → mesh) |

Each of these could be written as ordinary code (Nanite rasterises small triangles in compute; order-independent
transparency is a merger written by hand). The hardware just does them faster. So the language treats them as what
they are: **named calls**, not implied steps between blocks.

### What follows from it

1. **Every programmable stage is a function over rows.** The language has no "vertex shader" or "fragment shader".
   It has functions, and domains for them to run over (§3).
2. **Fixed-function hardware is named and called, never implied.** `raster`, `merge`, `launch` and `sample` appear
   in the program where they happen. Because they are calls, a library can swap one for a compute version with the
   same signature.
3. **Data is columns.** Everything on a GPU is a buffer. Each ECS keyword (`component`, `tag`, `link`, `resource`)
   is a pattern over columns that earned a name, the way a string is an array that earned one. A concept becomes a
   keyword only if people write it all the time, naming it lets the compiler enforce something, and it lowers
   mechanically to plain arrays and loops.
4. **Order comes from data, not from a script.** A system says what it reads and writes; the compiler orders systems,
   places barriers and reports clashes. There is no hand-written `graph()`.
5. **Only what is guaranteed is exposed.** Workgroups share memory and a wave never crosses one; fragments run in
   2×2 quads. Wave size, which rows share a wave and the order waves run in are not promised by any API, so the
   language promises none of them.
6. **Every keyword has a written lowering.** For each one, this document says what the GPU receives. If we can't write
   that down, the keyword isn't ready.
7. **The compiler stays generic.** It knows rows, columns, systems and the circuits. Cameras, materials, the
   visibility buffer and the standard groups are library code written in the language.

### Why this matters

The test of the principle is the hardest program we have. Xanadu's GPU world runs to thousands of lines and today
reads like a different kind of thing from a small shader, full of steps that happen somewhere else. Under this
principle it must read as the simple example in §2, written out longer: the same few ideas, used more times. A
language whose syntax is the truth is one you can learn by reading programs in it.

---

## 2. What the code looks like

*(next)*

## 3. The ECS

*(after 2)*

## 4. The classic pipeline: vertex and fragment

*(after 3)*

## 5. The mesh pipeline: task and mesh

*(after 4)*

## 6. The whole game: the CPU as the I/O processor

`gpu-ecs-plan.md` §7.5 already decided that the world lives on the GPU. Taken to its end, **the whole game is an
XSlang program, and the CPU is its I/O processor**: it does what touches the world outside the machine, and nothing
else. (The PS2 was built this way: a separate chip, the IOP, ran the disks, the pads and the sound, so the main
processor never touched them.)

| The CPU (the I/O processor) | The GPU (the game) |
|---|---|
| input: keys, pads and the mouse, with when each happened | everything that reacts to input |
| audio: mixing, output, the song's clock | deciding what should sound, and when |
| files: Storage reads and writes bytes, Serialisation decodes them | everything that uses what was loaded |
| the OS: the window, presenting, threads | simulation, gameplay, UI, rendering |
| submitting the plan each frame | deciding what runs inside it |

This is the line `agents.md` already draws for disk (Storage is the only project that touches it), drawn for the
whole program.

### Two channels

Data crossing the line is declared like everything else, as rows:

```slang
inbox Key { uint code; uint down; float at; }      // CPU → GPU: the host writes the rows before the frame runs
outbox Sound { uint id; float gain; float at; }    // GPU → CPU: the GPU appends, the host drains them

system press in Input
    each Key k                                     // a domain: the rows the host wrote this frame
{
    if (k.down != 0)
        emit Sound(k.code, 1.0, k.at);             // appended; the host reads it back
}
```

An inbox is a domain the host fills; an outbox is a list the GPU appends to and the host reads back. Both are
column patterns (a count and rows), so they pass the keyword test. Lowering: an inbox is a region of the world the
host uploads each frame; `emit` is an atomic increment of the outbox's count and a write of the row; the host copies
each outbox into a readback buffer at the frame's end.

### What is hard, honestly

1. **Readback is late.** A row reaches the CPU when the GPU has finished its frame, one to four frames later
   (16 to 66 ms at 60 Hz). For an explosion's sound nobody notices. For a hit sound in a rhythm game it is audible.
   So: **the GPU decides, the CPU times.** Sounds that answer a key press play on the CPU straight from input (as most
   rhythm games do anyway); the judgement, the score and everything shown live on the GPU. Sounds the game can
   predict (a note's own sound) are emitted ahead, stamped with the song time they should play at.
2. **Serial, branchy logic** (menus, state machines, scripts) runs as `once` systems: one thread, slow per
   instruction, but small. A `once` system that grows large is a cost to show in the COST map, not a blocker.
3. **Sizes are explicit.** Strings, growing lists and loaded levels live in pools with capacities. The language
   says so instead of hiding an allocator.
4. **Determinism.** GPU floating point differs slightly between vendors, which matters for replays and netcode.
   Decide (fixed point where it counts, or "replays on the same machine") before it matters.
5. **Debugging.** There is no breakpoint on a GPU, so the IDE's views (UB, VALUE, COST, probes, a WAVE map) are the
   debugger, not extras.
6. **Tools stay where they are for now.** The editors are CPU ECS UI. An editor is one more writer of an inbox:
   "place this entity" is a row.

### How we find out

Port one real slice of the game into the prototype: a note lane that spawns notes from a chart (inbox: the chart's
bytes), moves them on the song clock, judges key presses (inbox: keys with their times) and emits the score and the
sounds (outbox). It exercises exactly what could break the idea: input timing, audio latency, loaded data and
readback. If it reads as plainly as the bouncing balls, this is the architecture.

---

## Earlier draft (being folded into the sections above, then deleted)

### 1. What this is, and why now

Xanadu Slang today is Slang plus a layer: a host contract (`xanadu.stage`), a library (`noise`, `march`,
`particles`, …) and a set of attributes (`[Component]`, `[Tag]`, `[System]`, `[With]`, `[Size]`, `Stored<T>`,
`Query<T>`) that Slang itself treats as inert. The C# in `Slang/` finds them through reflection and regular
expressions (`BuildSystems.cs` matches `[System] void name(...)` with a regex) and lowers them to passes.

That works, but it means the ECS is a convention the compiler puts up with, not something it understands. Every
guarantee we want (who reads what, what may change an entity's shape, which pass runs first) is bolted on from
outside, one regex at a time.

Two arguments settle that it should move into the language:

- **Being built on another language doesn't stop you being a language.** C++ began as "C with Classes" and its first
  compiler, Cfront, emitted C. What made it a general-purpose language is that its additions (classes, templates,
  RAII) serve any program. XSlang's additions are a programming model for the GPU (entities, columns, systems,
  deferred structural change, scheduling by data), not a game's vocabulary. That is the same kind of move.
- **Keywords are patterns that earned a name.** A string is an array with a keyword. The keyword buys a literal
  syntax, invariants the compiler checks, shared operations and one meaning everywhere. It adds no power, only a
  name the compiler can hold you to. Every ECS idea is likewise a pattern over arrays, and on the GPU you can see it
  directly, because everything there is a buffer (§3).

And now is the moment because we want the language **out of the game**: a project of its own, portable, that
Xanadu uses rather than contains (§10). Splitting it out and focusing it are the same job.

### 2. The keyword test

A concept becomes a keyword only if all three hold:

1. **It is a pattern people write all the time.** Not a one-off.
2. **Naming it lets the compiler enforce something**: access, deferral, layout, typed identity, ordering.
3. **It writes out mechanically as columns** in plain Slang. If it can't be lowered to arrays and loops, it doesn't
   belong in the language; it is a runtime feature or a library.

Anything that fails a test stays where it is: a library function, an interface, or an attribute. Keywords freeze
semantics, so they are for the invariants only. Policy (group names and order, capacities, debug hooks, the visibility
buffer) stays in the library or in attributes, where it is cheap to change. This matches `gpu-ecs-plan.md` §7.2:
**the compiler stays generic**; `Camera`, `Surface`, `Material` and the standard group set are library, not syntax.

### 3. The bottom layer: columns

Under every keyword is one honest primitive, the **column**: a typed GPU array with one slot per row of a domain.
Each keyword is a column pattern with a name.

| Keyword | What it is underneath |
|---|---|
| `component Position { float3 at; }` | a column of `float3`, one slot per entity (layout is the compiler's) |
| `tag Dead;` | one bit in the world's tag mask column |
| `Entity` | an index into the columns plus a generation, so a stale handle is detectable |
| `link Target;` | a column of `Entity`, plus a reverse index so "who points at me" is free |
| `relation Holds;` | a list of `Entity` per row, plus the reverse index |
| `resource Births births;` | a column of length one: a world singleton, not a fake entity |
| `each entity e (inout Position p) without Dead` | a dispatch over the rows, filtered by the mask, reading and writing two columns |
| `spawn`, `despawn`, `add`, `remove` | an append to the world's command list, played back at the group's end |
| `each pixel px in lit` | a dispatch over a 2D column (an image) |

This is also the compiler's plan: lowering XSlang to Slang means replacing each keyword with the arrays and loops it
stands for. It is a property worth keeping as a rule. **Every keyword has a one-paragraph lowering in this doc**, and
a keyword whose lowering we can't write down isn't ready.

Layout belonging to the compiler is a real gain. Today a component carries `float pad;` by hand (the fountain's
`Particle`) and capacities are kept in step with `[Size(n)]` by hand. Declared as columns, the compiler chooses
structure-of-arrays or array-of-structures per component and target, packs them, and sizes every column from the world.

### 4. Vocabulary

What would be keywords, and what each one replaces. Nothing is shipped, so each row's old form is deleted, not kept
beside the new one.

| Keyword | Replaces today | Enforces |
|---|---|---|
| `component` | `[Component] struct` | layout; access declared per system |
| `tag` | `[Tag] struct X {}` | mask bits assigned by the world at link time (§7.4b of the plan) |
| `link`, `relation` | `uint` ids, `Entity` fields | typed identity, generation checks, reverse index |
| `resource` | `Stored<T>` | one per world; access declared like a component's |
| `system … in Group` | `[System(Group, …)] void f(...)` | the signature is the access set |
| `each <domain>` | `over:` counts, `Row`, `[Rows]`, `Query<T>` | iteration over a domain, with filters |
| `with`, `without` | `[With(T)]`, `[Without(T)]` | filters checked against declared tags |
| `reads`, `writes` | nothing: random access is undeclared today | access to rows other than the one being iterated |
| `spawn`, `despawn`, `add`, `remove` | `world.spawn()`, `world.set`, `world.tag`, `world.despawn` | deferred by construction |
| `once` | `[System(Sim, 1, over: 1)]` | a single-thread system |
| `domain` | the hard-coded row kinds in `BuildSystems` | see §5 |

What **stays plain Slang**, unchanged: value structs with methods and interfaces (SDF shapes, `ISurface`, `IField`,
curves, gradients, `Circle(9).moved(…).filled(p)`), functions, generics, uniforms and the whole maths library. The line
is the one `gpu-ecs-plan.md` §7.1 already draws: **ownership and identity**. A thing that owns GPU storage, keeps
state across frames or is reached as an instance is ECS and gets keywords. A value you build, transform and evaluate
is Slang and stays Slang.

### 5. Domains: what a system runs over

On the CPU an ECS always iterates entities. On the GPU there are several things to iterate, and the plan already
found them: entities, the clusters and corners a geometry expands into, and pixels. The language's spine is one
construct for all of them, `each <domain>`, but the domains are **not equal**, and the language should say so.

### Owned domains

You decide their size and they exist on their own:

- **`entity`**: the world's live rows, filtered by tags. The common case.
- **`index`**: a plain count, possibly decided on the GPU: `each i < births.due max MOST`. The bound is read on the
  GPU, so this lowers to an indirect dispatch, not to `MOST` threads that early-out.
- **`pixel in <image>`**: an image's texels, 2D. This is compute over pixels: post-processing, fields,
  simulations on a grid, lighting passes over a screen buffer. Here a pixel really is a row like any other.

### Derived domains

Something else produces their rows, and each row **links back to where it came from**:

- **corners and clusters**, produced by a geometry program expanding an entity;
- **pixel hits** (fragments), produced by rasterising those clusters.

This is where the "pixels are a domain, but subordinate" point lands. In ordinary rendering a pixel doesn't exist on
its own. It exists because an entity was drawn there, and almost everything a material wants to know is the entity's
data, not the pixel's. So a derived row is small (what produced it, plus where) and a system over it reaches the
source entity's components **through its link**, declared with `reads`:

```slang
system stone in Material
    each hit h (out Surface s) with Stone   // the tag filter tests the hit's entity
    reads Spot
{
    Spot at = h.entity.Spot;
    s.albedo = granite(at.at, h.position);
}
```

That is `gpu-ecs-plan.md` §7.3 ("rows that link to an entity") given syntax. There is one rule for both kinds: an owned
domain's rows are the data; a derived domain's rows are a pointer plus a little context.

### Keeping the compiler generic: `domain` is a keyword, `hit` is not

If `pixel`, `hit` and `cluster` were keywords, the visibility buffer would be baked into the compiler, which is the
mistake §7.2 of the plan forbids. Instead the compiler knows one thing, **a domain**: a row type, who produces its
rows, and (for a derived one) the link to the source. The library declares the rest:

```slang
// xanadu.vis (library, not compiler)
domain hit
{
    link entity;          // whose pixel this is
    uint cluster;         // which meshlet of it
    uint2 at;             // where on screen
    produced by classify; // the system that writes the rows, one list per material tag
}
```

`entity` is the only domain the compiler is born with, because the world is its one built-in idea. `index` and
`pixel in <image>` are simple enough to be built in too; whether they should be is open (§12).

### The canvas shade slot

Most of Xanadu's shaders today are 2D `shade(ItemInput i)` bodies. In these terms a shade body is a system over the
pixel hits of one drawn item. Xanadu's host contract (`xanadu.stage`) can keep offering the short form and lower it
to that. It is Xanadu's, so it lives in Xanadu's library on top of XSlang, not in the portable core.

### 6. Systems: the signature is the access set

```slang
system step in Sim
    each entity e (inout Particle p) with Fountain
{
    if (!moved(p))
        despawn e;
}
```

The header says everything the scheduler needs:

- **Which group** (`in Sim`). Groups are declared by the library or the program (`group Sim after Input;`), not
  built in.
- **Which domain**, filtered (`each entity … with Fountain`).
- **The iterated row's columns** with `in`, `out` and `inout`.
- **Other rows' columns** with `reads` and `writes`. Today a system can call `world.get<Spot>(e)` on any entity and
  the scheduler can't see it. Undeclared access becomes a compile error.
- **Structural changes** it may make, implicitly: every `spawn`, `despawn`, `add` and `remove` in the body is
  visible to the compiler as a statement.

From this the compiler orders the systems inside a group (a writer before a reader), places barriers only on real
edges, and reports **two unordered writers of one column as an error** (the plan's §7.6), not "declaration order
wins". `void graph()`, the hand-written ordering script (60 calls in `world`), disappears; that is the plan's
SystemRoot, now from the language instead of from attributes.

Separate compilation falls out of it too. A system's header is its whole interface: it can be compiled against the
declarations alone, with no other system's body. Editing one system recompiles one system.

### 7. Structural change is deferred by construction

The world already defers: spawn, despawn, tag, untag and adding a component wait for the end of the group
(`world.slang`, the comment at line 30). What the language adds is that this is no longer a promise you have to know
about. `spawn`, `despawn`, `add` and `remove` are statements, and their only lowering is an append to the command list.
There is no way to write an immediate structural change, so Friflo's `StructuralChangeException` has no equivalent:
the error can't be expressed.

```slang
Entity e = spawn Fountain;     // a handle now; live from the group's end
add Particle.born(e) to e;     // so is its Particle
```

Handles carry a generation (the plan's §7.5), so a `link` to a despawned entity whose slot has been reused reads as
nothing, not as the wrong unit. The language checks that a link is tested (`if (t.target is Entity u)`) before it is
followed. The syntax for that test is open.

### 8. Links, the tree and resources

- **`link Target;`** is a component whose value is an `Entity`. The compiler keeps the reverse index, so
  `e.incoming<Target>()` costs nothing extra. This is the CPU rule ("which one" is a link, never an index) made
  something the compiler holds you to.
- **The tree.** `[Parent]`, `Children` and the `downwards`/`upwards` walks exist in `BuildSystems` today. They become a
  built-in relation, `parent`, with `each entity … downwards` / `upwards` as domain orders. Whether the tree is a
  keyword or a library relation with walk orders the compiler knows is open.
- **`resource`** replaces `Stored<T>`: a singleton the world owns (`Sky`, `Eye`, `Births`). Systems declare it in
  `reads`/`writes` like a component, so ordering covers it too. Today `plan` writing `births` and `bear` reading it are
  ordered by declaration; in XSlang the edge is found.

### 9. Worked example: the fountain

Today (`Assets/Shaders/Lab/fountain/pool.slang`, the declarations and systems; `moved` is unchanged):

```slang
[Component]
struct Particle { float2 position; float2 velocity; float age; float life; float hue; float pad; … };
[Tag] struct Fountain {};
static const uint MOST = 8000;
static const float RATE = 2500;
Stored<Births> births;
[With(Fountain)] [Size(MOST)] Query<Particle> shown;

[System(Sim, 1, over: 1)]
void plan(uint i) => births.step(RATE, MOST);

[System(Sim, over: MOST)]
void bear(uint i)
{
    if (i >= births.due)
        return;
    Entity e = world.spawn();
    if (e.isNone)
        return;
    world.set(e, Particle.born(e));
    world.tag<Fountain>(e);
}

[System(Sim)] [With(Fountain)]
void step(Entity e, inout Particle p)
{
    if (!moved(p))
        world.despawn(e);
}

void graph() { particle(frame); }
```

In XSlang:

```slang
component Particle
{
    float2 position;
    float2 velocity;
    float age;
    float life;
    float hue;
    static Particle born(Entity e) { … }   // unchanged: a value with a method is still Slang
}
tag Fountain;
resource Births births;

const uint MOST = 8000;
const float RATE = 2500;

system plan in Sim once
    writes births
{
    births.step(RATE, MOST);
}

system bear in Sim
    each i < births.due max MOST         // indirect: births.due threads, not MOST
{
    Entity e = spawn Fountain;
    if (e is none)
        return;
    add Particle.born(e) to e;
}

system step in Sim
    each entity e (inout Particle p) with Fountain
{
    if (!moved(p))
        despawn e;
}
```

What changed, besides spelling:

- `pad` is gone: the layout is the compiler's.
- `plan` runs before `bear` because `bear` reads what `plan` writes, not because it was written first.
- `bear` dispatches as many threads as births are due, read on the GPU. Today it starts `MOST` threads that return.
- `graph()` is gone. The draw (`particle(frame)` with the `shown` query) becomes a system in a draw group over
  `entity … with Fountain`. How a draw system spells "and these rows make quads" is the derived-domain question
  (§5) from the other side, and is open.

### 10. The project: portable, and outside the game

```
XSlang/                    own folder and solution filter; never references Xanadu.*
  Compiler/                front end (§11) + today's Slang/ minus the game
  Library/                 the portable library: maths, noise, sdf, world, domains
  Plan/                    the compiler's output as data: SPIR-V + the plan (columns, groups, systems, edges)
  Runtime/                 a small runner that replays a plan on SDL_GPU
  Tests/
  Samples/                 headless programs that run with no Xanadu code
```

Xanadu depends on XSlang and never the other way. The build enforces it the way `BannedSymbols` does today.
Xanadu-only parts stay in Xanadu: the stage contract and canvas shade slot, the IDE (`HostCore/Tools/ShaderEditing`),
`Core.Timeline`, `LaunchTrace` (it becomes a hook XSlang calls).

**The plan is what makes it portable.** SPIR-V already runs on any Vulkan, and through SDL_GPU on Metal and D3D. But
a program is also its plan: which columns, what capacities, which systems in which order, which dispatches are
indirect and fed by what. Today that plan lives as C# objects inside the running game (`GraphPlan`). As a file, any
small runtime can replay it. Under the plan's §7.5 ("the GPU walks the graph, the CPU only submits it") that runtime
really is small: record the fixed skeleton once, write time and input each frame, submit.

### 11. The compiler

```
.xslang ─► tokens ─► declarations + system headers ─► checks ─► schedule ─► plain Slang per system ─► Slang ─► SPIR-V
                                                                    └──────► plan (data)
```

- **A real front end, not regular expressions.** The parser owns the grammar of the new parts: declarations,
  system headers and the four structural statements. Bodies are Slang: the parser tokenises them (brace-matched, with
  `SlangSyntax`'s tokenizer as a starting point), rewrites the structural statements and column accesses, and passes
  the rest through. We don't have to parse Slang expressions to begin with.
- **Checks** are where the keywords pay off: undeclared access, unordered writers, a `with` naming no tag, a link
  followed without a test, a structural change written in a way that can't be deferred.
- **Errors point at the `.xslang` line.** The `#line` approach `BuildSystems` already uses (`Label`) carries over.
- **Slang stays the back end.** Generics, interfaces, codegen and SPIR-V are Slang's. We own the ECS semantics,
  nothing else. Forking Slang would be a lot more work for nothing we need.
- **The IDE learns the grammar** (completion, hints, lint, rename), but we own all of that already.

### 12. Open questions

To settle together, roughly in the order the rest depends on them:

1. **Name.** XSlang is a placeholder.
2. **File extension and coexistence.** Is `.xslang` a new extension with Slang inside bodies, or do the keywords
   live in `.slang` files? (Leaning: new extension. It isn't Slang anymore, and tools should know that.)
3. **Built-in domains.** Only `entity`, or also `index` and `pixel in <image>`? And the exact `domain` declaration for
   derived ones: what a producer has to provide.
4. **Draws.** How a system says "these rows become geometry": a draw group plus a geometry program on the tag
   (`tag Slab : IGeometry`, as `vis.slang` does today), or a domain the draw produces?
5. **The tree.** A keyword, or a library relation with `downwards`/`upwards` orders the compiler knows?
6. **Add versus set.** `add X to e` on an entity that already has `X`: an overwrite, or an error? (Friflo overwrites.)
7. **Link tests.** The syntax for "follow this link if it's live".
8. **Groups.** Is `group` a keyword, with the standard set (`Init`, `Input`, `Sim`, `Geometry`, `Material`, `Screen`,
   `Overlay`) as a library schedule? (The plan's §7.2 says yes.)
9. **Scope of the first cut.** A proposal: parser, `component`, `tag`, `resource`, `system … each entity`, `with`,
   `without`, `in`/`out`/`inout`, `reads`/`writes`, the four structural statements and `once`, enough to run the
   fountain and particles labs. Then domains and draws, then the split into `XSlang/`, then the plan as a file and
   the runtime.
