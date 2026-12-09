# The 3-Doll Matryoshka ECS Spine

> Full architectural design & pseudocode specification for the Xanadu shader & rendering system (`XSlang/`, `Slang/`, `GpuBridge/`, `Rendering/`).
> Status: **Phase 6 — big-bang cutover in progress (§8)**. Phases 1–5 built the Spine beside the legacy path; §8 moves everything onto it and deletes the rest. No patchy transitions; free to break all previous conventions while reusing solid low-level pieces (`DeviceLayer`, `SlangNative`/`SlangCache`, `Spirv*` patchers, `XSlang` lexer/parser core).

---

## 1. The Core Axioms

1. **Everything on the GPU is either an Entity or a System.**
   - **Entities** are pure data: components, tags, pooled GPU handles, and links to other entities.
   - **Systems** are pure code: functions over a domain of entities (compute, layout, sim, mesh gen, vertex deformation, fragment shading, image ops).
   - **Fixed-function hardware circuits** are the only transitions between domains: `Launch`, `Raster`, and `Merge`.
2. **One bridge between CPU and GPU: `CPU ECS ↔ GpuBridge ↔ GPU ECS`.**
   - A dedicated, build-enforced C# project (`GpuBridge`) holds the *only* interface between Friflo (CPU ECS) and the Spine (GPU ECS): typed `Inbox<T>` and `Outbox<T>` channels.
   - CPU projects (`Logic`, `Screens`, `UI`, `Tools`) reference only `GpuBridge` — never `MoonWorks.Graphics`, `GraphRunner`, or pipelines.
   - `Rendering` references only `GpuBridge` and `SpinePlan` — never game/UI internals. No side channels, no `HostFills`/`CopyGraphSteps`/`CanvasStack` backdoors.

### The 3-Doll Matryoshka

```
Doll 1: World Entities (persistent & 1-frame)
  │  World Systems: Sim, 2D UI layout/input, 3D transforms/culling,
  │                 Dynamic Mesh Gen, General Compute, Surface Pixel ops
  ▼  [Launch]  (GPU-bucketed indirect / DGC / meshlet)
Doll 2: Geometry Rows (ephemeral vertices / meshlets + parent Doll 1 Entity e)
  │  Geometry Systems: deform (to 1f FrameSlice), skin, project, meshlet
  ▼  [Raster]  (triangles → 2×2 pixel quads + Doll 2 info/Varyings + Doll 1 Entity e)
Doll 3: Fragment Rows (ephemeral pixels + Doll 2 Geometry/Varyings + Doll 1 Entity e)
  │  Fragment Systems: frosted_glass, holo_panel, neon_button, pbr_metal...
  ▼  [Merge]   (blend / depth / stencil / MRT / SV_Depth / discard)
Surface Entities (Offscreen 1-frame / Multi-frame / FinalFrame Epochs)
```

### Locked Decisions
- **Single ECS World:** 2D (`Ui2D`) and 3D (`Spatial3D`) are tags/components in one world.
- **Full Doll Ancestry:** Every Doll 3 fragment automatically knows **both** its Doll 2 origin (meshlet/primitive ID, `frontFacing`, interpolated `Varyings`) **and** its Doll 1 parent `Entity e` (for reading components, `MaterialRef`, and linked Surface/Buffer handles) — no manual ID smuggling in varyings.
- **Disk Loading:** Follows the same `Storage → Serialisation → CPU ECS → GpuBridge` path — loaded meshes, textures, fonts, and level data upload into pinned multi-frame `Buffer`/`Surface` slots and arrive in GPU ECS as typed Inbox rows/handles.
- **Surfaces & Buffers as Entities:** Pre-declared pooled slots (`1-frame` transient or `multi-frame` kept, plus optional `History` double-buffering and `Cached` dirty-bit elision). 1-frame data uses a single GPU **Bump Arena (`FrameSlice<T>`)**.
- **Fragment Binding:** Typed per-shader component on the entity by default, plus optional `MaterialRef` link to a shared Material entity.
- **Pass Ordering & Wall #1:** Automatic topological sort of Surfaces from `Target` / `Reads` links; mid-pass `FinalFrame` reads (`ReadsBackdrop` / `sampleScreen`) split `FinalFrame` into **Pass Epochs** (`@0 → Backdrop Mip Snapshot → @1` with `LoadOp.Load`).
- **MSAA & Depth:** `samples` (`1` or `4`) is a property on a `Surface` entity (toggled by user MSAA setting on `FinalFrame`). At `1×`, depth is directly sampleable; at `4×`, a 1× depth-only pass runs *only* if an active system reads depth.
- **GPU-Driven Dispatch:** `Opaque` draws bucket by `(TargetSet, ShaderId)`; `Ordered` / `Translucent` / `Stencil` draws sort by `(TargetSet, DrawOrder)` and switch pipelines in exact order via **DGC (`VK_EXT_device_generated_commands`)**.

---

## 2. Pseudocode — XSlang Authoring

### 2.1 Decoupled Fragment Shaders (Doll 3)

A fragment file knows **nothing** about UI layout, 3D cameras, or render passes. It declares its parameter component and shades pixels of any entity wearing it (directly or via `MaterialRef`).

```slang
// frosted_glass.xs
component FrostedGlass {
    float blurLod;
    float4 tint;
    float cornerRadius;
}

// `reads backdrop` tells the Spine this fragment triggers a Pass Epoch snapshot
// of whatever was drawn to its target Surface behind it.
system frosted_glass
    each fragment px of entity e (in FrostedGlass g)
    reads backdrop
{
    float mask = roundedRectSdf(px.local, px.rectSize, g.cornerRadius);
    if (mask <= 0.0) discard;

    float3 behind = backdrop.sampleLod(px.screenUv, g.blurLod).rgb;
    float4 col = float4(lerp(behind, g.tint.rgb, g.tint.a), mask);
    merge col into e.target with blend mix;
}
```

```slang
// holo_panel.xs — samples any linked Surface entity (e.g. a 3D UI panel texture)
component HoloPanel {
    Entity surface;     // link to a Surface entity (bindless handle)
    float scanlineAmt;
}

system holo_panel
    each fragment px of entity e (in HoloPanel h)
{
    float4 ui = sampleSurface(h.surface, px.uv);
    float scan = 0.92 + 0.08 * sin(px.uv.y * 400.0 + time * 6.0);
    merge float4(ui.rgb * scan, ui.a) into e.target with blend premultiplied;
}
```

```slang
// ghost_torus.xs — MRT example: one fragment merging into 2 Surfaces at once
component GhostTorus {
    Entity motionSurface;
    float4 baseColour;
}

system ghost_torus
    each fragment px of entity e (in GhostTorus t)
{
    float4 lit = shadePbr(px.worldPos, px.normal, t.baseColour);
    float2 vel = computeMotion(e, px.worldPos);
    merge lit into e.target;                 // color target 0
    merge vel into t.motionSurface;          // color target 1 (MRT)
}
```

### 2.2 Geometry & Dynamic Mesh Gen (Doll 2)

Deformers write to a 1-frame `FrameSlice<Vertex>` (avoiding $V \times F$ pipeline explosion), OR meshlet systems stream straight into `Raster` with explicit **Varyings**:

```slang
// wave_deform.xs — Doll 2 compute deformer (composes with ANY fragment shader)
component WaveDeform { float amp; float freq; }

system wave_deform
    each entity e (in MeshRef src, in WaveDeform w, out DynamicMesh dst)
{
    // Allocates variable-sized 1-frame vertex slice via 1 atomicAdd on the Bump Arena
    FrameSlice<Vertex> verts = frameArena.alloc<Vertex>(src.vertexCount);
    for (uint i = 0; i < src.vertexCount; i++) {
        Vertex v = src.vertex(i);
        v.pos.y += sin(v.pos.x * w.freq + time) * w.amp;
        verts[i] = v;
    }
    dst = DynamicMesh(verts, src.indices);
}
```

```slang
// ribbon_meshlet.xs — Task + Meshlet Doll 2 feeding Raster directly with Varyings
struct RibbonVarying {
    float2 uv;
    float3 worldPos;
    float3 normal;
}

system ribbon_gen
    each meshlet m (64 corners, 96 triangles) of entity e (in Ribbon r)
    emits RibbonVarying
{
    // procedural geometry directly in mesh shader; hands RibbonVarying + e to Doll 3
    m.setCorner(k, clipPos, RibbonVarying(uv, worldPos, normal));
    raster m;
}
```

### 2.3 A Whole 3D UI + 2D HUD Scene (Doll 1)

Everything is an Entity or a System. No `[View]`, no `[Shared]`, no `graph()`:

```slang
// spatial_menu.xs
inbox PointerInput pointer;        // CPU ECS -> GPU ECS
inbox MenuState menuIn;            // CPU ECS -> GPU ECS
outbox UiClick clicks;             // GPU ECS -> CPU ECS

// Pooled resource declarations (pre-declared VRAM budgets)
pool Surface panelSurfaces[8]  { format: rgba16f, size: (1024, 512), depthStencil: true, life: multi_frame };
pool Surface backdropMips[2]   { format: rgba16f, size: screen, mips: 7, life: one_frame };
pool Buffer  trailSlots[64]    { type: float4[64], life: multi_frame, history: true };

// Built-in entity always available: `FinalFrame` (Surface entity, samples driven by MSAA setting)

system setup_menu once
{
    // 1. Spawn a Surface entity for the 3D UI panel
    let panelSurf = spawn;
    add panelSurfaces.claim() to panelSurf;

    // 2. Spawn a shared Material entity for 50 buttons
    let btnMat = spawn;
    add FrostedGlass(blurLod: 3.0, tint: float4(0.1, 0.2, 0.4, 0.35), cornerRadius: 12.0) to btnMat;

    // 3. Spawn 2D UI buttons targeting `panelSurf`
    for (uint i = 0; i < 6; i++) {
        let btn = spawn;
        add Ui2D(rect: ...) to btn;
        add Target(panelSurf) to btn;
        add MaterialRef(btnMat) to btn;
    }

    // 4. Spawn a 3D panel entity targeting `FinalFrame`, reading `panelSurf`
    let panel3D = spawn;
    add Spatial3D(transform: ...) to panel3D;
    add QuadMesh() to panel3D;
    add Target(FinalFrame) to panel3D;
    add Reads(panelSurf) to panel3D;           // Spine automatically runs panelSurf BEFORE FinalFrame
    add HoloPanel(surface: panelSurf, scanlineAmt: 0.4) to panel3D;
}

// Workgroup-cooperative Doll 1 compute still works natively:
system ui_layout_fast
    when rowCount <= 512
    groups 1 of 512
{
    groupshared float4 scratch[512];
    // ... layout + prefix scan + hit-test in groupshared, emits clicks to outbox ...
}

// Surface Pixel System (e.g. mip chain on a single multi-mip Surface entity):
system build_backdrop_mips
    repeat m < 6
    each pixel px in backdropSurf.mip[m + 1]
{
    px.value = jimenezDownsample(backdropSurf.mip[m], px.at);
}
```

### 2.4 Live Libraries & Custom Widgets (Same Language, Zero Boilerplate)

A **Live Library** (`ui2d`, `ui3d`, or any user-made widget like `health_bar`) is written in the **exact same XSlang** — no separate `[Block]`/`[Schedule]` dialect. Importing a module (`use ui3d;`) automatically registers its Systems and default Fragment shaders on the Spine, and exposes its Components and `spawn` helpers.

```slang
// ── Consumer: spawning a 3D UI box in ~10 lines ───────────────────────────
use ui3d;
use health_bar;          // custom widget module from another file
use holo_panel;          // custom fragment shader

system setup once
{
    // Override only the fragment slots you care about; everything else uses ui3d defaults
    let theme = ui3d.theme(panel: HoloPanel(scanlineAmt: 0.4));

    // Shape, parent (defaults to world root / FinalFrame), and theme (defaults to ui3d.defaultTheme)
    let box = ui3d.box(
        shape:  RoundedBox(1.6, 0.9, 0.04),
        at:     float3(0, 1.5, -2.0),
        theme:  theme
    );

    let playBtn = ui3d.button(parent: box, label: "PLAY");             // uses theme's default button shader
    let hp      = health_bar.spawn(parent: box, value: 0.85);          // custom widget, works inside 3D UI too
    add GoldLeaf(shimmer: 1.2) to playBtn;                             // per-widget fragment override
}
```

```slang
// ── Authoring a reusable custom widget (`health_bar.xs`) ──────────────────
module health_bar;
use ui2d;

public component HealthBar { float value; float4 fill; }

// Default visual (Doll 3) — consumers can override per-entity or via theme
system health_bar_look
    each fragment px of entity e (in HealthBar bar)
{
    float filled = step(px.uv.x, bar.value);
    merge lerp(float4(0.1, 0.1, 0.12, 0.9), bar.fill, filled) into e.target with blend mix;
}

// Convenient public entry point: creates the entity with defaults and returns its handle
public Entity spawn(Entity parent = ui2d.root, float value = 1.0, float4 fill = float4(0.2, 0.9, 0.4, 1.0))
{
    let e = ui2d.widget(parent: parent, size: float2(220, 24));
    add HealthBar(value: value, fill: fill) to e;
    return e;
}
```

- **Zero special widget API:** A custom widget is just a module with a `public component`, a default Doll-3 fragment system (and optional Doll-1 behavior system), and a `public Entity spawn(...)` helper with default arguments.
- **Hot-reloadable ("live"):** Because modules compile through the same `XSlang` front end and `SpinePlan` dependency graph, editing `health_bar.xs` or `ui3d` recompiles only the affected entries in `SlangCache` and updates every consumer immediately.
- **Theme fallback resolution:** When Doll 3 resolves a widget's fragment shader, precedence is: **explicit component on entity → entity's `MaterialRef` → parent/UI `Theme` slot → module default**.

### 2.5 File-Keeping: Separating Systems from Fragments

Because **Systems (Doll 1 World/Compute + Doll 2 Geometry/Meshlets)** and **Fragments / Looks (Doll 3 Fragment)** are architecturally decoupled on the Spine, they must be kept conceptually and physically separate on disk — never mashed into monolithic per-feature shader files:

```text
Assets/Shaders/Spine/
  Systems/          # Doll 1 (simulation, layout, picking, cloth, spawning) & Doll 2 (meshlets)
    ui2d.xs
    ui3d.xs
    backdrop_mips.xs
    Engine/
      canvas.xs
      particles.xs
      rig.xs
      timeline.xs
  Fragments/        # Doll 3 (materials, surface looks, widget shading — pure pixel appearance)
    frosted_glass.xs
    holo_panel.xs
    Engine/
      canvas.frag.xs
      particles.frag.xs
      rig.frag.xs
      timeline.frag.xs
```

- **Why keep them separate:**
  - **Reuse & swapping:** Any Doll 3 fragment (`Fragments/frosted_glass.xs`, `Fragments/holo_panel.xs`) can be attached to any Doll 1/2 entity via component, `MaterialRef`, or `Theme` without dragging in or duplicating simulation/meshlet code.
  - **Hot-reload isolation:** Editing a file in `Fragments/` only invalidates Doll 3 SPIR-V entries in `SlangCache` and rebuilds graphics pipelines — Doll 1 compute systems and GPU World state stay untouched.
  - **Clear mental model for tooling & authors:** `Systems/` answers *"what exists, how it moves, and what geometry it emits"* (Dolls 1 & 2); `Fragments/` answers *"what pixels it paints"* (Doll 3). Shared data contracts (`component`, `tag`, `struct`) live in the owning `Systems/` module and are imported via `use` by `Fragments/`.

---

## 3. Pseudocode — `GpuBridge` (Separate C# Project)

The **only** contract between Friflo (CPU ECS) and the Spine (GPU ECS). Zero `MoonWorks` or `Slang` references.

```csharp
namespace Xanadu.GpuBridge;

/// Typed channel descriptor: CPU ECS writes rows in, GPU ECS reads as an Inbox entity.
public readonly record struct InboxId<T>(string Name) where T : unmanaged;

/// Typed channel descriptor: GPU ECS emits rows, CPU ECS drains after fence completion.
public readonly record struct OutboxId<T>(string Name) where T : unmanaged;

/// The sole interface CPU-side systems (UI, Logic, Screens, Tools) can see.
public interface IGpuBridge
{
    // CPU ECS -> GPU ECS (staged for the upcoming frame)
    Span<T> WriteInbox<T>(InboxId<T> id, int count) where T : unmanaged;
    void SetScalar<T>(string name, in T value) where T : unmanaged;
    void SetTexture(string name, int layer, ReadOnlySpan<byte> pixels, int width, int height);

    // GPU ECS -> CPU ECS (drained from the newest completed GPU fence)
    ReadOnlySpan<T> ReadOutbox<T>(OutboxId<T> id) where T : unmanaged;

    // Frame-level settings that live on built-in Spine entities (e.g. FinalFrame.samples)
    int FinalFrameSamples { get; set; } // 1 or 4 (user MSAA toggle)
}

/// Internal side consumed ONLY by Rendering's SpineRunner.
public interface IGpuBridgeBackend
{
    IReadOnlyList<StagedInbox> TakeStagedInboxes();
    void PublishOutbox(string name, ReadOnlySpan<byte> bytes, int count);
}
```

---

## 4. Pseudocode — Compiler & `SpinePlan` IR (`XSlang/` → `Slang/`)

No `StackLowering` regexes. No `XsAccess.Reordered` double-lowering. No `StackBuild.Schedule`. No duplicate single/batch wrappers.

```csharp
namespace XSlang.Compiler;

// 1. FRONT END (XSlang — zero Xanadu references)
//    Compile mode skips editor-only Bodies/Fade/Paint layers.
CompileResult CompileFrontEnd(SourceFile[] files)
{
    var analysis = Analysis.Compile(files); // Lex -> Parse -> Resolve -> Lint ONLY
    if (analysis.HasErrors) return CompileResult.Fail(analysis.Problems);
    return CompileResult.Ok(SpineIrBuilder.Build(analysis));
}

// 2. SPINE IR -> SLANG -> SPIR-V -> SPINE PLAN (one pass, unified batch codegen)
SpinePlan CompileSpine(SpineIr ir, SlangCache cache)
{
    // A. Emit unified Slang modules directly from typed IR (no regex Rewrite pass!):
    //    - Shared ABI header (world BDA pointers, bindless texture table, frame arena ptr)
    //    - Doll 1 compute entries (entity / workgroup / pixel / indirect)
    //    - Doll 2 geometry entries (compute deformers + task/meshlet stages + Varying structs)
    //    - Doll 3 fragment entries (one entry per fragment system, reading parent Entity e + Varying)
    var entries = SlangCodegen.EmitAll(ir);

    // B. Batch compile all entries through SlangNative + SlangCache (one codegen path, always batched)
    CompiledEntry[] spirv = SlangBatch.CompileAll(entries, cache);

    // C. SPIR-V reflection & patching (reuses existing SpirvBindings, SpirvListAccess, SpirvAlignment, SpirvCoherence):
    //    - Extract true read/write sets per system directly from SPIR-V (no re-lowering!)
    //    - Patch BDA alignment, coherence, and canonical bindless/global bindings
    AccessTable access = SpirvAccess.Inspect(spirv);

    // D. Order Doll 1 systems & build Surface dependency template (topological sort, once!)
    //    - No re-parsing or re-lowering: ordering operates directly on SpineIr + AccessTable
    Doll1Step[] orderedDoll1 = SpineOrder.Sort(ir.Doll1Systems, access);
    ShaderRegistry shaders   = ShaderRegistry.Build(ir.GeometrySystems, ir.FragmentSystems, spirv);

    // E. Emit pure serializable data plan (no references to source text or AST)
    return new SpinePlan(
        Inboxes:       ir.Inboxes,
        Outboxes:      ir.Outboxes,
        SurfacePools:  ir.SurfacePools,
        BufferPools:   ir.BufferPools,
        FrameArenaBytes: ir.FrameArenaBytes,
        Doll1Steps:    orderedDoll1,
        Shaders:       shaders,
        CachedGroups:  CacheDeps.Build(orderedDoll1, access)
    );
}
```

---

## 5. Pseudocode — Single `SpineRunner` (`Rendering/`)

Replaces all 5 `GraphRunner` modes (`Prelude`, `MidFrame`, `DrawExits`, `RunHosted`, `RunHostedPixels`), `WorldFrame`, `CopyGraphSteps`, `MaterialViews`, and `ScreenMipStack` with **one** frame loop.

```csharp
namespace Xanadu.Rendering.Spine;

public sealed class SpineRunner
{
    readonly GraphicsDevice _device;
    readonly DeviceLayer    _layer;        // BDA, bindless set 4, DGC, pipeline disk cache
    readonly SpinePlan      _plan;
    readonly SpinePools     _pools;        // Surface pools, multi-frame buffer pools, 1f Bump Arena
    readonly ReadbackRing   _outboxes;     // 4-frame async download ring
    readonly IGpuBridgeBackend _bridge;

    public void RunFrame(CommandBuffer cmd, Texture swapchainTarget, uint frameIndex, DebugStepCut? cut = null)
    {
        // ── 0. DRAIN COMPLETED OUTBOXES (CPU ECS gets last finished frame's GPU outputs) ──
        _outboxes.DrainCompleted(_finishedFences.Newest, _bridge);

        // ── 1. BEGIN FRAME: UPLOAD INBOXES, FLIP HISTORY, RESET 1-FRAME ARENA ──
        _pools.ResetFrameArena(cmd);                 // 1-frame bump arena offset = 0
        _pools.FlipHistorySlots();                   // O(1) swap of (current, previous) handles
        _pools.UploadInboxes(cmd, _bridge.TakeStagedInboxes());
        _pools.BindFinalFrame(swapchainTarget, samples: _bridge.FinalFrameSamples);

        int stepId = 0;

        // ── 2. DOLL 1: WORLD SYSTEMS (Sim, 2D UI, 3D, Dynamic Mesh Gen, Compute Deform) ──
        foreach (Doll1Step step in _plan.Doll1Steps)
        {
            if (cut is { } c && stepId > c.StopAtStep) break;
            if (!step.EvaluateWhen(_pools.Scalars)) continue;
            if (step.WritesOnlyCached && !_pools.IsDirty(step.CachedGroup)) continue;

            for (int r = 0; r < step.RepeatCount(_pools.Scalars); r++)
            {
                if (!step.EvaluateRoundWhen(r, _pools.Scalars)) continue;
                DispatchComputeOrIndirect(cmd, step, r, _pools.GlobalBdaHeader);
                _layer.MemoryBarrier(cmd);           // or fine-grained barrier from access edges
            }

            if (cut?.WatchStep == stepId) CopyWatchTarget(cmd, cut.WatchResource);
            stepId++;
        }

        // ── 3. GPU-DRIVEN DRAW PREPARATION (Sort, Bucket, Emit DGC Streams) ──
        //   - Opaque draws:  sorted by (TargetSet, ShaderId)  -> max batching
        //   - Ordered/Trans/Stencil: sorted by (TargetSet, DrawOrder) -> exact order DGC
        //   - Splits any Surface with `ReadsBackdrop` drawables into Pass Epochs (@0, @1, ...)
        DispatchGpuDrawPrep(cmd, _pools.WorldEntities, _pools.DgcCommandBuffers);

        // ── 4. TOPO-ORDERED SURFACE PASSES (Offscreen -> Epochs -> FinalFrame) ──
        //   Surface pass order comes from active Target/Reads links (cached unless links changed).
        foreach (SurfacePass pass in _pools.ActiveSurfacePasses)
        {
            if (cut is { } c && stepId > c.StopAtStep) break;

            // Optional 1x depth pre-pass ONLY when FinalFrame is 4x MSAA AND a shader reads depth
            if (pass.NeedsMsaaDepthCopy)
                RunDepthOnlyPass1x(cmd, pass);

            // Render pass: LoadOp.Clear on Epoch 0, LoadOp.Load on Epoch >= 1 (keeps pixels + depth)
            using (var rp = cmd.BeginRenderPass(pass.ColorTargets, pass.DepthStencil, pass.LoadOp))
            {
                // Executes Launch -> Doll 2 (Vertex/Meshlet) -> Raster -> Doll 3 (Fragment) -> Merge
                // in one GPU-driven DGC submission per bucket/ordered stream:
                _layer.GenerateDraw(cmd, pass.OpaqueDgcBuffer, pass.PipelineSet);
                _layer.GenerateDraw(cmd, pass.OrderedDgcBuffer, pass.PipelineSet);
            }

            // If next epoch of this Surface needs a backdrop snapshot, run resolve + mip pyramid now
            if (pass.TriggersBackdropSnapshot)
                RunBackdropMipPyramid(cmd, pass.SourceSurface, pass.BackdropMipSurface);

            // Any Surface Pixel Systems (blur, post, copy) whose inputs just finished
            foreach (PixelOp op in pass.PostPixelOps)
                DispatchPixelOp(cmd, op);

            if (cut?.WatchStep == stepId) CopyWatchTarget(cmd, cut.WatchResource);
            stepId++;
        }

        // ── 5. ENQUEUE OUTBOX READBACKS INTO 4-FRAME RING ──
        _outboxes.CopyOutboxes(cmd, _pools.OutboxBuffers, frameIndex);
    }
}
```

---

## 6. Reuse vs Delete Checklist

| Keep & Reuse | Delete / Replace |
|---|---|
| `DeviceLayer` (BDA, bindless set 4, DGC, disk cache) | `StackLowering` (10-pass regex chain) |
| `SlangNative`, `SlangBatch`, `SlangCache`, `SlangModules` | `StackBuild.Schedule` (legacy `build()`/`graph()` text parser) |
| `SpirvBindings`, `SpirvListAccess`, `SpirvAlignment`, `SpirvCoherence` | `XsAccess.Reordered` (full re-lowering loop) |
| `XSlang` `Lexer`, `Parser`, `Analysis` ECS core | Duplicate single-vs-batched wrappers (`WrapPass`, `WrapDrawVertex`, `WrapPixels`, `MeshDrawWrap.Wrap`) |
| `GraphReports` 4-frame readback ring concept | `GraphRunner`'s 5 divergent modes, `WorldFrame` string splicing, `CopyGraphSteps` runtime Slang codegen, `MaterialViews`, `HostFills`, `ScreenMipStack` |
| `xanadu.*` plain math/noise/sdf/colour `.slang` library | Regex-injected `WatchNodes` / `XsFixtures` text surgery |

---

## 7. Implementation Handoff & Gotchas (For a Fresh Context)

Everything below was verified against the live codebase (204 `.xs` stacks, `XSlang/`, `Slang/`, `Rendering/`) so you don't have to rediscover it.

### 7.1 Hardware & SDL_GPU / Vulkan Realities
1. **8-resource stage cap (`SlangShaders.MaxStageBuffers = 8`, `EffectCompute.MaxReadWrite = 8`):**
   Never bind entity buffers or Surface textures as individual descriptor slots. Keep **BDA buffer device addresses** (via `ListReach` uniform slot 3 / global header) and **bindless texture set 4** (`Spine/Device/DeviceLayer.cs`).
2. **`DeviceLayer` native protocol (`Spine/Device/DeviceLayer.cs` + `HostCore/Native`):**
   `VK_LAYER_XANADU_device` (`libxanadu_device.so`) provides BDA addresses, bindless set 4, `VK_EXT_device_generated_commands` (`Generate`/`GenerateDraw`), memory barriers, and pipeline disk caching. Currently commands are smuggled via `CommandBuffer.InsertDebugLabel("xdv:...")` and `CacheNext`/`Naming` use thread-local state — preserve that contract unless updating the native layer alongside it.
3. **DGC layout uniformity:**
   Every graphics or compute pipeline invoked inside one `GenerateDraw` / `Generate` DGC `PipelineSet` must share an identical descriptor & uniform buffer layout (same `NumUniformBuffers`, same global BDA + bindless sets).
4. **Triangle-only rasterizer:**
   The entire repo uses `PrimitiveType.TriangleList` everywhere (`Rendering/CanvasEffect.cs`). There are no `LineList` or `TriangleStrip` pipelines; quads, grids, and curves are triangle-expanded in Doll 2 (`Lines` is only `CCW_Wireframe` for the IDE).
5. **Hardware derivatives (`fwidth`/`ddx`/`ddy`) & `SV_IsFrontFace`:**
   `Engine/canvas/draws.xs` (Loop–Blinn curves) and `Engine/rig/draw.xs` (mask clipping) require hardware barycentric interpolation and derivatives on Doll 2 → Doll 3 Varyings; derivatives must stay in uniform control flow before early branches/discards.

### 7.2 Load-Bearing Features Confirmed Across All 204 `.xs` Stacks (Do Not Drop)
- **MRT (`0..4` color Surfaces + optional `DepthStencil` Surface):** active in `Misc/ghost_trail/build.xs` (2 color targets) and `Engine/canvas/draws.xs` (`0` color targets for depth-only prepass).
- **First-class shared Depth/Stencil Surface + `SV_Depth` + `discard`:** active in `Misc/ui_wall/materials.xs` (`wallDepth` written by `boxQuads`, then read-only depth-tested by 5 blended meshlet passes after compute `boxShade`), plus `StencilMode` (`Volume`, `Equal`, `NotEqual`, `Clear`).
- **Workgroup-cooperative Doll 1 compute (`groupshared`, `GroupMemoryBarrierWithGroupSync`, `globallycoherent`):** active in `Engine/canvas/layout_fast.xs` (~32 KB `groupshared` single-workgroup UI layout), `Engine/rig/weigh.xs`, `cloth.xs`, `Library/xanadu/sort.slang`, `bvh.slang`.
- **GPU-indirect dispatch & `when`/`repeat` control flow:** active in `Engine/canvas/layout.xs`, `expand.xs`, `Misc/ui_wall/layout.xs`, `materials.xs`, `Engine/particles/particles.xs`.
- **Subresource Surface views (`mips`, `layers`), `History` swap, `Cached` dirty-bit pass elision:** active in `Engine/canvas/draws.xs` (`glyphPages` array), `Engine/screen_mips/screen_mips.xs` (6-mip blur pyramid), `Misc/ghost_trail/build.xs` (`[History]` + `[Cached]`), `Misc/ui_wall/tree.xs` (`[Cached]`).
- **4-frame async GPU→CPU Outbox readback (`GraphReports`):** active in `Engine/timeline/pick.xs`, `Engine/rig/cloth.xs`, `Misc/ui_wall/walk.xs`, `Editor/probe_lanes`, `Editor/image_view`.
- **IDE instrumentation:** `VALUE`/`COST`/`UB` maps (need cross-frame atomic min/max buffer + `cycleCount()`), `GraphCut` deterministic `stepId` stopping, and post-step watch copy into a watched Surface entity.

### 7.3 Existing Bugs to Avoid Carrying Over
- `XSlang/Analysis/Rules/Rule.cs:33` — `Declared(name)` calls `GetComponent<Parsed>()` on `ComponentIndex<Named, string>` without checking `HasComponent<Parsed>()` (crashes when a local/param shares a name with a checked declaration).
- `XSlang/Analysis/Resolving.cs:197` — `>>=` missed by `ReadAccess` because `Lexer.Pairs` splits `>>` for nested generics.
- `XSlang/Analysis/Reading.cs:64` & `Bodies.cs:337` — `Declares` links to the *first* matching token in span (can misbind to an attribute/type/system name instead of the declared identifier).
- `Rendering/Passes/GraphCut.cs` + `GraphRunner.cs` — single reused `_nodes` list aliased across `PreludeRun`s; `ImageAliasing.FirstUse` indices break when `GraphCut` filters/reorders nodes.
- `Rendering/CanvasEffect.cs` — `_exitPipelines` and `_depthPipelines` cache keys omit target/depth `TextureFormat`.
- `Rendering/Passes/GraphRunner.cs` — `_reported` never removes forgotten materials; `CopyGraphSteps` caches are unbounded.

### 7.4 Repo Build Rules to Respect (`agents.md`)
- **400-line C# file cap** (`Directory.Build.targets`, `XAN0400`): never add to or raise `LineCap.txt`; split real types cleanly.
- **`XSlang/` must never reference `Xanadu.*`** (`XAN0500`), and **`GpuBridge/` must never reference `MoonWorks` or `Slang`**.
- **Disk I/O banned** outside `Storage` (`BannedSymbols.Io.txt`).
- **No tests pinned to specific shader files** (`agents.md`): test compiler/IR/runtime on inline snippets, plus folder-wide compile sweeps.

### 7.5 Suggested Build Order
1. **Phase 1 — `GpuBridge` project:** create `GpuBridge.csproj` with typed `InboxId<T>`, `OutboxId<T>`, `IGpuBridge`, `IGpuBridgeBackend` and enforce its project reference boundaries in `Directory.Build.targets`.
2. **Phase 2 — `XSlang` compiler mode + `SpineIr`:** split `Analysis.Compile` from editor `Fade`/`Paint`, fix the 3 `Analysis` bugs in §7.3, add `module`/`use`/Doll-2/Doll-3/pool syntax and lower directly to `SpineIr`.
3. **Phase 3 — Unified Slang codegen & `SpinePlan`:** replace `StackLowering`, `StackBuild.Schedule`, `XsAccess.Reordered`, and duplicate single/batch wrappers with one batched Slang emitter + `SpirvAccess` + `SpinePlan`.
4. **Phase 4 — `SpineRunner` & `SpinePools`:** implement the single frame loop (1-frame Bump Arena, Surface/Buffer pools with `mips`/`layers`/`History`/`Cached`, GPU draw bucketing + DGC, topo-ordered Surface passes + Pass Epochs, 4-frame Outbox ring) reusing `DeviceLayer` and `SlangNative`/`SlangCache`/`Spirv*`.
5. **Phase 5 — Live Libs & Cutover:** write `ui2d`, `ui3d`, and core fragments in XSlang, wire CPU ECS exclusively through `GpuBridge`, and delete `GraphRunner`, `WorldFrame`, `CopyGraphSteps`, `MaterialViews`, `HostFills`, `ScreenMipStack`, and legacy `Slang/` lowerings.

---

## 8. Phase 6 — Big-Bang Cutover (everything in XSlang, everything on the Spine)

**State at the start of Phase 6.** The Spine (GpuBridge, SpineIr, SpinePlan, SpineRunner, pools, DGC, epochs,
stencil, outbox ring) runs only inside SpineLab. The live frame is still `CanvasRenderer` → `GraphRunner` →
`CanvasStack` / `CanvasParticles` / `DrawPass`. The `Spine/…/engine/*.xs` files from Phase 5 are **stand-ins**, not
ports (canvas 98 lines against 2028, rig 91 against 2254). Only the screen mip pyramid is cut over.

**Rules for this phase.**
- Everything is XSlang, compiled by `SpineModules` → `SpineBackend`, run by `SpineRunner.RunFrame`. No shader goes
  through `StackLowering`/`StackBuild`, and no frame work goes through `GraphRunner`, not even for a while.
- ~~No staged or hybrid frame~~ **Staged, decided 2026-12-09:** the canvas and engine switch onto `ISpineWorld` first,
  stacks not yet ported keep the old path meanwhile, and the old path is deleted when the last one has moved (§8.6).
- Follow §1–§2 as written: UI rows, canvas items, particles and materials are **GPU-world entities** with
  components; layout, expansion and simulation are Doll 1 systems; geometry is Doll 2; looks are Doll 3 fragments
  in `Fragments/`.
- **No gluing the old paradigm on.** The Spine does not learn `block`, `image`, `resource`, `query`, host-written
  `[Host] list`s, `each k given by host` draws or `LayoutRows`-style column bundles. Old engine code is not wrapped
  or pointed at entity columns: it is rewritten as entities and systems.
- Only **pure function libraries** are imported as Slang (`xanadu.math`, `sdf`/`shape`, `colour`, `curve`, `noise`,
  `ease` …, §6). `ui.layout`, `ui.kit*`, `xanadu.store` and the other stack-shaped libraries are replaced by Spine
  modules (`ui2d`, `ui3d`, …).
- A system may declare **system-local lists** (`list T name[cap];` inside its body: a GPU buffer it owns, readable by
  later systems as `system.name`) where they pay for themselves, e.g. per-level parent lists for layout or expansion
  chunks. They are an optimisation inside a system, never a channel between CPU and GPU (that is `GpuBridge` only).
- Counts and conditions (`each i < n`, `repeat`, `when`) are evaluated **on the GPU** from world state: the runner
  dispatches indirect and never decides on the CPU which systems a frame needs (agents.md, "the GPU is the sandbox").

### 8.1 Spine language & compiler (`XSlang/`, `Slang/Spine/`)
- [x] **Pure library imports:** `import xanadu.math;` etc. are hoisted; `SpineLibrary` writes the modules the imports
      reach (`__exported` ones too), arrow bodies lowered, into a content-named folder for `-I`. The old paradigm is
      refused: `stage`, `store`, `sort`, `bvh`, `text` (host `[Global]` font buffers) and whatever reaches them.
      `xanadu.pixel` is the stage's binding-free half (Canvas, ItemInput, `shading`, `time`/`dt`/`beat`/`unit`); a plan
      reaching it sets its clock on every entry (`_spineEnter`, the frame carries `beat`) and gives fragments
      `itemInput(px, colour, unit)`. `import xanadu.art;` is every pure module at once (shapes, lines, patterns,
      gradients, noise, curves, colour/paint, ease/anim, steps, looks, flare, beams, filter + `IPicture`, tonemap, 3D).
- [x] **World scale:** a presence bitset per kind (no 64-kind cap; set/cleared atomically); columns sized by the
      plan's entities (`SpineIr.WorldEntities`, 65536) times the stride Slang's pointers really use, read from the
      layout probe's SPIR-V (`SpirvLayouts`; reflection of a structured buffer reports std430 and is wrong).
      Scalars (`uniform`) sit in one block at their SPIR-V offsets, defaults set by the init pass.
- [x] **CPU entities arrive through inboxes:** ids `[0, cpuEntities)` are reserved for entities the CPU ECS
      mirrors (`IGpuBridge.CpuEntities`, GPU-visible `rows.count`); it sends only changed rows (`inbox UiRowUpdate uiRows;`
      in `ui2d`), and `ui2d_ingest` applies them with `add`/`remove`/`despawn`. GPU `spawn` allocates above the reserved range.
- [x] **GPU-evaluated dispatch:** every step whose count, `repeat` or `when` isn't a literal gets a generated
      args entry that writes its indirect dispatch (0 groups when `when` fails or the round is past the count);
      `each entity` counts the world's live ids on the GPU.
- [x] **System-local lists:** `list T name[cap];` inside a system body, hoisted to a BDA slot owned by that system.
- [x] **Entity draws:** a Doll 1 system writes an entity's primitives to a `FrameSlice` and `add DynamicMesh(rows) to e;`
      (built-in component). A Doll 2 **corner system** (`each corner c < 6 of Bar b of entity e (in Look l)`) is a
      vertex stage placing `c.index` of primitive `b` with `c.place(…)`; DrawPrep emits one instanced draw an entity
      (first instance = the entity, an instance a primitive, pipeline = vertex source × fragments + fragment). A
      fragment-only entity draws one quad over its built-in `DrawRect` (x, y, w, h in target pixels; vertex source 0; `px.local` from its centre).
      **No geometry, no draw:** an entity with no `DynamicMesh`, meshlet or `DrawRect` covers no pixels. There is no
      full-target default; a backdrop gives itself a `DrawRect` the size of its target. A fragment reads its own primitive with `mesh.at<Bar>(px.primId)`. The streams are sorted on the GPU
      (bitonic, a workgroup a stream): ordered by `DrawOrder`, opaque by pipeline then front to back. `out` columns on
      an entity system add the component.
- [x] **Bindless everything:** textures and glyph pages are bindless indices carried in components (set-4
      binding 3 `Texture2DArray` in `device_layer.c`/`DeviceLayer`/`SpineAbi`, `sampleTexture`/`sampleTextureArray`,
      `IGpuBridge.TextureIndex` published by `SpinePools` + `BindlessReady` across all layers). No 8-slot runs.
- [x] **Instrumentation:** `DebugStepCut` stop/watch per step, plus typed `SpineInstrumentation` VALUE/COST maps
      on Doll 3 fragments (`xanaduRanges` outbox + `xanaduRangesRoll` step, `OpReadClockKHR` cycle clock, viridis/RGB/inferno).

### 8.2 Engine systems as real ports (`Assets/Shaders/Spine/`)
- [x] `ui2d`: entity-based layout rewritten as Spine systems (`Assets/Shaders/Spine/Systems/ui2d.xs`: sparse CPU delta
      `ui2d_ingest`, container/flex/grid/anchor/scroll/dropdown/kept-edge rules, fast single-group `ui2d_layout_fast` and
      level-spread `ui2d_fit_level`/`ui2d_place_tops`/`ui2d_arrange_level`/`ui2d_hit_large`, world placement, pointer
      coordinates, hit-testing → outboxes `hits`, `pointerIns`, `laidBoxes`; panel look split to `Fragments/ui2d_panel.xs`).
- [x] `engine.canvas`: recorded primitives (`canvasPool` multi-frame Buffer pool + `canvasPoolIn`), per-item placing
      (`canvas_resolve` with hover/press latching from `ui2d` `hits` + `UiLaidWorld`), `canvas_expand` (anchors,
      paint/theme states, opaque pre-pass split), Doll 2 corners (`canvas_corners`, `canvas_opaque_corners` over
      `DynamicMesh`), and the opaque pre-pass + ordered look (box/disc/ring/halo/Loop–Blinn curve/bindless texture &
      layered glyph pages) in `Fragments/engine/canvas.frag.xs`.
- [x] `engine.particles`, `engine.timeline`, `engine.rig` (incl. dual-quaternion skinning, inverse-distance weigh,
      Verlet cloth, and Loop–Blinn + triangle mask clipping) at parity in `Systems/engine/*` + `Fragments/engine/*`.
- [x] ~~`engine.screen_mips`~~ deleted 2026-12-09: nothing read it (the backdrop pyramid is `SpineRunner`'s blit
      chain), and it cost 0.34 ms a frame in every host app.

### 8.3 CPU side through `GpuBridge`
- [x] `UI/Systems/Canvas` (`SpineCanvasBridge`, `SpineResidentTree`, `HostLists.SyncTo`, `CanvasMaterial.SyncTo`,
      `GlyphAtlas.UploadTo`) writes mirrored entities, components, host lists and textures through `IGpuBridge`, with
      readbacks from `ReadOutbox`.
- [~] `CanvasRenderer` shrinks to `SpineHost` (`SpineHost.LoadEngine` loads the unified 11-module engine Spine;
      final `CanvasRenderer.Draw` cutover & legacy deletion happen together in §8.6).
- [x] Materials are components on mirrored entities (`CanvasMaterial.MaterialEntityId` for `MaterialRef` sharing);
      offscreen views project to `SpineSurfaceView` (`Target`/`Reads` links).

### 8.4 Content stacks
- [ ] Every stack under `Assets/Shaders/{Editor,Engine,Game,Games,Layers,Learn,Misc,Ui}` is rewritten into
      `Spine/Systems` + `Spine/Fragments` (Learn tutorials rewritten for the Spine dialect), or deleted if dead.

  The shape of a port: the stack's uniforms become a component in `Systems/<group>/<name>.xs` (field defaults as `= v`),
  its `shade` a look in `Fragments/<group>/<name>.frag.xs` that reads it plus `Modulate`/`Unit` (`Systems/look.xs`) and
  starts with `ItemInput i = itemInput(px, m.colour, u.pixels);`. A look that returns early keeps its `shade` as a helper
  and merges its result. A look that reads the screen `reads backdrop` and wraps it as `Behind()` (`Systems/behind.xs`).

  - [x] Game: block, dash_pop, dash_stop, draft, flare, hit_bar (the CPU hands it the note's hit), note_background
        (glyph strip as a bindless index), note_pop, notes, orb, pad, rainbow (item picture as a bindless index), rift,
        rift_flare, saw, sdf, spike (`SpikeCell`).
  - [x] Ui: colour_hue + colour_square (`ui.colour_picker`), board_grid, run_toggle, window_icon. frosted_glass is
        `Fragments/frosted_glass.xs`.
  - [x] Learn (shade-style): beat_hit, clouds, fire, glow_badge, new_shader, synthwave_stage, tour_beams, tour_clips,
        tour_colour, tour_extras, tour_filter, tour_flares, tour_looks, tour_pattern, tour_shapes, write_on.
  - [x] Misc: ShaderBackground (`misc.shader_background`). Editor: data_plot, waveform.
  - [ ] **Mesh stacks:** decided in §9.3 item 3 (library shapes / `each point … of grid` / `each meshlet`), waiting on
        that compiler work. Every Learn tutorial is written as several files (§9.3 item 6).
  - [ ] **Needs a decision first** (see §9.3):
        Layers/* (13) and Ui/text_gradient — a look that changes the colour *so far* of another look or of an item's
        recorded primitives; Game/grass and Layers/sway — `deform` over an item's (instanced) mesh; the mesh stacks
        (Learn beat_tunnel, fold_on_beat, ocean, planet, tour_bends, tour_mesh, tour_mesh_2d, tour_mesh_more,
        tour_mesh_overlap; Misc ghost_trail, patterns) — built on `xanadu.mesh`'s `block` pools; text in a look
        (Editor perf_lanes, probe_lanes); the old `ui.kit` apps (Misc/ui_wall, Games/cards); Editor graph_board
        (`[Host]` list) and image_view (screen + outboxes), which move with their IDE panels (§8.5).

### 8.5 Tools
- [x] Shader IDE (`HostCore/Tools/ShaderEditing`) compiles Spine modules through `SpineModules`, previews on an
      offscreen Surface via `SpinePreview`/`SpineHost`, steps with `DebugStepCut`, and drives VALUE/COST maps via
      `SpineInstrumentation` + `FrameRanges` outbox.
- [ ] Labs, `Tools/Shaders`, `Tools/Bench`, visual tests on the Spine.

### 8.6 The switch and the deletion (staged, decided 2026-12-09)

**State found on 2026-12-09:** §8.3's writers are mostly unconnected.
- `SpineResidentTree` is built only by a test. It sends no containers, flex, anchors, scroll or poses, and a column
  change alone never re-sends a row.
- No C# writes `engine.canvas`'s inboxes or uniforms, and nothing adds `CanvasItem`.
- The CPU side that spawns an entity for an item with a material doesn't exist. `CanvasMaterial.SyncTo` sends global
  scalars where the looks read components.
- Only SpineLab feeds `engine.particles`.
- The engine plan leaves out `engine.text`.

**Staged by UI layer, top down.** The old path draws first and the Spine draws over it (`over: true`), so "layers ≥ k
on the Spine, the rest on the old path" keeps the draw order right at every stage. Each stage moves k down and ends
with shots compared and the tests green.
1. ~~The top layers (debug overlays F1–F10, dialogs) on the Spine.~~ **Built 2026-12-09** (`068d2a38`, then the
   change that moved the line to dialogs). The stage line is `UiLayers.OnSpine`, now `Confirmation` (970): dialogs,
   pause, song menu, toasts, docs, context menu, tooltips, the editor's upper panels and every debug view. Every
   visual test's shot is pixel-identical to the old path's, apart from the random background notes.
   - **Every UI mount is kept twice.** `ResidentTrees.For` makes the tree's entity, then its face: a `ResidentTee`
     that sends every write to the old `HostResidentTree` and to a `SpineResidentTree`. Reads (hits, laid boxes,
     `TryPointed`) still come from the old tree. The tree's entity carries `SpineRows` (its Spine tree and what was
     last sent), which `SpineUi` queries each frame.
   - **`SpineResidentTrees`** (`UI/Systems/Canvas`) hands each mount a tree with its own block of
     `TreeIds` = 8192 mirrored ids, tree `i` from `i × 8192`. That makes 4 trees (`MostTrees`) in the CPU's 32768 ids.
     A mount past 4 trees or a row past 8192 throws, naming the cap. It flushes every tree's rows and mounts as one
     `uiRows`/`uiTrees` write, since an inbox holds one write a frame. A tree let go of is kept: its rows despawn
     with the next flush, and the next mount takes it up. (The visual-test harness has two mounts, the sidebar
     and the scene; the first build teed only the first, so the scene never reached the Spine.)
   - **The old side skips drawing.** `HostResidentTree.Plan()` makes no piece for a plain slot at or above the line
     (`OnSpine`). It still ranks every slot, and layout and hits run over every row.
   - **One paint order across mounts.** `ResidentGpu` keeps the mount's z and its place in the walk (`Sequence`).
     `SpineUi` sorts the rows it draws by mount z + local z, then mount, then rank, as the old path sorts its entries.
     It sends their primitives into `canvasPoolIn` and a `CanvasItemRow` per row, all of them each frame; a row that
     stops drawing is sent as gone.
   - **Textures** are bindless (`ISpineWorld.Sampled`). Glyphs are the host's `TextAtlas` pages bound as a 2D
     array (`canvasGlyphAtlasIdx`), so the engine plan doesn't need `engine.text`.
   - **`canvas_ingest` / `canvas_latch` / `canvas_resolve`** (`Systems/engine/canvas.xs`) work on entities with
     `CanvasItem`. Hover and press come from ui2d's own hits.
   - **Left open in stage 1:**
     - A *foreign* item above the line (one with a material, runs, children, mounts, particles or copies:
       `ForeignPlace.Is`) stays on the old path, so it draws under the Spine's items, even ones below its z. Stage 2's
       materials as entities fix this.
     - Every drawn row's recordings go up every frame; send only the changed ones once that costs anything.
2. Menus and screens: materials as entities, layers as function chains (§9.3 item 1), offscreen views, the post list.
   **How stage 2 is built (worked out 2026-12-09, not started).** Each step ends green, and the line moves only once
   nothing *foreign* (`ForeignPlace.Is`) is left above it.
   1. ~~**The pipeline budget (§9.3 item 8), first.**~~ **Built 2026-12-09:** `SpinePairs`, `ShaderRegistry.Pairs`,
      `MaxGeometry` 32 (meshlet systems, loud) and `MaxPipelines` 256; the engine plan now builds 6 pipelines (one per look), not 30. The engine plan holds 5 vertex sources (the quad, `canvas_corners`,
      `canvas_opaque_corners`, rig, timeline) × 6 looks = 30 of the 32 pipelines a pass holds, so one more look throws.
      - The 32 is our own: `SET_MOST` in `device_layer.c` and `SpinePlan.MaxShaders`. The driver allows 16 384 (4 096
        on llvmpipe).
      - **Only reachable pairs are built:**
        - A look that reads `DynamicMesh` pairs with each corner system whose columns it reads too (the canvas look
          with `canvas_corners`, and so on).
        - A look that doesn't read it pairs with the quad only.
        - The compiler numbers the pairs, and draw prep looks the pipeline up in a pair table. A missing pair draws
          nothing.
      - Raise both caps to 256. Past the cap, compiling throws, naming the cap; nothing is clamped quietly
        (`Math.Min(…, MaxShaders)` goes).
   2. **The CPU writes components by name.** The bridge carries only inboxes and scalars, and a look reads its own
      component.
      - Every plan gets a generated `cpuComponents` inbox of records: entity, kind, op (add or remove), then the
        component's bytes. A generated first step plays them back as `add`/`remove`, the way `ui2d_ingest` does.
      - `ISpineWorld` gets `Add(entity, component, bytes)` and `Remove`. A field is written by name, at the offset
        `SpirvLayouts.Members` reads.
   3. **A material is a look on its row's entity.** A row above the line whose material has a port draws on the
      Spine.
      - **Finding the port:** the old path `Assets/Shaders/<Group>/<name>` is the Spine module `<group>.<name>` with
        its `.frag`. The look's component is that module's one component, or its tag.
      - **What the row's entity gets:**
        - its values, a material value going to the field of the same name;
        - `Modulate` (the item's tint) and `Unit`;
        - `Target(FinalFrame)` and a `DrawOrder` (step 4).
      - A material with no port yet stays on the old path. `SpineUi` counts these per shader, and F3 shows the count.
      - **`canvas_look_rects`** (in `engine.canvas`) gives each such row its `DrawRect` from its laid world, as
        `ui2d_fill_rects` does: the box placed by mount ∘ laid place ∘ the item's own transform.
      - **Not covered:** `DrawRect` is axis-aligned, so a turned item draws its bounds, and the row's clip doesn't
        cut a look. Both are noted, not built, until something needs them.
   4. **One paint order with looks in it.** Today the canvas is one ordered draw entity (and one opaque one). `SpineUi`
      already sorts the rows it draws, so it cuts that order into runs at each look:
      - run `k`'s primitives draw from their own entity, a `DynamicMesh` slice of `placed`, at `DrawOrder` 2k;
      - the look after run `k` draws at 2k + 1.
      - The runs' ranges go up like the item bases do, since the CPU sizes lists.
      - A look's quad draws at depth 0, so rows painted after the first look leave the opaque pre-pass (their
        `AllowOpaque` bit is cleared). Otherwise an opaque rect above a look would be painted under it.
   5. **The engine plan takes every ported look the menus use.** Compile time and the pipeline count are checked
      with the bench before and after.
   6. **Layers as function chains** (§9.3 item 1). `Layers/*` and `Ui/text_gradient` become pure functions of a colour
      in `Systems/layers/`. An item's look calls its chain. A plain item (canvas primitives) with layers takes a
      look of its own: the canvas look with the chain applied, one generated look per chain in use.
   7. **Offscreen views and the post list.** `CanvasMaterial.Views` become `Surface` entities: the subtree is drawn
      into the surface (its rows' `Target`), and the look reads it. The post list becomes looks with `reads backdrop`
      over the stage.
   8. **Move the line** to `MenuBackground` (99), comparing shots of every visual test and of the menus.
3. Game and stage layers: particles, notes, rig, and the pipeline budget (§9.3 item 8).
4. Delete the old path and close the `Xanadu.Spine.Device` doorway (§11).

- [ ] `CanvasRenderer.Draw` → `SpineHost.RunFrame` only.
- [ ] Delete: `Rendering/Passes/*`, `Rendering/Frame/{MaterialViews,StepBuilder,CanvasFrame,CanvasCollect}`,
      `CanvasEffect`, `EffectCompute`, `CanvasPipelines`, `CanvasParticles`, `Resident*`, legacy `Slang/` lowering
      (`StackLowering`, `StackBuild`, `XsAccess`, `Build*`, `*Wrap*`, `WatchNodes`, `XsFixtures`, …), the old stacks, and
      their tests (replaced by Spine snippet tests).

### 8.7 World viewer: F3 lists the GPU entities (before the rest of §8.4)
The GPU world is otherwise a black box, so the viewer comes first: it shows what the Spine holds while everything else is
built. It is Spine content (dogfood), and **no world data returns to the CPU**.

- [x] **W1 One world, booted by the host.** `HostApp` loads the engine plan into `CanvasRenderer.Spine` at start, in
      every app (game, editor, shader IDE, labs). There is only ever one world.
- [x] **W2 A view of the world.** `SpineHost` hands out what a reader needs to walk that world: the device addresses of
      its world meta and presence bits, the kind count, presence words and entity cap, and the kind names (components,
      then tags). The CPU passes handles and plan metadata, never world contents.
- [x] **W3 GPU text.** `Systems/engine/text.xs`: printable ASCII baked once into a glyph strip by `GlyphAtlas`, drawn
      in fixed-width cells. Text runs are glyph lists on an entity (`DynamicMesh` + a corner system + a look), and
      numbers are formatted into glyphs on the GPU.
- [x] **W4 ui2d grows.** ui2d takes nodes spawned on the GPU (the GPU orders its own subtrees, where today the CPU
      sends the level and child order) and a text leaf whose natural size comes from its glyphs.
- [x] **W5 The viewer plan.** `Systems/engine/world_view.xs` + its look, compiled as its own plan. It walks the host
      world's live ids, groups them by presence signature (the archetype) and builds a ui2d table: signature, count,
      mirrored vs GPU-spawned, components, tags; selecting a row lists its entities. Scroll, sort and selection come in
      through an inbox. It renders into a texture. Its own world holds only its UI; the inspected world is the host's.
- [x] **W6 F3 tabs.** A `Tabs` control in the UI library; F3 gets CPU and GPU tabs. The GPU tab shows the viewer's
      texture as a `UiImage` and forwards pointer and scroll.
      *Done (W5–W6):* F3's GPU tab shows title, totals (live, CPU / GPU spawned, spawn cursor, kinds, archetypes), a
      header and one row per archetype (count, GPU-spawned, first id, components | tags); a click picks a row and lists
      its ids; PageUp / PageDown scroll. Scroll and the press come in as scalars, not an inbox. Visual test `gpu-world`.
      The game's host world is still empty (`live 0`) until W7 or the cutover feeds it.
- [ ] **W7 The shader IDE in the one world.** Previews stop owning `SpineHost`s: each open IDE tab's content is entities
      in the host world, disabled or deleted when you switch tabs (a stress test of insertion and deletion). Open
      point: a preview brings new components, so the world must survive a plan swap that changes its layout.

---

## 9. Handoff for the Next Agent (State after the §8.4 content pass)

### 9.1 What Is Done & Verified
- §8.1–§8.3 and the §8.5 Shader IDE preview: as checked off above (engine systems at `f70e5317`…`cf541140`, CPU bridge
  `8fc6a04c`, IDE `5270ffad`/`557aa6b1`).
- **Library on the Spine** (`089c1540` and after): `xanadu.pixel` split from `xanadu.stage`; pure modules import pixel
  (the ones that still reach `store` stay on stage); `tonemap` split from `filter`; `filter` is pure (`IPicture`, its
  filters, `filter.*`, dither) and the stage-reading pictures are `xanadu.pictures`; `xanadu.art` exports them all.
  `SpineLibraryTests` sweeps every module (imports unless it reaches the old paradigm) and paints library shapes in a
  look.
- **Compiler/ABI changes:** `time`/`dt`/`beat` are `xanadu.pixel`'s statics when a plan reaches it (else ABI
  properties); `SpineHost/SpineRunner.RunFrame(..., beat, ...)`; the built-in `Box` is now `DrawRect` (it clashed with the
  shape) and its quad's `px.local` measures from the rect's centre like corner systems; draw prep keys a fragment that
  reads no component by its first `with` tag; `merge` expressions are lowered like any other (inbox counts in them);
  `loadTexture(idx, texel, mip)` beside `sampleTexture`.
- **Content:** every port listed under §8.4 compiles in `CompilesEveryShaderUnderAssetsShadersSpine` (each file alone
  with its `use` closure). Nothing is drawn by them yet: the CPU side that spawns their entities is the §8.6 cutover.

### 9.2 How the Ports Are Written
- `Systems/look.xs`: `Modulate { float4 colour; }` and `Unit { float pixels; }`, written by the CPU for every item. A
  missing one reads as zero (an invisible look), so the cutover must write both.
- Component fields default with `= value` (Slang member initialisers); a field defaulting to a library value
  (`colours.gold`) needs `import xanadu.colours;` in the Systems file, since each file compiles alone in the sweep.
- Names that clash with the library are renamed (`Spike` → `SpikeCell`); check `struct|namespace <Name>` in
  `Assets/Shaders/Library` before naming a component.

### 9.3 Decisions and Open Questions (all decided but 2; 1, 4 and 5 on 2026-12-09)
1. **Layer composition:** `Layers/*` and `Ui/text_gradient` change the colour an item already has (its texture, the
   look under it, its recorded text). On the Spine an entity's looks are separate draws that blend; options are a
   look reading `backdrop` (costly), layers as pure functions a look calls in sequence (the compiler or CPU picks the
   chain), or canvas primitives carrying a material the canvas look calls.
   **Decided 2026-12-09: pure functions in a chain.** Each layer is a pure function of a colour (and its inputs); an
   item's look calls its layers in order on its own colour. No extra draws, no screen copy.
2. **Deform:** `Game/grass`, `Layers/sway` move an item's (instanced) corners. A corner system over the item's
   `DynamicMesh` is the Spine's place for it, but the item mesh/instancer has no Spine shape yet.
3. **A Spine mesh library — decided:** a mesh is data on an entity, not pages in a pool. The shape is a component, where
   it sits is `Placement`, the look is its own component, and the GPU builds the corners. **An average author never
   manages meshlets; they can opt in.** Three levels, least control first:
   1. **Library shapes, no mesh code:** `add Sphere(radius: 100.0) to e; add Placement(at: p) to e;` plus a `Target`
      and a look. The meshlet systems for `Sphere`, `Torus`, `Cylinder`, `Sheet`, `Terrain`, `Lathe` and `Ribbon` ship
      in `Systems/engine/mesh.xs` and evaluate `xanadu.surfaces` in the mesh shader. Nothing is stored, so "cached vs
      live" goes away: a shape that only turns changes its `Placement` (a Doll 1 system), and one that moves reads `time`.
   2. **Your own shape, one point at a time:** `each point v of grid (32, 32) of entity e (in Flag f) { v.place(p); }`.
      The compiler lowers it to a meshlet system: it splits the grid, counts meshlets per entity on the GPU, sets
      `primId`, applies `Placement` and derives normals unless given. Primitive lists already have this level:
      a `DynamicMesh` list placed by a corner system (notes, timeline, rig).
   3. **Full control:** `each meshlet m (N corners, M triangles) of entity e`, for culling, LOD, shared memory across a
      group or custom topology. Level 1 is written this way.

   Compiler work: a meshlet clause giving meshlets per entity, computed on the GPU (draw prep keeps a running total
   and hands the body `m.part`), since today an entity gets one workgroup (`_wg.x` in `SpineDrawCodegen.Doll2`);
   a `primId` per triangle (`makeCorner` sets 0); geometry matched by the entity's geometry component (`Sphere`,
   `DynamicMesh`, `DrawRect`) and not by a look's first component (`cols[0].Type == component` in
   `SpineRuntimeCodegen.Prep`); the `each point … of grid` domain. §2.2's `MeshRef`/`frameArena.alloc` example is
   aspirational and gets rewritten to these forms. The mesh tutorials teach levels 1 and 2; one "going further"
   tutorial teaches level 3. The old `xanadu.mesh` pools, `MeshPage`, `launch grid … counts` and the shape-number
   `switch` are deleted with the cutover.
4. **Text in looks:** `xanadu.text` reads host `[Global]` font buffers; Editor perf_lanes/probe_lanes print numbers.
   Either the canvas's glyph pages become readable from looks, or the numbers move to UI text beside the view.
   **Decided 2026-12-09: looks print with `engine.text`** (the GPU font strip F3's GPU tab already uses).
5. **Old `ui.kit` apps** (Misc/ui_wall 1245 lines, Games/cards): rewrite on `ui2d`/`ui3d` or delete as dead.
   **Decided 2026-12-09:** the UI wall is rewritten on `ui2d` (`Systems/misc/ui_wall.xs`, §10.9 step 5); **Games/cards
   is deleted** (done 2026-12-09).
6. **Learn tutorials span several files — decided:** Learn is where habits form, so a tutorial is written the way real
   content is: components and systems in `Systems/learn/`, looks in `Fragments/learn/`, a shared helper in its own
   module, joined by `use`. Never one file to keep it short. A tutorial is named by its entry module, and its `use`
   closure is the set of files it shows. The tools must open it that way: `DocPage.Shader(path)`, the shader shelf
   (`ShelfComponents`, `Name` = path) and `WorkspaceSignals`' open-by-path take one stack path today and become
   "open this module and the files it uses", as tabs (§8.5). `Learn/README.md` moves with the tutorials and lists the
   files each one has.
7. **F3 lists the GPU entities — decided:** the F3 debug menu gets a **GPU** tab beside the CPU archetype table.
   The Spine world is an ECS too, so the debugger shows both. It is also dogfood: the tab is built as Spine content,
   the way an author would build it. **The data never round-trips to the CPU:** no outbox and no readback.
   - **CPU side, F3's own UI:** it owns the tab and the panel's rect only. While the tab is shown, it keeps one GPU
     entity with `DrawRect` = the panel's rect, `Target`, `DrawOrder` (a `UiLayers` name) and the colours from
     `DebugPalette`, all one-way uploads. Scroll, sort and selection go up through an inbox like any pointer input.
     Hiding the tab hides that entity.
   - **GPU side, `Systems/engine/debug_world.xs` + its look:**
     - Doll 1 systems walk the live ids (`_spineLiveEnd()`) and their presence words, and group them by signature
       (the archetype). They keep the count, mirrored versus GPU-spawned (`cpuEnd` / `gpuCursor`), targets, draw
       order, arena use and list capacities.
     - Rows are `ui2d` entities, per the GPU UI rule, with the same columns as the CPU table where they mean the same
       thing: signature, count, delta, capacity, used %, components, tags. Selecting a row lists its entities.
     - Component and tag names come from a name table the compiler emits with the plan, since they are known at
       compile time.
   - **Depends on:** text in looks (item 4) becomes a requirement, since numbers are formatted to glyphs on the
     GPU; and a table that scrolls in `ui2d`.
8. **Pipeline budget:** a pass holds `(corner systems + 1) × fragments ≤ SpinePlan.MaxShaders` (32) pipelines. With
   the engine's corner systems and ~30 content looks in one plan this overflows; the cutover needs pipelines for the
   pairs actually used (or per-target plans) instead of the full matrix.
   **Built 2026-12-09 (§8.6 stage 2, step 1):** only reachable pairs (`SpinePairs`), and the cap raised to 256.

### 9.4 Remaining Work (Ordered)
0. **§10 GPU archetype storage (Friflo mirrored on the GPU) comes first**: today an id costs ~770 B whether used or
   not, systems run one thread per id, and ids are never reused. Then **§8.7 W7** (the shader IDE in the one world),
   which needs id reuse.
1. The mesh library (§9.3 item 3): the compiler work, then `Systems/engine/mesh.xs`, then the mesh tutorials as
   multi-file tutorials (item 6). The other §9.3 questions, then the rest of §8.4.
2. **§8.5 Remaining tools:** the IDE's `StackGraphView` / `PlanInspector` / `DataTableView` on `SpinePlan` steps,
   `DebugStepCut` and `ReadOutbox`; `WorkspaceExplorer` / `ShaderStacks` opening Spine modules (one file a module, `use`
   imports) and `ShaderStack.NewStack()`'s template; Labs, Bench and visual tests on `SpineHost`.
3. **§8.6 cutover** (one change): `CanvasRenderer.Draw` → `SpineHost.RunFrame` only, the CPU spawning look entities
   (DrawRect, Target, DrawOrder, Modulate, Unit, the look's component) for items with a material, and the deletions.

### 9.5 Known Spine Authoring Gotchas (Save Yourself Time)
- **One `merge` per target slot:** every `merge` in a Doll 3 fragment takes the next target (MRT). Compute one colour
  across branches and merge it once.
- **Doll 2 corner systems return `SpineCornerOut`:** never write bare `return;` inside `each corner`.
- **Helpers aren't lowered:** `sys.listName` and `inbox.count` rewrite only in system bodies (and their `merge`
  expressions), not in top-level helper functions — pass `T*` pointers or counts in (see `rigBent`, `editor.data_plot`).
- **Slang struct visibility:** components are emitted non-`public`; don't mark helpers taking a component `public`.
- **Uniform defaults:** `[Default(0)] uniform uint foo;` (not `= 0u`). Component fields take `= value`.
- **`eases.x` vs `ease.x`:** `eases.outQuad` is an ease value for `.eased(…)`; the function is `ease.outQuad(t)`.
- **400-line C# cap (`XAN0400`):** never touch `LineCap.txt`.
- **Colours handed to a plan are plain RGBA:** `DebugPalette` and other `UiPaint` colours are theme *roles* (alpha −1),
  which only the canvas resolves. Send `UiPaint.Resolve(paint, theme)`; a role sent raw draws nothing (alpha ≤ 0).
- **Draw prep needs every `in` column of a look:** an entity missing one (a `DynamicMesh` not made yet) is not drawn by
  it; reading the missing column lost the device before.
- **GPU spawn ids are never reused:** the cursor starts at `SPINE_CPU_ENTITIES` and only climbs; despawn clears bits.
- **ui2d on GPU-spawned nodes:** ids ≥ 32768 always take the large layout path (rows = highest id + 1). It works; the
  outboxes only carry ids below `UiMaxOutRows`, but hit-testing covers every node.
- **`run.sh` from a script:** it reopens itself in a terminal without a tty; use `XANADU_RUN_WINDOW=1 ./run.sh … < /dev/null`.
- **Fast verification commands:**
  - `dotnet test Slang/Tests --no-restore --filter "FullyQualifiedName~Spine"` (library sweep + every Spine file)
  - `dotnet test XSlang/Tests --no-restore`
  - `dotnet test GpuBridge/Tests/Xanadu.GpuBridge.Tests.csproj --no-restore`
  - `dotnet test UI/Tests --no-restore --filter "SpineCanvasBridgeTests"`
  - `dotnet build Tools/Shaders/Xanadu.ShaderTool.csproj --no-restore` (also rebuilds `libxanadu_device.so` via `HostCore`)

---

## 10. GPU Archetype Storage: Mirror Friflo on the GPU (do this before W7)

> **For the next agent.** The user's direction, verbatim in spirit: *"make a compute shader that mirrors Friflo's
> archetype behaviour and management on the GPU — I don't trust you to guess."* So this is **not** a design exercise.
> Read Friflo's real source (§10.2), copy its model rule for rule (§10.3), and only depart from it where the GPU forces
> a change (§10.5, each departure named). Before deciding anything in §10.8, ask the user. Do not start by coding the
> runtime: start with §10.9 step 1.

### 10.1 Why: what the dense layout costs today (measured 2026-12-09, engine plan)

Today every component is a dense column indexed by entity id, sized to the **whole id cap** (`SpineIr.DefaultWorldEntities`
= 65 536; ids `[0, 32 768)` mirror the CPU, `[32 768, 65 535)` are GPU spawns, `DefaultCpuEntities` = 32 768).

| Per id, paid for every id up to the cap | Bytes |
| --- | --- |
| 20 component columns (CanvasItem 112, CanvasPrimitive 96, UiPose 64, UiLaidWorld 64, Particle 64, UiNode 48, Ui2D 44, UiContainer/UiFlex/UiAnchor/UiLaid 32 each, DrawRect/DynamicMesh 16, …) | 696 |
| World meta link tables (`targets`, `reads`, `materials`, `themes`, `drawOrder`) | 20 |
| ui2d's id-indexed lists (`depthOf`, `childCount`, `childStart`, `childFill`, `childOrder`, `levelParents`) | 52 |
| Presence bits (25 kinds) | ~3 |
| **Total** | **~770** |

So 65 536 ids ≈ 50 MB, 1 M ≈ 770 MB, and every new component adds its stride × cap. On top of memory:

- **Work scales with the id range, not with matches.** Every `each entity` system dispatches one thread per live id
  (`_spineLiveEnd()`, `SpineSlangCodegen` `EntityDomain`) and returns early on presence bits. Draw prep does the same
  per surface pass. A system matching 10 entities still pays for 32 768+ threads.
- **Ids are never reused.** `_spineSpawn` only climbs a cursor; `_spineDespawn` clears bits. W7 (delete and respawn on
  every IDE tab switch) would exhaust the 32 767 GPU ids.
- **Past the cap it used to fail silently** (every spawn aliased onto the last id). As of this handoff it throws instead;
  see §10.6.

**Baseline in GPU cycles** (§10.9 step 2, `Tools/Bench` Spine mode, 2026-12-09, dense layout). Probe: a module
spawning `benchNodes` ui2d boxes in rows of 40, drawn by `ui2d_draw`: `Tools/Bench/Spine/` (`ui2d.json`,
`world_view.json`). Millions of
cycles a frame, summed over threads:

| Entry | 1 000 nodes | 4 000 | 16 000 |
| --- | ---: | ---: | ---: |
| draw prep | 190 | 188 | 212 |
| ui2d_prep | 87 | 87 | 96 |
| ui2d_order | 739 | 769 | 807 |
| ui2d_arrange_level | 65 | 67 | 69 |
| ui2d_hit_large | 95 | 95 | 102 |
| ui2d_layout | 46 | 46 | 48 |
| ui2d_fill_rects | 115 | 115 | — |
| ui2d_text_rects (no text in the probe) | 51 | 50 | — |
| view_scan (world viewer over the same world, 1 000 / 16 000) | 709 | | 726 |
| draw sort | 9 042 | 8 939 | 9 191 |

Nearly flat in node count: every `each entity` system and draw prep run one thread per id up to the GPU cursor, which
starts past the CPU's 32 768 ids, so 1 000 nodes pay for ~34 000 threads. `ui2d_text_rects` costs 51 M with no text in
the world. **The draw sort (~9 G a frame) is not a storage problem**: one workgroup a stream runs a bitonic sort with a
device barrier per step; noted for later, out of scope here.

Friflo stores the same data in a way that costs memory per *live entity × its own components*, walks only matching
archetypes, and recycles ids. Mirror it.

### 10.2 Where Friflo's source is (read it; do not guess)

Only the DLL and XML docs are in `~/.nuget`. Clone the source into **your scratchpad** (never the repo), check out the
exact version the project references (`Friflo.Engine.ECS` **4.0.0-preview.2**), read only, never build or run it:

```bash
git clone --filter=blob:none https://github.com/friflo/Friflo.Engine.ECS.git <scratch>/friflo
git -C <scratch>/friflo checkout engine-v4.0.0-preview.2
```

The files that define the model (all under `src/ECS/`):

| What | File |
| --- | --- |
| Archetype: heaps, `entityIds`, count, capacity, grow/shrink, `MoveEntityTo`, `MoveLastComponentsTo` | `Archetype/Archetype.cs` |
| Archetype key: component bitset + tag bitset, hash | `Archetype/Archetype.Key.cs`, `Utils/BitSet.cs` (256 bits each) |
| Find/create archetype, add/remove edge caches | `Archetype/EntityStore.Archetype.cs` |
| Add/remove tags (moves) | `Archetype/EntityStore.Mutation.cs` |
| Component storage (`StructHeap<T>`: one `T[]` per archetype per component) | `Archetype/StructHeap/StructHeap.generic.cs` |
| Per-id node: archetype, row (`compIndex`), revision | `Entity/EntityNode.cs` |
| Id allocation and recycling, delete | `Entity/Store/NodeTree.cs` (`NewId`, `DeleteNode`), `EntityStore.cs` (`Intern`) |
| Query → matching archetypes, tag filter, Disabled | `Query/ArchetypeQuery.cs` (`GetArchetypes`), `Query/QueryFilter.cs` (`IsTagsMatch`) |
| Deferred structural changes and playback | `CommandBuffer/CommandBuffer.cs` (`Playback`, `UpdateEntityArchetypes`), `CommandBuffer/Commands/ComponentCommands.cs`, `CommandBuffer/Playback.cs` |

### 10.3 Friflo's model, rule by rule (what to mirror)

Checked line by line against `engine-v4.0.0-preview.2` on 2026-12-09 (§10.9 step 1). Where the first draft of this note
was wrong, the rule says so.

1. **Entity = id + revision.** `EntityNode { archetype, compIndex, revision (short, 16 bits, wraps), … }` per id in
   `nodes[]`; `EnsureNodesLength` grows it to `max(needed, 2 × length)`. **Id 0 is never handed out** (`MinNodeId` = 1;
   `sequenceId` starts at 0 and pre-increments). Alive ⇔ `archetype != null && revision == handle.revision`. Delete
   sets the node to `default` and stores `revision + 1`, so stale handles fail.
2. **Ids are recycled.** `NewId()` pops the `recycleIds` stack (LIFO), skipping ids whose node is alive again, else
   `++sequenceId`, skipping live ids. `DeleteNode` pushes the id. `RecycleIds` defaults to true.
   `CommandBuffer.CreateEntity()` calls `NewId()` at record time (under a lock), so the id is real at once.
3. **An archetype is an exact set of components *and tags*.** Key = `ComponentTypes` bitset + `Tags` bitset (256 bits
   each; hash = XOR of the four 64-bit words of each, the two XORed); lookup in `archSet`; created on a miss and
   appended to `archs[]` (array doubles) with `archIndex` = its position. Archetype 0 is the default (no components, no
   tags), where `CreateEntity()` puts new entities. Archetypes are never removed. **Adding or removing a tag moves the
   entity**, exactly like a component.
4. **Storage per archetype.** For each of its components one `StructHeap<T>` (a dense `T[]`, length padded up for SIMD
   by `SimdUtils.CalcCapacity`), plus `entityIds[]` (row → id) and `entityCount`. Capacity starts at `MinCapacity` =
   512 and **doubles** when an add finds it full. **Shrink:** after a remove, when `count ≤ capacity / 4` the archetype
   halves. Two gates (draft had them wrong): (a) an archetype whose `capacity / 4 < 512` (capacity < 2048) never
   shrinks; (b) shrinking only happens while the store's **sum of all archetype capacities > `ShrinkRatioThreshold`
   (default 10) × live entity count**.
5. **A move** (`MoveEntityTo`): no-op when source = target. Else append a row at the target's end (grow first if
   full); for each target heap copy the value from the source heap if the source has that component, else write
   `default`; then **swap-remove** the source row: the source's last row moves into the hole, its entity's
   `node.compIndex` is updated, `entityCount--`, then maybe shrink (rule 4).
6. **Add/remove component, directly (not via a CommandBuffer).** Adding a component the entity already has does not
   move it: the value is overwritten in place. Removing one it lacks is a no-op. Otherwise move to
   `GetArchetypeWith/Without(arch, kind)`, which tries the per-archetype edge cache (`componentAdd` /
   `componentRemove`, single component only), then the hash set, then creates; then write the value. Tag changes skip
   the edge cache and go straight to the hash set. **CommandBuffer playback never uses the edge cache** (rule 10).
7. **Delete** = swap-remove from the archetype, clear the node, `revision++`, push the id for reuse.
8. **Queries match archetypes, not entities.** `ArchetypeQuery.GetArchetypes()` keeps the archetypes that pass three
   tests: `componentTypes.HasAll(required)` (the query's generic arguments), `IsTagsMatch(tags)` and
   `IsComponentsMatch(componentTypes)` (the filter's All/Any/WithoutAll/WithoutAny over components; the draft missed
   this one). Both filter tests share one quirk worth copying exactly: **with both `Any` and `All` set, a match is
   `HasAny(any) || HasAll(all)`**, not AND; with only `All` it is `HasAll`; `WithoutAny` rejects on any overlap,
   `WithoutAll` only when all are present. `Disabled` is put into `WithoutAnyTags` by default; `WithDisabled()` takes it
   out. The list is updated **incrementally**: only archetypes with index ≥ `lastArchetypeCount` are tested (a filter
   change resets it to 0). Iteration is per archetype over rows `[0, entityCount)` as dense spans (`Chunk<T>`), with
   no per-entity test.
9. **Structural changes inside a query loop throw.** Enumerating `query.Entities` or `query.Chunks` bumps
   `activeQueryLoops`; any direct add/remove/create/delete, and `CommandBuffer.Playback()` itself, throws while it is
   > 0. Changes go through a `CommandBuffer` instead.
10. **CommandBuffer playback** (`CommandBuffer.Playback`), in this exact order (the draft had deletes last; they are
    first):
    1. **Entity commands, in recording order, applied at once:** create puts the reserved id into the default
       archetype; delete deletes immediately (rule 7). A later tag or component command on an entity deleted here
       **throws "entity not found"**.
    2. **Tag commands, in recording order**, folded into one `EntityChange { componentTypes, tags, oldArchetype }` per
       entity (seeded from the entity's current archetype): add sets the bit, remove clears it, so **the last command
       per (entity, tag) wins**.
    3. **Component commands, per component type** (types in index order, each type's commands in recording order),
       folded into the same record the same way: **last add/remove per (entity, component) wins**.
    4. **`UpdateEntityArchetypes`:** for each change record whose bits differ from its old archetype, **one**
       `GetArchetype(components, tags)` (hash set, create on miss) and **one** `MoveEntityTo`.
    5. **`ExecuteCommands`:** per component type, every *add* command in recording order writes its value into the
       entity's current heap (so the last add's value wins); if the entity no longer has the component (removed after
       the add) the write is skipped.
    6. Script and child commands, then tag and component events (out of scope, §10.7).

### 10.4 What the Spine does today (what changes)

| Today | File | Becomes |
| --- | --- | --- |
| Dense column per component × id cap (`_spineComp_X()[id]`) | `SpinePools` (`_componentBuffers`), `SpineAbi` | Per-archetype heaps (§10.5) |
| Presence bits `kind * PresenceWords + id/32` (`_spineHasBit/SetBit/ClearBit`) | `SpineAbi` | Node → archetype → key bit test; bits deleted |
| `each entity` = one thread per id up to `_spineLiveEnd()` + bit tests | `SpineSlangCodegen` (`EntityDomain`), `SpineDispatch` | Indirect dispatch over the query's archetypes' rows |
| `add` / `remove` / `out` column = immediate bit flip + write | `SpineBodyLowerer.LowerAdd`, codegen `Access.Out` | Recorded commands, folded and played back (§10.5) |
| `spawn` = cursor++, never reused; `despawn` = clear bits | `SpineAbi` `_spineSpawn/_spineDespawn` | Node table + free-id stack + revision |
| Link tables per id in world meta (`targets/reads/materials/themes/drawOrder`) | `SpineAbi` `SpineWorldMeta` | Components (`Target`, `Reads`, `MaterialRef`, `ThemeRef`, `DrawOrder`), as Friflo would model them — ask (§10.8) |
| Draw prep: one thread per id per pass, checks kinds | `SpineRuntimeCodegen.Prep` | A query per fragment (its `in` columns) over rows |
| CPU mirror = ids `[0, cpuEnd)` written by ingest systems from inboxes | `ui2d_ingest`, `SpineCanvasBridge` | Keep a reserved id range in the node table (12 B/id, cheap) or map CPU id → GPU id — ask (§10.8) |
| ui2d lists indexed by id (`depthOf[65536]` …, 9 lists across content) | `Systems/ui2d.xs`, `engine/canvas.xs`, `engine/rig.xs` | Indexed by row of the `UiNode` query, or by id with the node table's cap |
| World viewer scans every id and hashes signatures | `Systems/engine/world_view.xs` | Reads the archetype table directly (it *is* what the viewer computes) |

Content no longer touches the layout (done 2026-12-09, before the storage swap): ui2d, canvas, notes and world_view read
and write through `get<T>(e)` (value, or zero without it), `has<T>(e)` (component or tag), `at<T>(e)->field` (in place)
and `set<T>(e, v)` (write, adding it if missing), by entity or id, lowered in bodies and helpers alike
(`SpineBodyLowerer.Accessor`, generated per kind in `SpineAbi.AppendAccessors`). The swap only changes those generated
functions. Both leftovers are done: `world_view.xs` reads the other world's archetype table (§10.9 step 6), and ui2d's
id-indexed lists became the `UiOrder` component and query passes (step 5).

### 10.5 The GPU version (mirror §10.3; every departure is marked **GPU:**)

**Buffers** (all BDA, sizes in `SpinePlan`, every capacity overflow sets an error word, §10.6):

- `nodes[idCap]`: `{ archIndex, row, revision }` (12 B; or pack to 8). `idCap` can now be large (1 M ids = 12 MB).
- `freeIds[idCap]` + `freeTop`, and `sequenceId`: rule 2.
- `archetypes[archCap]`: key words (component bits + tag bits, sized from the plan's kind count, not a fixed 256),
  `count`, `capacity`, the base address of each of its component heaps, the base of its `entityIds`. Plus a hash table
  `archKey → archIndex` (open addressing with CAS claim; `world_view.xs` `view_scan` already does exactly this on the
  GPU — reuse that code) and an edge cache `(archIndex, kind, add|remove) → archIndex`: rule 3, rule 6.
- **Heap pool**: one large device buffer sub-allocated per `(archetype, component)` and per archetype's `entityIds`,
  capacity 512 doubling / halving (rule 4). **GPU:** Friflo hands old arrays to the GC; the GPU needs its own
  allocator. Power-of-two size classes with a free list per class fit rule 4 exactly. Whether the GPU allocates
  (sandbox rule: the CPU must not work out GPU content) or the CPU grows the pool between frames is §10.8 item 2.

**Structural changes = a CommandBuffer + Playback (rule 9, rule 10).**

- `spawn` reserves an id at once (pop `freeIds`, else `sequenceId++`) and records a create; `add`/`remove` (components
  and tags) and `despawn` record commands into a per-frame command stream instead of flipping bits; `add`'s value is
  recorded with it. Reading a component an entity gains this frame reads the default until playback (same as Friflo).
- **GPU:** where Friflo plays back when the caller says so, the compiler knows statically which Doll 1 steps record
  structural changes; insert a playback after each such step (or after each `after`-group). §10.8 item 1.
- Playback passes, mirroring `Playback()` in order (rule 10):
  1. **Delete** every entity with a despawn command: it leaves a hole in its archetype (closed in step 6), its node
     is cleared, `revision++`, its id is pushed onto `freeIds` (rule 7). Any other command aimed at it this playback
     sets the error word: Friflo throws "entity not found" here, so the GPU fails loudly too (§10.6).
  2. **Fold** per entity: one change record `{components, tags, oldArch}` seeded from its current archetype (none for a
     create). Per `(entity, kind)` **the last recorded command wins** (rule 10.2–10.3). **GPU:** threads record in any
     order, so "recorded order" is defined as the key `(step, recording thread's dispatch index, statement index)` and
     the stream is sorted by `(entity, kind, key)` before folding. §10.8 item 6.
  3. **Resolve** each record whose bits changed to its target archetype: hash lookup, else create (claim the next
     `archIndex`, init its heaps). No edge cache, as in Friflo's playback (rule 6); add one later only if the bench
     asks for it. **GPU:** a create goes straight to its target archetype instead of through the default archetype
     first; same end state, one move fewer.
  4. **Reserve** rows in targets (atomic add on `count`); grow any archetype whose count would pass its capacity in a
     grow pass *before* copying.
  5. **Copy** each moved entity's components source → target, `default` for ones it gains (rule 5).
  6. **Close the holes** (moves out and deletes). **GPU:** a parallel swap-remove races; use "fill holes from the
     tail": per archetype, the survivors among the last `h` rows (`h` = rows leaving) move into the holes below
     `count − h`, and their `nodes[].row` is updated. Same set of rows as rule 5's swap-remove; the row order can
     differ, which nothing may depend on (Friflo makes no row-order promise either).
  7. **Write** the values recorded with `add`, per component, last add wins; skipped when the entity no longer has
     the component (removed after the add) (rule 10.5).
  8. Shrink pass (rule 4, both gates), optional at first.

**Queries (rule 8).** The compiler turns every `each entity` system and every fragment into a query
(required `in`/`inout` columns, `with`/`without` over tags and components with Friflo's Any/All quirk, `Disabled`
unless asked). Per query, a match pass tests only
archetypes created since its last check and appends matching `archIndex`es (incremental, like `lastArchetypeCount`).
Dispatch is indirect over the sum of those archetypes' rows: a small prefix-sum pass per query turns
`thread → (archetype, row)`, or one workgroup range per archetype (Friflo's chunks). In the body, `in UiNode n` reads
`heap(arch, UiNode)[row]`; no presence test.

**Draw prep** becomes the same thing per fragment: the fragment's query over rows, plus the `Target` / epoch tests.

### 10.6 Loud failure: already in the tree (committed with this note)

The user's rule: **never fail silently on a cap.** Done for the current dense layout, and it must carry over:

- `_spineLiveEnd()` clamps to `SPINE_ENTITIES − 1`; the last id is a void that spawns past the cap land on, so nothing
  writes out of bounds and nothing iterates, draws or queries the void.
- `SpineReadbackRing` copies the world meta's first word (the GPU spawn cursor) into every readback slot;
  `SpineRunner.RunFrame` throws `SpineWorldFullException` (`Spine/SpineWorldFullException.cs`) when the cursor
  read back is ≥ the cap, and when the CPU mirrors more entities than the plan sets aside.
- Verified: a normal run (`gpu-world` visual test) does not throw. **Not verified:** an actual overflow (nothing has
  spawned past the cap yet). Write a run that does (a probe plan spawning > 32 768 in one frame) and see the exception.
- In the new model, every capacity (`idCap`, `archCap`, heap pool, command stream, query lists) gets an error word in
  the same readback and the same exception, naming which cap and by how much.

### 10.7 Out of scope for the first pass (note, don't build)

Friflo's events (`OnComponentChanged`, `EventRecorder`), signals, relations (`IRelation`, `ILinkRelation`), indexed
components, the entity tree (`TreeNode`; ui2d keeps `UiNode.parentId` as a plain id for now), `SoA` heaps, and
`EntityBatch`. Each is a later mirror of the matching Friflo file.

### 10.8 Decisions (answered by the user 2026-12-09)

1. **Playback points:** after every Doll 1 step that records structural changes (a step owns its CommandBuffer).
2. **Heap allocation:** on the GPU, by the playback passes: power-of-two size classes with a free list per class in one
   device pool. The CPU only sizes the pool; running out throws (§10.6).
3. **Caps:** `idCap` = 1 M ids (12 MB of nodes), `archCap` = 4096, both per plan.
4. **Link tables → components** (`Target`, `Reads`, `MaterialRef`, `ThemeRef`, `DrawOrder`), as Friflo would model them.
5. **CPU-mirrored entities:** a reserved id range `[1, cpuCap]` in the node table (Friflo's `CreateEntity(id)`); CPU id
   = GPU id, no map.
6. **Fold order:** "recorded order" = `(step, dispatch index, statement index)`; the stream is sorted by
   `(entity, kind, that key)` and the last command wins.
7. **Commands aimed at an entity despawned in the same playback throw**, like Friflo: an error word in the readback
   and a `SpineWorld…Exception` naming the case.

### 10.9 Order of work (each step ends green: builds, `dotnet test Slang/Tests`, `UI/Tests`, a visual check)

1. ~~**Read** the §10.2 files end to end. Write down any Friflo rule this section got wrong and fix this section first.~~
   Done 2026-12-09: §10.3 rules 1, 3, 4, 6, 8, 9, 10 and §10.5's playback order corrected.
2. ~~**Bench the baseline**~~ Done 2026-12-09 (§10.1), after giving `Tools/Bench` a Spine mode. Was: **Bench the baseline** with `Tools/Bench` (GPU cycles, never frame times): ui2d layout, draw prep, the world viewer,
   at today's cap. These are the numbers the rewrite must beat (agents.md: no more cost than before).
3. ~~**ABI + compiler**~~ Done 2026-12-09 (f5284549): node table, archetype table, heap pool, command stream, queries,
   the `get/has/at/set` accessors.
4. ~~**Runtime passes**~~ Done 2026-12-09: playback runs after every recording step, draw prep runs indirect over its
   query, the readback carries the cap error words and `SpineWorldFullException` names the cap. `gpu-world` runs and
   the viewer's own ui2d tree spawns, plays back and draws. A component's row stride is `sizeof`
   rounded up to 16 (`_spineStride_X`): Slang loads and stores a `uint4` through a pointer as if 16-aligned, so with
   `TextLine`'s 152-byte rows every other row's vectors landed 8 bytes early and playback's word copy moved them
   shifted (text lost its first 8 characters).
5. ~~**Port content** off raw access~~ Done 2026-12-09. The accessors were already in place (§10.4). ui2d's id-indexed
   lists are gone. Each node's depth and its children's run sit in a `UiOrder` component, which `ui2d_prep` resets each
   frame. `ui2d_order` is now a one-thread reset plus four passes over the UiNode query (`_depth`, `_runs`, `_place`,
   `_rank`) with a one-thread prefix (`_levels`) between them. `childOrder` and `levelParents` are sized by node count
   (`UiMostNodes`), not by id. Bench at ~16k nodes: ui2d_order 2 138 M → 807 M cycles a frame, ui2d_prep 245 → 321 M.
   **Bench caveat:** `ui2d.json` runs `rounds: 2` on a world that never shrinks, so every setting after the first
   16 000 measures ~16k nodes. Read §10.1's table that way too. **Open for step 7:** nodes past `UiMostNodes` are
   dropped without an error word. Content has no way to raise one yet.
   **Then (2026-12-09), the UI wall as a stress test.** `Systems/misc/ui_wall.xs` is the old `Misc/ui_wall` on the
   Spine, in 2D for now: towers grown on the GPU a batch a frame, laid out by ui2d, drawn by ui2d_draw; bench spec
   `Tools/Bench/Spine/ui_wall.json`. It brought these changes:
   - **ui2d's tower way** (the old wall's way 3) replaces the level-spread path. `ui2d_order` also files each branch
     (the subtree under a root's child) level by level and sorts branches by parent count. A warp lays out each branch
     with no group barrier, and a 256-thread group fits and arranges each root. The fast path stays. ui2d now takes
     1M nodes and 512 levels.
   - **`world { pool, commands, values, archetypes }`**, the per-plan caps of §10.8 item 3. A plan takes the largest
     value any module asks for.
   - **Command order key widened to 48 bits** (5 round, 24 thread, 19 statement). The fold keeps a `uint64_t` and
     needs int64 buffer atomics. A plan holds 256 kinds at most.
   - **New error words:** `Draws` (past `MaxDraws`), `MeshEntities` and `Statements`. All three used to be silent.
   - **ui2d_draw drops the `DrawRect`** of nodes off the 1920x1080 stage, unless the node has a `Target`.

   - **Pointer jumping for depth:** `ui2d_order_depth`/`_jump`/`_count` replaced the walk up to the root (881 → 492 G
     cycles at 500k).
   - **The wall in 3D, as the old one:** towers on the plaza spiral, each upright, hung and tipped, or flat (the old
     `plaza.xs`/`UiPlane` math in `wall3d_towers`). Each row is a quad standing `depth × rise` out of its tower; there
     are 500k rows by default. The quads are filed into one `DynamicMesh` (`wall3d_mesh`/`_fill`/`_count`), projected by
     `wall3d_corners` and shaded `[Opaque]` with depth into a `Surface` entity (`pool Surface wallView … depthStencil`).
     A stage-sized `WallScreen` entity shows that surface (`Fragments/misc/ui_wall.frag.xs`). Nodes carry `WallLook`,
     not `UiFill`, so ui2d_draw leaves them alone. Captions show as bars.
   - **Temporary WASD:** `Tools/Bench/BenchTarget.cs` `SpineTarget.Keys` writes the keyboard into a `walkKeys` uniform,
     for plans that declare it. Remove it once Spine plans read input. To walk it, run
     `XANADU_SHOW_SHOTS=1 dotnet run --project Tools/Bench -- <spec with frames 100000>` on
     `Tools/Bench/Spine/ui_wall.json`.

   - **Copied from the old wall's towers way (2026-12-09), 50 → 7.3 ms a frame at 500k, 10.8 ms at 1M** (GPU timeline,
     `XANADU_GPU_TIMES=1`; `SpineRunner` now scopes every step, playback, draw prep and draw pass):
     - **The order is cached.** `ui2d_prep` sums a signature (node count, two hashes of id, parent and rank) and
       `ui2d_order` works the order out again only when it moved (`stats[6]`); every order pass has that `when`. The
       old wall kept its order `[Cached]`.
     - **The layout runs on dense rows by slot** (`UiRows`), not on components, as `ui.layout`'s `LayoutRows`. A node's
       slot is its place in its parent's run (roots after every run), so a parent's children sit side by side and
       `childOrder` is gone. `ui2d_gather` fills flags (Has* bits from the components present) and asked sizes each
       frame and packs each parent's `UiContainer` into its `levelParents`/`branchParents` entries; `ui2d_settle`
       writes `UiLaid`/`UiLaidWorld` back and does the hit test (it replaces `ui2d_hit_large`, for both paths). Rare
       data (grids, flex, anchors, scroll, poses, nodes placing themselves) is read through the slot's id.
     - **Rank order without a serial tail:** each child counts the siblings before it in `childKeys` (rank, id) and
       takes that slot. The insertion sort put the wall's ~1 900-child root on one thread: 14.9 ms.
     - The bench writes the first setting before the plan's first frame (`BenchRun.Prime`), so `items` sweeps.
     At 1M, fully grown: arrange_branches 2.9 ms (the 488-level towers, the same walk as the old wall), settle 2.1,
     gather 1.2, fit_branches 1.1, wall3d_fill 0.8, playback 0.4.

   - **The host's idle Spine world (2026-12-09).** Since aadc4112 every host app runs the engine plan each frame; with
     nothing in it, it cost 1.32 ms (`XANADU_GPU_PER_PASS=0`, small wall). Now 0.59 ms: `engine.screen_mips` deleted
     (0.34 ms, read by nothing), and `SpineRunner` records all recording steps and playbacks in one compute pass with
     the addresses pushed once and no barrier of its own between dispatches (the device layer's before each dispatch
     orders them). What is left is barriers, ~2 µs each whatever their masks (a compute-only barrier cost the same):
     ~37 steps × 2 and 7 playbacks × 18 passes. Without the layer's barriers playback costs 0.009 ms instead of 0.24.
     Next levers: one args pass for every step whose args read only the archetype table (no `when`, literal rounds),
     ~0.07 ms; fewer playbacks than one per recording step (a change to §10.8 item 1), up to ~0.2 ms.

   **Open, in order:**
   1. **Perf, if wanted past the old wall:** settle and gather are the component round trip the old wall didn't have;
      arrange_branches is the depth chain.
   2. At 1M rows the 2D version drew only captions. A cap may be hit late in growth. Check whether the bench surfaces
      `SpineWorldFullException`.
   3. The shaders tool (`--open=Spine/Fragments/misc/ui_wall.frag --fill`) shot an empty canvas. A Spine plan there
      needs looking at.
   4. Not ported from the old wall: per-kind blend materials, box stripes, caption text, pointer hits and controls.
   5. Old `Misc/ui_wall` is not deleted yet.
   6. Tests rerun 2026-12-09: UI and Xanadu green; Slang has one or two `DocShadersCompile` (ui_2d) failures that
      change run to run and pass alone: a race on `ui.kit`'s constants (`UiDefaultLevels`), seen at HEAD too.
6. ~~**World viewer**~~ Done 2026-12-09: reads the archetype table straight from the other world's device buffers
   (`SpineWorldView`: meta, archetype records, pool), shows capacity per archetype.
7. **Overflow runs** for every cap (§10.6), each throwing loudly.
8. **Bench again** against step 2; report memory per entity and GPU cycles before/after with the grapher.
9. Then §8.7 W7, now with id reuse.

## 11. The CPU side, boxed (`Spine/`, 2026-12-09)

The little the CPU does for the GPU world lives in its own project, `Spine/Xanadu.Spine.csproj`:
- loading a compiled plan;
- staging the bridge's inboxes, scalars and textures;
- recording the frame's passes;
- reading the outboxes back.

It stands on MoonWorks, Core, GpuBridge, Slang and XSlang only. XAN0503 stops it from reaching Rendering, HostCore, UI
or a game project.

**The one way in is `ISpineWorld`** (`Spine/ISpineWorld.cs`), made by `SpineWorlds.Create(device)`. Its members are
`Bridge`, `Active`, `Problem`, `World`, `Font`, `Boot`, `Load`, `LoadSources` and `RunFrame`. These data types go with
it: `SpineWorldView`, `SpineFontStrip` (with the font's bridge names), `DebugStepCut` and `SpineWorldFullException`.

The runtime behind it is `internal`, with no `InternalsVisibleTo`: `SpineHost`, `SpineRunner`, pools, pipelines, draw
prep, readback ring, uploads and surface graph. Its users today:
- `CanvasRenderer`, which holds the host's world;
- `SpineWorldViewer` (F3);
- `SpinePreview` (the shader IDE);
- the bench's `SpineTarget`;
- `SpineLab`.

**The doorway for the old code: `Xanadu.Spine.Device`** (`Spine/Device/`). It holds the device plumbing the Spine
stands on:
- `DeviceLayer`;
- `GpuTimes`, `GpuScope` and `.Scope(…)`;
- `GpuLaps`;
- `MipChain`, the backdrop pyramid blit;
- `GpuClocks` and `VulkanLayerChain`, which stay internal.

It is public only because code not yet on the Spine still reaches the GPU through it. HostCore takes it as a
project-wide using. **Port these onto `ISpineWorld` (or delete them with §8.6), then make the doorway internal:**
- HostCore: `HostApp`, `HostBeforeDevice` (standing the device and layers up: this may stay as a narrow device-setup
  API), `HostBurst`, `PerfDock`, `PerfTracker`.
- Rendering, all of it the legacy canvas path that §8.6 deletes: `CanvasEffect`, `CanvasPipelines`, `CanvasRenderer`,
  `EffectCompute`, `Gpu/FrameTargets`, `HostTextures`, `Passes/{ComputeNodes,DrawPass,GraphRunner,ImageDraws,ListAddresses}`
  and `PipelineDiskCache`.
- Tools: `Labs/RadianceLab`.
