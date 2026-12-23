title: Move something
shelf: How do I
order: 110
about: Add its speed times dt to its place, every frame.
find: move moving motion speed velocity position walk slide fly fall travel direction bounce edge

Give it a speed, and add a frame's worth of it to its place every frame.

example: move | Drag the 140 to change how fast it goes across. | 140

`dt` is how long the last frame took, in seconds. So a speed is in pixels a second, and it stays the same on a slow computer and a fast one.

# Other ways to move

- r.rect.x = 170 + 120 * sin(time * 3); | Back and forth.
- v.perSecond.y += 900 * dt; | Falling: it gets faster. Ask for the velocity with ref.
- v.perSecond *= exp(-3 * dt); | Slowing down.

# When it goes wrong

mistake: void Move(ref DrawRect r, in Velocity v) => void Move(in DrawRect r, in Velocity v)
> Move: r is only read, so what is written to it is lost: to write it, take 'ref DrawRect r'

Ask for the place with `ref`, since you are changing it.

~ If it moves faster on one computer than on another, a `* dt` is missing.

next: follow | Moving towards something.
next: input | Moving it with the keys.
