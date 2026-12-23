title: Find out what is slow
shelf: How do I
order: 170
about: The Performance section says how long each system and each look takes.
find: slow fast performance speed optimise optimize lag frame rate fps stutter cost expensive profile time

Open the Performance section at the top of the window. It lists every system and every look with how long it takes. A frame has 4.17 milliseconds in all, for 240 frames a second.

When the caret is in a system, this page shows its time on the right too, under "Right now".

# What usually costs the most

- A big look | It runs for every pixel it covers. Two that fill the screen cost twice one.
- Layers of see-through | Every layer is worked out, even under others. Use [Opaque] where nothing shows through.
- A loop inside a look | It runs in full for every pixel.
- Many tiny systems | Each has a small cost of its own, even with nothing to do.

# What usually doesn't

Running for thousands of entities. A system over 16,000 things takes barely longer than one over a single thing, because the graphics card does them together.

next: looks | Making a look cheaper.
next: frame | Leaving out what isn't needed right now.
