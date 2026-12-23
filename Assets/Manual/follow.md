title: Follow something
shelf: How do I
order: 120
about: Go part of the way to it each frame, so it starts fast and settles gently.
find: follow chase track target towards smooth ease easing lerp camera path move moving enemy home

Each frame, go part of the way to where it is. It starts fast and settles gently, with nothing else to write.

example: follow | Drag the 1.5 to change how closely the slowest one follows. | 1.5

`lerp(a, b, 0.1)` is a tenth of the way from `a` to `b`. Multiplying the speed by `dt` keeps it alike at any frame rate, and `saturate` stops it going past.

# Following along a path

Work out where on the path it should be from the time, and follow that point. `MoveLeader` in this example does it with two `sin`s, which draw a figure of eight. Open the example in the editor to see it.

# Following another entity

Keep the entity in a component, and read its place with `at<DrawRect>(e)`:

- component Follows { Entity target; } | Who it follows.
- at<DrawRect>(f.target).rect.xy | Where that one is now.

next: move | Going at a steady speed instead.
next: components | Keeping who it follows in a component.
