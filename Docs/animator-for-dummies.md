# Animator for Dummies (Framed Rig + Bezier/Polygon Shader-Shapes)

A design doc and master build checklist for turning Xanadu's existing animator, `Xif` shape system, and Slang render graph into a **programmer-friendly, framed character animator** — where someone who is *not* an artist can put together expressive, stylized, angled characters fast.

The existing full-featured animator (skin meshes, heat weights, cloth sim, curve timelines, transitions) stays intact as **Advanced / UGC Mode**. Everything here layers on top of the **same `Xif` / `RigPackage` / Render Graph runtime**, so rigs authored in Easy/Framed Mode play identically in-game and can be opened in Advanced Mode at any time.

---

## 1. Core Philosophy

1. **Zero blank-canvas rigging.** Start from a 1-click low-tier mannequin (~7–9 bones, IK pre-wired, depth defaults set) rather than an empty bone tree.
2. **Angle the body with dials, not surgery.** One `Yaw` (turn) + `Lean` / `Twist` control handles 2.5D shoulder/hip shifting, foreshortening, and front/back limb sorting automatically.
3. **2D assistance *inside* the bones.** Bezier + polygon `Xif` shapes either bridge between bones (torso quads, tapered limb tubes) or accept per-frame 2D nudges — no skin-weight painting.
4. **Shaders are your art department.** Any shader stack from the render graph (or layered stack via `XifShader.Layers`) can texture any shape, fed automatically with rig context (`depth`, `facing`, `speed`, `[Fit]` bounds).
5. **Framed poses over curve wrestling.** Stepped pose-to-pose cards (with hold counts, onion skinning, and silhouette check) look intentional and snappy without requiring spline-animation skill.

---

## 2. What Already Exists (Do Not Rebuild)

Agents picking up tasks from this doc should reuse these existing systems:

| Capability | Where it lives | Notes |
| --- | --- | --- |
| Composable `Xif` tree & modules | `Core/Items/Xif.cs`, `Core/Items/XifEditing.cs` | Polygons, shaders, layers, instancers, rigs are all `Xif` nodes (`Docs/xif-modules.md`). |
| GPU quadratic Bézier curves | `Core/Items/Xif.cs` (`XifShapeKind.Curve`), `Model/Animation/ArtMesh.cs`, `Model/Animation/XifDrawer.cs` (`DrawCurveTriangles`) | Loop-Blinn GPU trimming already works; `XifEditorSystem` already has `AddCurve`. |
| Stitched shader stacks on shapes | `Core/Items/Xif.cs` (`XifShader.Layers`), `Slang/ShaderLayers.Stitch`, `Model/Animation/XifDrawer.cs` (`SelectShader`) | Common shaders stack bottom-to-top on the GPU (`layers:a\|b`), sharing uniforms by name. |
| Full render-graph shaders on `Xif` | `Model/Levels/CommonShaders.cs` (`CommonShaders.All()`), `Slang/GraphPlan.cs`, `Rendering/Passes/GraphRunner.cs` | Any stack under `Assets/Shaders/` (including `void graph()` stacks) runs through `GraphRunner`. |
| 2.5D bone depth & foreshortening | `Model/Animation/RigRig.cs` (`Projection`, `Foreshorten`), `Model/Animation/AnimatorDrawOrder.cs` | Bone `Depth` already foreshortens child segments and drives draw order. |
| IK, Onion Skin, AutoKey, Align | `Model/Animation/RigFabrik.cs`, `Model/Animator/AnimatorModes.cs` (`OnionSkin`, `IkDrag`, `AutoKey`, `AlignJoints`) | Already implemented as session tags and commands. |
| Secondary physics (hair/cape) | `Model/Animation/RigChainSimulation.cs`, `Model/Animation/RigVerlet.cs`, `Model/Animation/RigCloth.cs` | Ready to wrap in 1-click presets. |
| In-place `Xif` editing over preview | `UI/Systems/Ui/XifEditorSystem.cs`, `Logic/Animator/Commands/AnimatorXif.cs`, `Model/Animator/AnimatorXifEditing.cs` | Already edits a part directly on its bone in the preview viewport. |
| Binary serialization | `Serialisation/Items/XifBinary.cs`, `Serialisation/Items/XifBinary.Rig.cs`, `Serialisation/Items/KeyBinary.cs` | All new `Xif` modules / channels serialize through here. |

---

## 3. How It Fits Into the Existing Architecture

```mermaid
flowchart TD
    subgraph UI["Animator Tool (Screens/Animator + Logic/Animator)"]
        FM["Framed / Easy Mode Workspace"]
        AM["Advanced / UGC Mode (Existing)"]
        PS["Pose Strip + Body-Angle Gizmo + Swatch Picker"]
        XE["XifEditorSystem (Bezier + Poly + Presets)"]
        FM --> PS
        FM --> XE
    end

    subgraph Model["Core + Model (Unified Data)"]
        RP["RigPackage (Xif Root + Skeleton + Clips)"]
        BM["New Modules: RigBridge, RigBodyPose, XifClipMask"]
        XG["XifGeometry (Free, Quad, Ellipse, Curve + Per-Frame Morph)"]
        XS["XifShader (Any Render-Graph Stack + Layers + Params)"]
        RP --> BM
        RP --> XG
        RP --> XS
    end

    subgraph Render["Drawing + Render Graph (Model/Animation + Slang + Rendering)"]
        XD["XifDrawer (Resolves Bridges, Morphs, Masks, Rig Uniforms)"]
        AMesh["ArtMesh (Triangulation + GPU Curve Tags)"]
        SL["ShaderLayers.Stitch + GraphPlan"]
        GR["GraphRunner (Prelude / Mid-Frame / Exit)"]
        XD --> AMesh
        XD --> SL
        SL --> GR
    end

    PS --> RP
    XE --> XG
    XE --> XS
    AM --> RP
    RP --> XD
```

### Key Integration Seams

1. **Workspace & Mode Seam (`Model/Animator/AnimatorWorkspace.cs`, `Screens/Animator/AnimatorLayout.cs`)**
   - Add a **Framed Mode** (either as a 4th workspace `Framed` or a top-level `Simple / Advanced` mode tag on the session entity alongside `Rig` / `Animate` / `Preview`).
   - Framed Mode hides the full dope-sheet track tree, easing curve window, cloth/skin-mesh/weight inspectors, and swaps the bottom dock for a **Pose Strip** and the right dock for **Body Angle + Shape + Shader Swatches**.
2. **Rig & Geometry Seam (`Core/Items/Xif.cs`, `Model/Animation/RigPackage.cs`, `Model/Animation/RigRig.cs`)**
   - Low-tier rigs are ordinary `RigPackage` instances with canonical bone IDs (`hips`, `torso`, `head`, `shoulderL/R`, `armL/R`, `handL/R`, `legL/R`, `footL/R`, `weapon`).
   - Bridged shapes and per-frame 2D nudges are optional `XifModule`s evaluated inside `XifDrawer.DrawRig` right before building/submitting triangles — zero impact on legacy rigs.
3. **Render Graph & Shader Seam (`Model/Animation/XifDrawer.cs`, `Model/Levels/CommonShaders.cs`, `Slang/`)**
   - `XifDrawer.SelectShader` already selects any common shader stack via `canvas.SelectCommonShader(batch.Shader)` and passes `unit`, `xif_seed`, `[Fit]` half-size, and user params.
   - Extending `SelectShader` to pass rig-context uniforms (`xif_depth`, `xif_facing`, `xif_bone_angle`, `xif_speed`, `xif_pose_t`) lets **any** render-graph shader react to 2.5D body angling and motion automatically.
   - Surfacing `CommonShaders.All()` (grouped by `CommonShaders.CategoryOf`) in `XifEditorPanel` unlocks every shader in `Assets/Shaders/` for shape texturing.

---

## 4. The Massive Build Checklist

Size hints: **`S`** = small focused PR, **`M`** = medium multi-file slice, **`L`** = larger subsystem.

### Pillar A — Low-Tier Starter Rigs & Body-Angle Dials
*Make posing and 2.5D body angling effortless without knowing rigging.*

- [x] **A1. Starter Character** (`M`)
  - One finished, stylised starter character instead of grey mannequins: `AnimatorDefaultPackage` (art in
    `Logic/Animator/Starter/`), opened when there is no rig file yet and by FILE → NEW: STARTER.
  - Canonical bone names (`RigCanonicalBones`) so the body-angle dials, framed mode and pose tools work on it.
  - Built as a 2.5D turntable (`StarterTurntable`): every part is authored front-on with where it sits round
    the body's axis (fixed, a column, or a shell on a ring), clusters of parts share one ink outline, and per
    turn angle the clusters are depth-sorted into layers. The result is baked into ordinary keys (x, scale x,
    visible, art, layer), so the `turn` clip is a full turnaround with no runtime support; `idle` is a
    three-quarter stance.
- [x] **A2. Body-Angle Driver (`Yaw`, `Pitch/Lean`, `Twist`, `Squash`)** (`M`)
  - New high-level rig/pose helper (`Model/Animation/RigBodyAngle.cs`) operating on canonical torso/shoulder/hip bones:
    - **`Yaw` (`-1..+1` or `-90°..+90°`):** shifts `shoulderL/R` and `hipL/R` horizontally along an ellipse (`cos(yaw)`), assigns opposite `Depth` values (`±sin(yaw) * shoulderRadius`) so `RigRig.Foreshorten` automatically shortens receding limbs, and flips front/back draw-order layers cleanly.
    - **`Twist` (`-1..+1`):** counter-rotates shoulders vs hips (essential for punches, sword swings, and run cycles).
    - **`Lean` (`-1..+1`):** tilts spine forward/back while keeping planted IK feet locked to the floor.
    - **`Squash / Stretch` (`-1..+1`):** volume-preserving scale on `hips`/`torso` with automatic foot grounding.
  - Can either bake directly into bone keys on the current frame (zero runtime overhead, 100% compatible with existing `RigClip`) or store as keyable channels on a `RigBodyControl` module.
- [x] **A3. On-Canvas Body-Angle Gizmo** (`M`)
  - A simple drag widget drawn over the chest/hips in Framed Mode (`Drawers/Animator/` + `Logic/Animator/AnimatorPreviewInputSystem.cs`):
    - Horizontal drag = `Yaw` (turn body left/right).
    - Vertical drag = `Lean` / `Pitch`.
    - Alt-drag = `Twist` (shoulders vs hips).
    - Visual indicator arc showing which way the chest is facing + front/back limb badge.
- [x] **A4. Target-First IK & 1-Click Bend Flip** (`S`)
  - In Framed Mode, default `IkDrag` ON and hide intermediate joint handles unless hovered.
  - Single click (or `F` key) on an elbow/knee flips the FABRIK pole/bend direction (`RigJointLocks`) so limbs never snap awkwardly.
  - One-click **Foot Plant / Floor Lock** pin so crouching or leaning doesn't slide feet through the ground (hook into existing `AnimatorPlantSystem.cs`).
- [x] **A5. Auto Front/Back Draw-Order Flipping** (`S`)
  - When `Yaw` crosses `0` (facing right → facing left), automatically swap `Layer` order of `armL`/`armR` and `legL`/`legR` (and optional `head` / `weapon` bias) using `AnimatorDrawOrder.cs`.
- [ ] **A6. Angle-Triggered Variant Switching** (`M`)
  - Hook into `Xif` `Variants` (`Docs/xif-modules.md`) so a part (e.g. `head`, `visor`, `hair`, `chest emblem`) can declare simple angle thresholds (`Front`, `3/4`, `Side`) and auto-select its geometry variant from `Yaw` — with manual per-frame override still possible.

---

### Pillar B — 2D Assistance Inside Low-Tier Bones (Zero Weight Painting)
*Make simple Bezier + polygon shapes deform cleanly with body angling.*

- [x] **B1. Bridged Shapes Module (`RigBridge`)** (`L`)
  - New `XifModule` (`Model/Animation/RigBridge.cs`, serialized in `XifBinary.Rig.cs`) that pins individual vertices/control points of a `XifPolygon` (straight or `Curve`) to bones without skin-weight painting:
    - **Vertex Pin:** `(polygonIndex, pointIndex) → (boneId, localOffset, weight)`.
    - **4-Corner Torso Bridge Preset:** binds a Bezier/polygon torso's top-left/right to `shoulderL/R` and bottom-left/right to `hipL/R` (with automatic mid-curve control handles that keep the waist smooth as `Yaw`/`Twist` changes).
    - **2-Bone Limb Tube Preset:** generates/updates a tapered Bezier capsule between `boneA` and `boneB` (parameters: `startWidth`, `midWidth`, `endWidth`, `capRoundness`, `elbowBulge`). Automatically shortens cleanly with `RigRig.Foreshorten`.
  - Evaluated in `XifDrawer.DrawRig` into a transient `ArtMesh` per frame (caching unchanged poses).
- [ ] **B2. Per-Frame 2D Shape Nudge / Morph (`XifShapeMorph`)** (`M`)
  - Allow keying **vertex/control-point offset deltas** on any `XifGeometry` at a specific frame (e.g., puff out a punch fist, flare a jacket hem, squash a head on impact, stretch a weapon tip).
  - Stored as sparse `(polygonIndex, pointIndex, Vector2 delta)` keys in `RigClip` (via `KeyBinary.cs`) so unchanged frames cost nothing.
  - In Framed Mode, double-clicking a shape lets you drag Bezier points directly on the posed frame and auto-keys the delta for that frame.
- [x] **B3. Clip-Masked / Stenciled Child Shapes ("Color Inside the Lines")** (`M`)
  - New `XifClipMask` module (or flag on child `Xif` nodes): child shapes (belts, stripes, visors, face features, shadow patches, glowing cracks) render **clipped to their parent `Xif` silhouette**.
  - Huge win for non-artists: shift a face/visor/emblem horizontally with `Yaw` and it automatically wraps/clips cleanly at the edge of the head/torso!
  - Renderer integration: stencil test or alpha-mask pass inside `XifDrawer` / `GraphRunner`.
- [ ] **B4. Auto-Outline & Silhouette Stroke** (`M`)
  - Per-part or whole-rig outline option (thickness, color, depth-weighted thinning) rendered either as a shader layer (`Assets/Shaders/Layers/outline`) or expanded hull pass in `XifDrawer`.
  - Makes flat/programmer shapes immediately read as cohesive stylized art.
- [ ] **B5. Velocity-Driven Smear Arc Generator** (`M`)
  - One-click "Add Smear" between Frame N and Frame N+1 for a selected limb or weapon: computes the swept arc of the bone tip and generates a curved `XifShapeKind.Curve` smear polygon with an energy/fade shader, automatically keyed `Visible` on the breakdown frame.

---

### Pillar C — Bezier + Polygon Shape Authoring (`XifEditorSystem` Upgrades)
*Make drawing clean silhouettes in-place fast and forgiving for non-artists.*

- [x] **C1. Mixed Straight + Curved Segments on One Shape** (`M`)
  - Today `XifShapeKind.Free` is all straight and `XifShapeKind.Curve` is all quadratic Bézier.
  - Allow per-segment straight/curved toggle (e.g., click an edge to pull a curve handle out, or double-click a control point to snap it back to the chord midpoint = straight edge). Keeps `ArtMesh` representation identical (straight segments just have collinear control point / zero curve tag).
- [x] **C2. Smooth vs Sharp Corner Toggle (Tangent Locking)** (`S`)
  - Clicking/pressing a key on an on-curve vertex toggles **Smooth** (adjacent control handles stay collinear) vs **Sharp/Corner** (independent handles) — prevents accidental kinks in Bezier curves.
- [x] **C3. Quick Shape Primitives** (`S`)
  - Add 1-click primitives alongside `SHAPE`, `QUAD`, `CIRCLE`, `CURVE` in `UI/Systems/Ui/XifEditorSystem.cs` and `Core/Items/XifEditing.cs`:
    - **Rounded Rect / Pill** (great for torsos, heads, limbs).
    - **Tapered Capsule** (instant forearm/shin/sword blade).
    - **Teardrop / Tapered Swoosh** (instant hair tufts, flames, capes, eyes).
    - **Crescent / Arc** (instant visors, slashes, smears).
- [ ] **C4. Live Mirror / Symmetry Editing** (`S`)
  - Toggle `Mirror X` (and `Mirror Y`) in the `Xif` editor so dragging one side of a torso, helmet, or cape automatically mirrors the opposite vertex/handle.
- [x] **C5. Show Shaded Preview Inside the Shape Box** (`S`)
  - Address the `Not yet` item in `Docs/xif-editor.md`: render the item through its actual shader stack inside the shape box (not just flat fills) so users see shader texturing live while dragging Bezier handles.
- [ ] **C6. Shape-Box Zoom, Pan & Grid Snap** (`S`)
  - Address the `Not yet` item in `Docs/xif-editor.md`: wheel zoom, middle-drag pan, configurable grid snap, and **Ghost Rig Overlay** (show the bone/bridge anchors underneath the shape box).
- [ ] **C7. Sub-Shape Layering & Reordering** (`S`)
  - Drag-reorder polygons inside a `XifGeometry`, duplicate shape (`Ctrl+D`), flip H/V, and 1-click **"Promote Shape to Child Node"** when you want one polygon to have its own distinct render-graph shader stack.

---

### Pillar D — Render-Graph Shader Texturing ("Shading for Idiots")
*Embed any shader from the render graph into Bezier/polygon shapes with zero shader coding required by the user.*

- [ ] **D1. Full Render-Graph Shader Browser in `XifEditorPanel`** (`M`)
  - Replace the hardcoded `CommonShaders.Paths` dropdown with a searchable, categorized browser backed by `CommonShaders.All()` and `CommonShaders.CategoryOf(path)` (excluding `Lab/` unless toggled).
  - Show live or cached **mini-card previews** (similar to the shader tool's cards) so users pick visually by look, not by file path.
  - Allow **any** compatible shader stack (plain, deform, or multi-pass `void graph()` exit) as the base shader, and any stateless shader as a layer in `XifShader.Layers`.
- [x] **D2. Rig-Aware Built-In Shader Uniforms** (`M`)
  - Extend `XifDrawer.SelectShader` (`Model/Animation/XifDrawer.cs`) to automatically supply rig context uniforms (using the same `xif_*` convention already filtered out of the manual inspector):
    - `xif_depth` (`float`): bone/part depth (`-1..+1`), so shaders can darken back limbs or add atmospheric tint automatically.
    - `xif_facing` (`vec2` or `float`): body `Yaw` / facing direction, so cel-shading and rim lights track body angle automatically.
    - `xif_bone_angle` (`float`): world rotation of the owning bone in radians, so gradients/strokes can stay world-aligned or bone-aligned.
    - `xif_speed` (`vec2`): world velocity of the bone/part (pixels/sec), so shaders can drive glow, stretch, or smear trails on fast swings.
    - `xif_time` (`float`): clip playback time (for animated textures that stay deterministic in replays/scrubbing).
  - Document these in `Docs/shaders.md` and `Docs/xif-modules.md` and filter `xif_*` in `XifShaderParams`.
- [x] **D3. Starter "Texturing & Styling" Shader Layer Library** (`M`)
  - Create small, composable, `[Fit]`-aware Slang layers under `Assets/Shaders/Layers/` (registered in `CommonShaders.Layers`):
    - **`cel_shade`:** 2- or 3-band directional cel shading that reads `xif_facing` + light angle.
    - **`depth_shade`:** automatically darkens/desaturates parts with negative `xif_depth` (instant front/back limb separation!).
    - **`rim_light`:** SDF/UV edge highlight that shifts with `xif_facing` + light direction.
    - **`outline`:** crisp inner/outer silhouette edge stroke.
    - **`noise_grain` / `fabric`:** procedural paper/cloth/stipple texture (zero image assets needed!).
    - **`halftone`:** comic/manga dot-screen shading driven by gradient or `xif_depth`.
    - **`gloss_band`:** angled specular sheen (great for visors, metal, blades).
    - **`smear_fade`:** directional alpha/streaking fade driven by `xif_speed` or UV.
    - **`hit_flash` / `energy_pulse`:** animated rim/fill pulse for attacks and impacts.
- [x] **D4. 1-Click Material / Shader Swatch Presets** (`S`)
  - A preset palette (`Storage/Shaders/` or `Assets/Shaders/Presets/`) storing named `(BaseShader, Layers[], Params)` bundles — e.g., *"Matte Cel Character"*, *"Dark Back Limb"*, *"Shiny Blade"*, *"Glowing Visor"*, *"Cloth Grain"*, *"Slash Smear"*.
  - Clicking a swatch applies the whole shader stack + tuned defaults to the selected `Xif` in one undo step; **"Save Swatch"** lets users reuse their own custom look across every body part.
- [ ] **D5. Per-Polygon Shader Override (or Seamless Multi-Shader Parts)** (`M`)
  - Today `XifShader` lives on the `Xif` node, so every polygon in one `XifGeometry` shares one shader.
  - Make it effortless for a part (e.g. a torso with a jacket, shirt, and glowing core) to have multiple shaders:
    - Either add an optional `XifShader?` override per `XifPolygon` (simplest mental model for users; `XifDrawer` splits batches by polygon shader), **or**
    - Auto-create/manage child `Xif` sub-layers transparently inside the `Xif` editor's SHAPES list so users just click a shape and pick its shader without thinking about tree nodes.
- [ ] **D6. Live Shader Param Keying (Simple Mode)** (`S`)
  - Allow a shape's key shader params (e.g. `glow`, `dissolve`, `tint`, `flash`) to be keyed per pose frame from Framed Mode without opening the full channel tree.

---

### Pillar E — Framed Mode UI ("Hide the Scary 80%")
*A clean, focused workspace inside the existing Animator tool.*

- [x] **E1. Framed Mode Workspace Toggle** (`M`)
  - Add a **Framed / Easy** toggle (or 4th workspace tab alongside `Rig` / `Animate` / `Preview`) in `Model/Animator/AnimatorWorkspace.cs` and `Screens/Animator/AnimatorFileHeaderSystem.cs`.
  - Remembers last workspace per session; switching to Advanced Mode shows the exact same rig with all tracks/panels exposed.
- [x] **E2. Visual Pose Strip (Replaces Full Timeline in Framed Mode)** (`L`)
  - Horizontal bottom strip of discrete **Pose Cards** (`1`, `2`, `3`…):
    - Each card shows a **live mini-thumbnail** (or crisp silhouette snapshot) of that pose + its **hold count** (`1f`, `2f`, `4f`, editable by scroll/click).
    - Buttons right on the strip: `+ New Pose` (duplicates current), `Duplicate`, `Delete`, `Mirror Pose (L↔R)`, `Play / Loop`, `FPS` (`8 / 12 / 24 fps` stepped feel).
    - Drag cards to reorder; drag card edge to adjust hold duration.
    - Compiles directly to stepped (or snappy-eased) keys on the active `RigClip` — no separate clip format!
- [x] **E3. Simplified Right Panel (Context-Only)** (`M`)
  - Only 3 collapsible sections visible in Framed Mode:
    1. **POSE:** Body `Yaw`, `Lean`, `Twist`, `Squash`, `Pose Presets` dropdown, `Flip L↔R`.
    2. **SHAPE:** Selected part's shapes, quick primitives, `Edit Bezier/Poly`, `Bridge Mode` (`Pinned` / `Torso Bridge` / `Limb Tube`), `Clip to Parent`.
    3. **LOOK (SHADER):** Shader Swatch grid, Base Shader + Layer stack picker, `[Fit]` toggle, and the top-level shader sliders.
  - Hides: raw bone transform matrices, skin weight brushes, heat weights, cloth grid settings, easing curve graphs, event tables, and transition graphs (all still one click away in Advanced Mode).
- [x] **E4. Silhouette Check & Framing Guides** (`S`)
  - **Silhouette Toggle (`B` key or toolbar button):** renders the entire character as solid flat black on a light backdrop (the fastest way for a non-artist to verify a pose reads clearly).
  - **Onion Skin Controls (Simplified):** 1-click toggle showing previous pose in faint blue and next pose in faint red (reusing existing `OnionSkin` tag).
  - **Floor Line & Center-of-Gravity Plumb Line:** faint vertical line from `hips` to floor so leaning/running poses don't look like they're falling over.
- [ ] **E5. 1-Click Secondary Motion ("Add Cape / Hair / Scarf")** (`M`)
  - Wrapper command over `RigChainAuthoring` (`Model/Animation/RigChainAuthoring.cs`): pick an anchor bone (`head` or `torso`), pick a preset (*Flowing Scarf*, *Ponytail*, *Cape*, *Coat Tail*), and it spawns a pre-tuned `RigChain` with a tapered Bezier strip and matching shader — no stiffness/damping math required.

---

### Pillar F — Pose Presets, Retargeting & Motion Assistance
*Help non-animators get 80% of the way there in 10 seconds.*

- [ ] **F1. Built-In Pose Stamp Library** (`M`)
  - Reusable pose definitions keyed by canonical bone IDs + `Yaw`/`Lean`/`Twist`:
    - *Idle Neutral*, *Idle Ready*, *Run Contact*, *Run Pass*, *Run Up*, *Jump Rise*, *Fall*, *Dash Forward*, *Windup / Anticipation*, *Strike / Slash*, *Impact Recoil*, *Landing Squash*.
  - Clicking a stamp applies it to the current pose card as one undo step; slider blends `0..100%` toward the stamp.
- [ ] **F2. Pose Mirroring (`Flip L↔R`)** (`S`)
  - Swaps left/right canonical bone transforms (`armL↔armR`, `legL↔legR`, `shoulderL↔shoulderR`, `hipL↔hipR`) and negates `Yaw`/`Twist` so a 2-frame run cycle or alternating combo takes half the work.
- [ ] **F3. Auto-Breakdown / Inbetween Generator** (`M`)
  - Between Pose A and Pose B, 1-click **"Insert Breakdown"** creates a middle card with an adjustable bias slider (`25%` favor A / `50%` / `75%` favor B) plus optional **arc overshoot** so motion feels snappy instead of robotic.
- [ ] **F4. Quick Clip Recipes (Multi-Frame Starters)** (`S`)
  - "New Clip From Recipe": generates a starter 3- or 4-card clip (*Idle Bob (2f)*, *Run Loop (4f)*, *Quick Slash (3f: Windup → Strike+Smear → Recover)*, *Dash (2f)*) that the user immediately tweaks.

---

### Pillar G — Serialization, Versioning & Testing
*Keep everything rock-solid and backwards-compatible with UGC rigs.*

- [ ] **G1. `XifBinary` / `XifBinary.Rig` Extensions** (`M`)
  - Versioned binary serialization for `RigBridge`, `XifShapeMorph` keys, `XifClipMask`, and per-polygon shader overrides (if chosen over child sub-nodes).
  - Existing `.xif` / rig files load unchanged with defaults.
- [ ] **G2. Headless Unit & Visual Tests** (`M`)
  - Unit tests (`Tests/Animation/`) for:
    - `RigBodyAngle` math (yaw → shoulder/hip offset, depth, foreshortening, draw-order flip).
    - `RigBridge` vertex evaluation (4-corner torso, 2-bone limb tube).
    - `XifShapeMorph` key interpolation / stepped sampling.
    - Binary round-trip tests for all new modules.
  - Visual tests (`Tests/VisualTests/`) verifying GPU Bezier curves + render-graph shader layers + `xif_depth`/`xif_facing` uniforms + clip-masked child shapes.

---

## 5. Recommended Build Order (Agent-Friendly Slices)

Each phase delivers a standalone, usable upgrade you can test immediately in the animator before starting the next:

1. **Phase 1 — Shader-Textured Bezier Shapes (Immediate Visual Win)**
   - `D1` (Full render-graph shader browser in `XifEditorPanel`)
   - `D2` (`xif_depth`, `xif_facing`, `xif_bone_angle`, `xif_speed` uniforms in `XifDrawer`)
   - `D3` (Starter texturing layers: `cel_shade`, `depth_shade`, `rim_light`, `noise_grain`, `outline`)
   - `D4` (1-click shader swatches)
   - `C1` + `C2` + `C3` + `C5` (Mixed straight/curve edges, smooth/sharp toggle, quick primitives, shaded box preview)
2. **Phase 2 — Low-Tier Rig + 2.5D Body Angling (The Core Magic)**
   - `A1` (Starter character with canonical bone IDs)
   - `A2` + `A3` + `A5` (`RigBodyAngle` yaw/lean/twist/squash + on-canvas gizmo + auto draw-order flip)
   - `B1` (`RigBridge`: 4-corner torso bridge + 2-bone tapered limb tube)
   - `B3` (`XifClipMask`: color-inside-the-lines child shapes for visors/belts/stripes)
3. **Phase 3 — Framed Mode Workspace (Idiot-Proof UX)**
   - `E1` + `E2` + `E3` (Framed Mode toggle, visual Pose Strip with hold counts, simplified right panel)
   - `E4` (Silhouette check `B`, simplified onion skin, floor/plumb line)
   - `A4` (Target-first IK + 1-click bend flip + foot plant)
4. **Phase 4 — 2D Expressiveness & Presets (Polish & Speed)**
   - `B2` (Per-frame 2D shape nudge / morph)
   - `B5` (1-click velocity smear arc generator)
   - `F1` + `F2` + `F3` + `F4` (Pose stamps, L↔R mirror, auto-breakdown, clip recipes)
   - `E5` (1-click Cape/Hair/Scarf presets) + `A6` (Angle-triggered variant switching)

---

## 6. Guardrails for Agents Implementing Slices

- **Never fork the runtime format.** Everything authored in Framed Mode must live inside `RigPackage` / `Xif` and draw through `XifDrawer` → `GraphRunner`.
- **Keep Advanced / UGC Mode untouched.** Framed Mode is an alternative workspace and a set of additive `Xif` modules, not a replacement for skin meshes, cloth, or curves.
- **Follow existing ECS & shader conventions:**
  - Data-centric ECS patterns (`Docs/data-centric-ecs.md`), UI patterns (`Docs/ui-best-practices.md`), and code style (`Docs/code-style.md`).
  - Shader uniforms supplied by the drawer use the `xif_` prefix and are excluded from manual `XifShaderParams` editing.
  - Keep `ArtMesh` GPU-curved (`XifShapeKind.Curve` → `DrawCurveTriangles`) — never tessellate Bezier curves into dense CPU polylines when the GPU curve path works.
