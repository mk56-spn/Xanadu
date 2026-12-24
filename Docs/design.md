# Design (v5)

## Core Pillars

- **High-throughput scheduling (7K+, variable):** 4K and below collapses into a tapping-speed lottery. High key count keeps skill centred on reading, hand independence, and scheduling.
- **Real directional agency:** Inputs own movement direction; notes own move type and strength. Choosing the wrong direction physically sends you off-course rather than steering you on a rail.
- **Open-space 2D traversal (not fixed-scroll):** Both grounded and aerial movement live in open 2D space—no fixed rightward treadmill, and no awkward standing still during downtime.
- **Single-focal-point readability:** No world-pinned VSRG lanes fighting a moving character. Visual cues stay physically tethered to the character and their immediate path.

## Input (7 Keys — Pure Split)

Pure split gives true hand independence: you can dash or reposition mid-stream with zero key conflict or chord-ordering lottery.

| Role | Default Keys | Responsibility |
| --- | --- | --- |
| Directions (4) | `F` (Left), `J` (Right), `K` (Up), `L` (Down) | Choose movement direction on directional nodes |
| Actions (3) | `S`, `Space`, `D` | Drive the 3 spider-arms for streams and arm strikes |

- **Directional chords (commutative vector-sum):** Multiple directional keys pressed together resolve as `(R - L, U - D)`—e.g. `Up + Right` yields a clean diagonal, and `Left + Right` yields `(0, 0)` (symmetric brace/stop), eliminating ordering lotteries.
- **Rebindable:** Keys are the binds of named actions (`engine.actions`, `Docs/xslang/frame-lists.md` §7.7), never hardcoded.

## Streams & Spider-Arms

- Each of the **3 action keys** owns one **spider-arm** on the character.
- **Streams** are world-space paths with a **Head** (like an osu! slider) and timed notes belonging to the 3 action arms.
- **Activation:** The character must be **in range of the stream Head** at activation time. When in range, the 3 spider-arms automatically whip out and lock onto the stream.
- **Readability & range:** Notes travel along the stream into the tips of the locked arms, creating a direct visual tether between the moving character and the rhythm track.
- **Mapping paradigm:** Mappers place directional dashes/moves to keep the character in range of upcoming stream Heads (and along moving streams). Falling out of range stretches and snaps the arms off—making stream range a natural spatial boundary without needing Geometry Dash spike gauntlets.
- Streams are restricted to the non-directional (action) keys so high-BPM streams never turn character movement into vibrating pinball jitter.

## Song Route & Guiding Directive (ARPG Dungeon Model)

- A map is a **non-linear 2D space with an Entrance and an Exit** (halls, vertical shafts, galleries, drop chutes, caverns—moving Right, Up, Left, Down, or doubling back over itself).
- Threaded through the architecture is a time-parameterized **Song Route `P(beat)`**: at every beat of the song, there is a specific place to be in the map.
- **Guiding Directive:** A subtle Song Thread traces the dungeon layout, while a bright **Leading Current** flows ~4 beats ahead along `P(beat)` with a live **Song Pacer** at `P(curBeat)`. You read upcoming turns through the rooms ahead of time and commit your own directional dashes (`F/J/K/L`) to stay with the song.
- Notes and streams live along the dungeon route, so staying near `P(beat)` naturally keeps your 3 spider-arms in range.

## Traversal (Grounded + Aerial)

- **Grounded traversal:** Persistent omni-directional stride along floors and surfaces (left or right according to your last horizontal commit). Downtime becomes clean, kinetic traversal rather than sitting still.
- **Aerial traversal:** Full aerial movement and air-dashing are preserved.
- **Air → Ground boundary:** Transitions from air back onto the ground are handled by a **beat-synced downward dash/slam** (or beat-locked arc) so landings align with musical events rather than accidental off-beat floor slams. Everything else in the air is mapper jurisprudence.
- **Phase-resync (zero cumulative drift):** Judgement and scoring use the player's true ±ms timing error, while the resulting kinematic trajectory smoothly absorbs small valid timing variance back onto the canonical beat phase. Timing jitter never compounds into drifting off-track—only pressing the *wrong direction* sends you off-course.

## Character Styling (*Worldless*-inspired)

- **Traversal silhouette:** A compact, minimal constellation of floating orbs marking the core and limb endpoints (negative space in between). Keeps the traversal hitbox tiny and unambiguous around gaps and bounds.
- **Hit / Dash / Stream silhouette:** On strike frames, dashes, and active stream locks, the orbs snap into a **full, sharp, lanky silhouette**—tapered limbs and spider-arms erupting between the core and endpoints—then dissolve back into clean floating orbs in motion.
- **Idle arms:** When not locked onto a stream, the 3 spider-arms fold down into 3 subtle orbiting/trailing orbs around the character.

## Hazards, Bounds & Death

- **No flopping around off-route:** Because the song has a live position `P(beat)` in the map, missing a directional redirect or going the wrong way must resolve decisively:
  - **Fail mode:** Leaving the active route corridor (or hitting lethal bounds) ends the run immediately (end screen / restart).
  - **Recovery / No-Fail mode:** Leaving the active corridor triggers a death break and respawns the player at the next guaranteed-possible point on `P(beat)` with velocity/facing aligned to the route.
- Spikes, saws, and walls are **structural bounds-keepers** (defining corridors, backstops, and spatial intent), not mandatory Geometry Dash pixel-timing obstacles—though mappers remain free to use them tightly if desired.

## Open Questions

1. **Mid-stream reach:** After latching onto a stream Head, must the character also stay within arm-reach (with stretch/snap hysteresis) for the rest of the stream, or does latching at the Head lock the arms until the stream ends?
2. **Standalone action notes:** Outside of streams, can single action hits exist (e.g., lone arm strikes), or are all action inputs expressed as streams (including 1-note heads)?
3. **Arm-snap recovery:** If you drift out of range mid-stream and dash back in, do the arms immediately re-latch for the remaining notes?
