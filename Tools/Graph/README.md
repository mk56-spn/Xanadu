# Graph

A chart from a small JSON spec, drawn with the Xanadu UI (ECS specs, theme categories, `UiType` sizes) and saved
as a 1920x1080 PNG. For any chart an agent hands over: same look every time, no plotting library.

```bash
./run.sh graph <spec.json> --shot=<png>    # saves and quits; write both files outside the repo
./run.sh graph <spec.json>                 # opens it in a window
```

From a shell with no terminal (an agent's), call the exe directly so `run.sh` doesn't open one:
`dotnet run --project Tools/Graph -- <spec.json> --shot=<png>`.

## Spec

```jsonc
{
  "title": "Frame time by scene",             // required
  "subtitle": "Median of 600 frames",         // optional, under the title
  "note": "Source: autopsy, Release build",   // optional, at the foot
  "kind": "bar",                              // bar | hbar | line | scatter
  "x": ["Menu", "Song select", "Play"],       // category names (bar, hbar, line over categories)
  "xLabel": "scene", "yLabel": "ms",          // optional axis titles (hbar uses yLabel above the bars)
  "yMin": 0, "yMax": 20,                      // optional; otherwise rounded out to nice steps
  "values": true,                             // optional: numbers on the bars (default: on up to 24 bars)
  "stacked": false,                           // bar only: the series are parts of one bar, the first at the bottom
  "series": [
    { "name": "Before", "values": [4.2, 9.8, 7.1] },   // one value per x category
    { "name": "After",  "values": [3.9, 5.1, 6.8] }
  ]
}
```

A `line` whose every series has `"points": [[x, y], …]` instead of `values`, and every `scatter`, gets a numeric
x axis and needs no `"x"`. A legend appears with two or more series. Colours are the theme's categories, in
series order.

## Picking a kind

- **bar**: a few categories, one to three series compared side by side.
- **bar, stacked**: what each category's total is made of; each part's number sits beside it, the total on top.
- **hbar**: long category names (files, types, shaders) or a ranking; sort the data yourself.
- **line**: a trend over ordered categories or a numeric x.
- **scatter**: two measures against each other.
