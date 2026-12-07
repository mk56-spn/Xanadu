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
