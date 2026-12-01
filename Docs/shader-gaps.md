# Shader DSL gaps

Found by porting shaders into the DSL (the ports live in
`~/Desktop/shader-ports/`, outside the repo: most are shadertoy's CC BY-NC-SA).
Each gap is one of:

- **missing:** written by hand in the port, should be in the library
- **unreadable:** correct, but reads worse than the original
- **editor:** completion, hover or problems got in the way
- **engine:** the host can't do it yet

## Open

| Gap | Kind | Seen in | Proposal |
|---|---|---|---|
| Mouse button state (`iMouse.z`) | engine | iq disk | `mouse.z` / a `mouseDown` the lab fills, then the game's pointer |
| No slider range or step on a uniform (`hint_range`): `appear` is 0..1 but its slider runs past it | missing | magic circle | `[Range(min, max)]`, read by the tool's sliders and the tuners |
| Things set round a ring: the move out to the ring and a slice's width there (`TAU * radius / count`) worked out by hand | unreadable | magic circle | `pattern.ring(count, radius)`: a Slice whose `local` is from the slice's spot on the ring, plus `width` |
| XS005 flags a changed copy drawn after its source (`t.stroked(2)` then `t.rotated(PI).stroked(2)`), which is another shape | editor | magic circle | the lint treats `-ed` placement calls in the chain as a new shape |
| `mouse` is gone (`undefined identifier`), but shaders.md still uses it (§10, §14, §17) and XS004 says `move(mouse)`; the pointer is `player.position`, behind `import rhythm;` | missing | doc walkthroughs (2026-11-29) | either a plain `pointer` in `xanadu`, or the guide, XS004 and its quick fix move to `player.position` |
