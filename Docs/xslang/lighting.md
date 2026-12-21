# Lighting on shapes: the path not taken

> A lighting rig for the Spine where an object *is* its shape (planes, spheres, capsules, Bézier patches) and
> triangles are only how it gets covered, built on the GPU every frame. Status: **one technique a slot, running**
> (`misc/walk.xs`), a second shadow technique (soft), and CryEngine 2's techniques beside the rest (§6).

## 1. The idea

Games before real-time path tracing worked out a deep stack of lighting methods, all over triangle soup. This rig
asks what changes when every pass can read the exact shape instead:

- **Exact surfaces.** The fragment re-evaluates position and normal from the shape at its surface coordinates; the
  triangles decide coverage only. No faceting and no LOD seams in the shading.
- **Analytic queries.** Shadow rays, occlusion and probe rays test the shapes themselves (ray against sphere,
  capsule, plane, patch), not a triangle BVH.
- **Paths dropped too early.** Shadow volumes (exact contours, extruded on the GPU) and planar reflections were left
  behind for costs this GPU doesn't have. They come back as techniques beside the usual ones (§3).

Everything runs on the Spine: shapes are components, techniques are systems and looks, nothing is prepared on the CPU.

## 2. Slots: mix and match

A scene's lighting is a fixed set of slots. Each slot has a contract (a pure function, or what a system writes), and
each technique for it is a file of its own that keeps the contract:

```text
Assets/Shaders/Spine/
  engine/view.xs          the eye: View (world to clip), viewLooking, view_find
  engine/mesh.xs          shape tags and atoms, detail by screen size, a meshlet system a shape, meshPointAt
  render/
    lit.xs                Finish, Lit: what the slots share
    shapes.xs             the shapes in world terms each frame; exact ray tests (sphere, capsule, sheet, patch)
    hits.xs               direct light at a ray's hit (probes, reflections)
    frame.xs              the HDR surface, the rect that shows it, the sky behind
    forward.xs            the one forward look: calls each slot
    <slot>/<slot>.xs      the slot: its contract and its [Options] picker
    <slot>/<technique>.xs one technique
```

Slots and their techniques today: `sky/gradient`, `shading/ggx`, `lights/clustered`, `shadows/rays` and `shadows/soft`, `ao/shapes`,
`diffuse/probes`, `reflections/rays`, `tonemap/aces`. A slot's picker is a uniform tagged `[Options("a|b|c")]`, which
the shader IDE shows as a dropdown; the slot's function branches on it (a uniform branch is coherent), so every mix
runs live without a recompile. A new technique is a file beside the others, a name in the slot's `[Options]` and a
case in its switch. The slot's picker lives inside its folder because the IDE's explorer can't show a file beside a
folder of the same name.

## 3. One of each (first pass)

| Slot | Technique | Notes |
|---|---|---|
| Shapes | Plane, sphere, capsule, box, bicubic Bézier patch | Cut into 8x8-cell tiles, the cell count from screen size each frame (a Doll 1 system), a meshlet a tile |
| Lights | Point lights, clustered (screen tiles x depth slices) | Forward+ without a depth prepass, which the runner can't run between passes yet |
| Shading | GGX specular + Lambert, metal/rough | |
| Shadows | Analytic rays against the shapes; **soft**: the light as a disc (`sunSize`, a lamp's `Radius`), a sphere or capsule hiding it by its cone (closed form), a patch by 8 rays over the disc | The slot's contract takes `spread`, the light's angular radius; probe and reflection hits pass 0 (hard, one ray) |
| AO | Analytic: sphere (exact cap formula), capsule (sphere at the nearest point), box (exact: Lambert's form factor of each face before the point, clipped to its horizon), patch (16 discs) | Sheets are left to the probes: large scale |
| Indirect diffuse | 24 x 4 x 24 probes 2 m apart round the eye, 32 rays each a frame, L1 SH, bounces over frames | A sky-only probe past the grid, faded in over the last cell |
| Reflections | Analytic reflection rays against the shapes, sky behind | Planar reflection needs a draw per view (§5) |
| Sky | Analytic gradient + sun | Feeds the ambient and the reflection miss |
| Tonemap | HDR `rgba16f` surface, ACES fit onto FinalFrame | |

The scene: the 200 m plane, the walker as a capsule, and a place of 59 boxes: a house lit only through its door and
window (one lamp inside), a portico, stairs to a platform, a pergola of thin slats, a block turned askew, a steel
post; five spheres (one in the house), the patch, five lamps.

**What it shows so far** (by eye, from inside the house): AO and the probes count the same occlusion twice, so the
house's floor goes near black under its roof while the probes still light its walls through them (2 m probes, 0.3 m
walls); a few lone bright pixels where the window wall meets the floor.

## 4. Steps

1. [x] **The mesh path** (spine.md §9.3 item 3, level 3):
   - `each meshlet m (N corners, T triangles) of entity e (columns) [with Tag] [parts <expr>]`: meshlets an entity,
     the expression over its columns worked out by draw prep on the GPU; the body reads `m.part` and `m.thread`.
   - Mesh pairs (`SpinePairs.Mesh`): a look pairs with every meshlet system it reads a column of; one mesh shader and
     pipeline a pair. Draw prep (`SpineMeshPrep`) draws an entity with the first pair of its look whose columns and
     tags it wears, writing an `(entity, part)` record a meshlet; the lists grow with what a frame draws
     (`SpineDrawStreams`); `primId` is the part.
2. [x] `engine/view.xs`, `engine/mesh.xs`: sphere, capsule, sheet, bicubic patch from `xanadu.surfaces`.
3. [x] Every slot, one technique each (§3).
4. [x] `[Options]` on the Spine's uniforms (`SpineScalarSlot.Options`, `SpinePreview.Compile`): the slots are dropdowns.
5. [x] `misc/walk.xs` is the scene. Checked by eye in the shader IDE; nothing else checked yet (no tests run).
6. [x] `shadows/soft`, the default; checked by eye beside `rays` at the IDE's normal preview size.
7. [x] Boxes: `BoxSurface` + `Extent` (`engine/mesh.xs`: a meshlet of 6 faces, two triangles each, the face in
   uv.x as face * 2 + u), `ShapeBox` (slab ray test in the box's frame), exact AO, soft shadow by rays. The scene
   rebuilt as a place (`misc/walk.xs`, the blocks a table of corners).

Shoot with `--shot` (the 1920x1080 frame); `--preview-shot-large` renders 3840 wide, past the design space, and is
not for this.

**Gotchas found on the way:** `(T)0` on a struct declared in `.xs` fails as an initializer list (write a maker);
the shader tool's `--fill` shot is empty for Spine plans (spine.md §10.9), so shoot the IDE without it.

## 5. Later

- **Second techniques**, to make the dropdowns mean something: shadow maps beside shadow rays (soft is done), SSAO-free alternatives
  (cone-traced occlusion), lightmaps a patch (its own (u, v) is the atlas), parallax cubemaps beside reflection rays.
- **The walker is a capsule**: no limbs. Movement is camera-relative WASD with Q/E to turn.

- **Shadow volumes:** the contour of a shape seen from a light, solved on the GPU and extruded by a meshlet system.
  Needs z-fail stencil ops (`[Stencil(Volume)]` is z-pass), volume draws writing no colour, and a shadow-mask bit a
  light read by the single forward pass, which needs depth readable by a later draw.
- **Planar reflections:** a second eye drawing the scene mirrored into a surface needs an entity drawn by more than
  one view; today an entity has one `Target`.
- **Screen-space techniques** (SSAO and kin) need a compute step between passes.
- The `each point … of grid` level of the mesh library (spine.md §9.3 item 3, level 2).

## 6. CryEngine 2 (Crysis, 2007) as techniques

The renderer Crysis shipped on (Mittring, "Finding Next Gen: CryEngine 2", SIGGRAPH 2007), a technique a slot, each
its own file beside the others. Its order of passes is the frame's (`render/surfaces.xs`): a z-pass of depth and
normal (`frameGeom`), the screen-space passes that read it, the sun's shadow cascades and a cube round the eye, then the
light, the sky behind it, its brightness, and the composite. No MRT: CryEngine 2 drew its depth in a pass of its own.

| Slot | Technique | How |
|---|---|---|
| AO | `ssao` (`ao/ssao.xs`) | Depth only, 16 points in a sphere turned by a 4 x 4 noise tile, doubled so flat ground is open; a 4 x 4 blur when read |
| Shadows | `maps` (`shadows/maps.xs`) | Four cascades by distance (`shadowSplits`), sun views snapped to texels, 12-tap Poisson PCF; lamps by rays |
| Sky | `scattering` (`sky/scattering.xs`) | Nishita single scattering, Rayleigh and Mie, 12 x 4 steps |
| Shading | `phong` (`shading/phong.xs`) | Lambert + normalised Phong, no Fresnel |
| Diffuse | `hemisphere` (`diffuse/hemisphere.xs`) | Sky above, lit ground below, by the normal |
| Reflections | `cubemap` (`reflections/cubemap.xs`) | Six faces round the eye every frame, lit simply; no parallax correction |
| Fog (new) | `height` (`fog/height.xs`) | Exponential height fog in closed form, brighter towards the sun |
| Shafts (new) | `radial` (`shafts/radial.xs`) | Quarter-size radial blur of the sky mask towards the sun |
| AA (new) | `edges` (`aa/edges.xs`) | Blur where the z-pass shows an edge |
| Exposure (new) | `adapting` (`exposure/adapting.xs`) | Log-average brightness of the last frame (`frameBright`), approached over time |
| Tonemap | `exponential` (`tonemap/exponential.xs`) | 1 - exp(-x) |

The runner work this took (spine.md §9.4b): looks drawn `into` a pool, views per surface (`View` + `Target`),
`passSurface`, `after:` on pools. Every Crysis technique is the default in its dropdown for now.

**Checked by eye** (`--shot`, 1920x1080): SSAO (its term alone), the cascades (each tinted), the cube's +z face, the
whole frame. **Not built:** per-object light lists (CryEngine 2's forward lights; `lights` is still clustered), motion
blur, depth of field, parallax occlusion mapping, point-light cube shadow maps.

## 6. CryEngine 2 (Crysis, 2007) as techniques

The renderer Crysis shipped on (Mittring, "Finding Next Gen: CryEngine 2", SIGGRAPH 2007), a technique a slot, each
its own file beside the others. Its order of passes is the frame's (`render/surfaces.xs`): a z-pass of depth and
normal (`frameGeom`), the screen-space passes that read it, the sun's shadow cascades and a cube round the eye, then the
light, the sky behind it, its brightness, and the composite. No MRT: CryEngine 2 drew its depth in a pass of its own.

| Slot | Technique | How |
|---|---|---|
| AO | `ssao` (`ao/ssao.xs`) | Depth only, 16 points in a sphere turned by a 4 x 4 noise tile, doubled so flat ground is open; a 4 x 4 blur when read |
| Shadows | `maps` (`shadows/maps.xs`) | Four cascades by distance (`shadowSplits`), sun views snapped to texels, 12-tap Poisson PCF; lamps by rays |
| Sky | `scattering` (`sky/scattering.xs`) | Nishita single scattering, Rayleigh and Mie, 12 x 4 steps |
| Shading | `phong` (`shading/phong.xs`) | Lambert + normalised Phong, no Fresnel |
| Diffuse | `hemisphere` (`diffuse/hemisphere.xs`) | Sky above, lit ground below, by the normal |
| Reflections | `cubemap` (`reflections/cubemap.xs`) | Six faces round the eye every frame, lit simply; no parallax correction |
| Fog (new) | `height` (`fog/height.xs`) | Exponential height fog in closed form, brighter towards the sun |
| Shafts (new) | `radial` (`shafts/radial.xs`) | Quarter-size radial blur of the sky mask towards the sun |
| AA (new) | `edges` (`aa/edges.xs`) | Blur where the z-pass shows an edge |
| Exposure (new) | `adapting` (`exposure/adapting.xs`) | Log-average brightness of the last frame (`frameBright`), approached over time |
| Tonemap | `exponential` (`tonemap/exponential.xs`) | 1 - exp(-x) |

The runner work this took (spine.md §9.4b): looks drawn `into` a pool, views per surface (`View` + `Target`),
`passSurface`, `after:` on pools. Every Crysis technique is the default in its dropdown for now.

**Checked by eye** (`--shot`, 1920x1080): SSAO (its term alone), the cascades (each tinted), the cube's +z face, the
whole frame. **No tests run.** **Not built:** per-object light lists (CryEngine 2's forward lights; `lights` is still
clustered), motion blur, depth of field, parallax occlusion mapping, point-light cube shadow maps.
