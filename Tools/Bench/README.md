# Bench

Runs one shader stack over a sweep of uniform values and measures what each setting costs in **GPU cycles**, by the
core's own clock (`xanadu.cycles`), so the numbers don't move with clock speed, heat or the frame cap. Writes the
numbers and a chart spec for `Tools/Graph`.

```bash
dotnet run --project Tools/Bench -- <spec.json> --out=<folder>      # folder outside the repo
dotnet run --project Tools/Graph -- <folder>/graph.json --shot=<folder>/graph.png
```

The window stays hidden. In the folder: `results.json` (everything), `graph.json` (the chart) and `last.png` (the
last frame drawn, to check the stack really ran).

## Spec

```jsonc
{
  "shader": "Learn/ocean",          // the stack, as the shader tool names it (or Assets/Shaders/…)
  "title": "Ocean wave height",     // optional
  "size": [960, 540],               // the item on the 1920x1080 stage (default 960x540)
  "frames": 240,                    // measured a setting (default 240), spread over the rounds
  "warmup": 30,                     // frames let pass after each change before measuring (default 30)
  "rounds": 3,                      // passes over every setting (default 3)
  "sweep": { "waveHeight": [8, 16, 32], "choppiness": [0.25, 0.5] },   // every combination runs
  "fixed": { "tint": [1, 0.8, 0.4, 1] }                                // held throughout
}
```

### A Spine plan

`"spine"` in place of `"shader"` benches a Spine plan: the modules it `use`s, run as the host's own world (in place of
the engine plan) every frame, drawing over the stage. `"roots"` adds folders searched for modules before
`Assets/Shaders/Spine`, so a probe module can live in scratch. Swept and fixed values are the plan's scalars (`uniform`),
written as the type the plan declares (a `uint` gets the whole number). Every entry is timed: each Doll 1 step, its
`args` entry when it has one, `draw prep` and `draw sort` (once per surface pass), `playback` (what every step's commands do to the world, all steps together), and each look's fragments (under the
system's name) and corners (`<name> corners`). Meshlet (Doll 2 mesh) systems are not timed yet. If the plan declares ui2d's
`uiTrees` inbox the bench mounts tree 0 over the stage, and if it uses `engine.world_view` the viewer is pointed at this
same world.

```jsonc
{
  "spine": ["bench_world", "ui.ui2d_draw"],   // the probe here spawns benchNodes ui2d boxes
  "roots": ["Tools/Bench/Spine"],              // relative to where the bench runs (the repo root)
  "sweep": { "benchNodes": [1000, 4000, 16000] }
}
```

`Tools/Bench/Spine` holds the world's probe (`bench_world.xs`) and its specs: `ui2d.json` (ui2d and draw prep by node
count) and `world_view.json` (the world viewer over the same world). `scene_save.json` and `scene_load.json` use the
same spine mode with `"scene": "save"` or `"load"`: the bench host services the scene protocol against an in-memory
store (`SceneBench.cs`) so a 100,000-entity scene is saved in chunks or loaded in chunks, and `results.json` reports
each entry's `cyclesTotal` over the measured window beside its per-frame median.

### A whole world

`"stack"` benches a world as the game's `--stack` runs it, named the same way (`launcher/launcher`, `learn/widgets`):
old syntax or frame lists, with its songs, sounds and clock. `"warmup"` is how far into it the measuring starts, in
frames. `XDG_DATA_HOME` points it at another packs folder.

A value is a number or an array of up to four (a vector or colour). The chart is a line over the uniform when one is
swept over three or more numbers, grouped bars when two are swept, else a bar a setting.

## What the numbers are

While the bench runs, every compile adds laps (`Slang/AutoLaps.cs`): each entry the stack runs (its shade, a draw's
fragment or corners, a compute or pixel system) starts a lap just before the stack's function and ends it on every
way out. Nothing in the stack is edited, and outside the bench nothing is added.

- **cycles a frame**: an entry's cycles summed over all its threads, a frame; the chart shows the median, and
  `results.json` the p10 and p90 too.
- **cycles a thread**: total cycles over total threads. A thread is one invocation: a pixel, a corner, a row.
- **entries**: the same for each entry, so a stack with several systems shows where the cost sits.

A thread's cycles count its waits as well as its work: they say what an invocation costs where it runs, not how
many instructions it has. Mesh and task stages are not timed yet.
