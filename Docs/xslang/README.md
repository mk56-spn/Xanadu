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
4. **Order comes from data, not from a script.** What a system reads and writes is what its compiled code does; the
   compiler orders systems, places barriers and reports clashes. There is no hand-written `graph()`, and no list of
   reads and writes to keep in step with the body.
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

Built: `Docs/xslang/grammar.md` §1 (a program) and §2 (declarations), with every stack under `Assets/Shaders` as
worked examples (`Assets/DocShaders` for the teaching ones).

## 3. The ECS

Built: `component`, `tag`, `query`, systems `in` a world group `each entity`, and `spawn` / `add` / `despawn`
(grammar.md §2, §3, §5; lowered by `Slang/XsWorld.cs`). Systems are ordered by what they read and write; `graph()`
is gone.

## 4. The classic pipeline: vertex and fragment

Built: a system whose body holds a `raster` is a draw, its domain the copies, its `each fragment` block merging into
the frame or the stack's images (grammar.md §4).

## 5. The mesh pipeline: task and mesh

Built: `launch` (a grid's cells, a list's rows) then `each meshlet`, with `count` as the task stage (grammar.md §4,
`Slang/XsMeshDraws.cs`).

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

## 7. The project: portable, and outside the game

```
XSlang/                    own folder and solution filter; never references Xanadu.*
  Compiler/                the front end (today's `XSlang/`) + `Slang/` minus the game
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
