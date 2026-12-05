# Moving the GPU onto XSlang

> The immediate task (started 2026-12-05). Every shader stack, the shader library and the compiler behind them move
> from today's Xanadu Slang (Slang plus attributes, lowered by regular expressions in `Slang/`) onto XSlang
> (`Docs/xslang/README.md`). **No new CPU work in this plan**: nothing moves from the CPU to the GPU, and the CPU's side
> of every contract (canvas items, materials, host lists, reported buffers) stays as it is. The CPU-as-I/O-processor
> work (README §6) comes after.
>
> Decisions marked **(user)** wait for a yes. Everything else is a proposal to work from; change it where it's wrong.

---

## 0. Now: the doc shaders only (decided 2026-12-05)

The first port is **`Assets/DocShaders`**, the stacks the built-in docs open one walkthrough step at a time
(`Model/Docs/*.cs`, through `DocShelf`): 12 chapters, 72 steps, about 2,950 lines. Everything else in this plan waits
until they are done. They are the right first target: small, teaching code, and between them they use every kind of
construct, so the compiler gets built feature by feature against pages a reader will see.

| Batch | Chapters | Steps | What they need |
|---|---|---|---|
| A | `first_box`, `beams`, `beat`, `flares`, `lines`, `mirroring` | 36 | the item contract (`shade`), the plain library, text literals |
| B | `caching`, `filters`, `last_frame` | 16 | images (kept, sized), `each pixel` systems, `present`, order from data |
| C | `marble` | 6 | lists, resources (`Stored`), `each i < n` systems, pixels, `present` |
| D | `particles` | 6 | the world keywords, a named query, a draw with copies, resources |
| E | `mesh_shaders` | 6 | `launch` and `meshlet`, draws |

No doc graph loops or branches, so D7 can wait. The steps, in order:

1. **Phase 0, scoped:** the grammar page covers only what A–E need; baselines are a shot of each of the 72 steps;
   the docs' prose is read for every place it names old syntax (`[Pass]`, `[Size]`, `graph()`, `[Each]`, …).
2. **Phases 1 to 3, scoped:** front end, back end to the runner and the editor, for those constructs only. The docs'
   editor (`SlotSessionSystem`, which reads the step's files) routes `.xs` steps to the new compiler, as the shader
   tool does.
3. **Port batch by batch, A to E.** For each chapter: its steps become `.xs`; its page's prose in `Model/Docs/` is
   rewritten for XSlang (the docs are where "no fiction" is taught, so this is half the work, not an afterthought);
   `EachTests.DocShadersCompile` compiles the `.xs` steps; shots against the baselines.
4. Then back to this plan's phases for `Assets/Shaders`, with the compiler already proven on 72 programs.

---

## 1. Rules for the whole move

1. **Never emit the old attribute language.** The new compiler goes from XSlang source to plain Slang plus the plan
   the runner reads. No step writes `[Pass]`, `[System]` or `[Draw]` text for the old lowering to read again.
2. **One path at the end, and on the way.** Both paths live side by side only while stacks are still moving. A
   feature of the old path is deleted in the same step that moves its last user (agents.md: no legacy beside the
   new). Phase 10 deletes whatever is left.
3. **The CPU doesn't notice.** The runner (`Rendering/Passes/GraphRunner.cs`), the canvas (`CanvasRenderer`,
   `CanvasServer`), the drawers' materials and the host lists see the same shapes of data they see today. A stack that
   moves draws the same thing, judged by eye (agents.md: random scenes never match frame for frame).
4. **The library's maths stays Slang.** Value types and functions (`noise`, `sdf`, `curve`, `colour`, …) are already
   what README §4 calls plain Slang. Generated Slang imports them as it does today; only the modules that are really
   ECS, storage or the stage contract are rewritten.
5. **Every phase ends green**: builds pass, the three test suites pass (minus `Docs/host.md` §7's known failures), the
   visual tests pass, and the converted stacks' shots have been looked at.
6. **Stop, don't spiral** (agents.md): two attempts at a visual difference, then report with shots.

---

## 2. What there is to move

### Stacks (`Assets/Shaders`, about 135 stacks and 30,500 lines)

| Folder | Stacks | Lines | With a graph | On the GPU world | What they are |
|---|---|---|---|---|---|
| `Layers/` | 13 | 264 | 0 | 0 | material layers: `uniform`s and `shade` |
| `Ui/` | 7 | 116 | 0 | 0 | UI materials (frosted glass, colour pickers) |
| `Game/` | 18 | 927 | 1 | 0 | the game's materials; `notes` draws from a host list |
| `Misc/` | 3 | 532 | 2 | 0 | the editor backdrop, ghost trail, patterns |
| `Learn/` | 27 | 1,542 | 12 | 0 | the tour: shade-only and small graphs, mesh tours |
| `Editor/` | 5 | 731 | 4 | 0 | the IDE's views: plot, image view, perf lanes, probe lanes, waveform |
| `Lab/` | 51 | 8,971 | 45 | 4 | experiments: every graph feature has one |
| `Engine/` | 6 | 5,109 | 6 | 1 | **the canvas** (the whole UI's drawing and layout), rig, timeline, particles, screen mips |
| `Games/` | 5 | 12,288 | 5 | 1 | `world` (7,660), `arena` (4,348), `cards` |

The stray `new_shader*` stacks (`Engine/`, `Games/`, `Learn/`, root `new_shader_2/`) are leftovers from "+ STACK"
and get deleted, not moved.

### Library (`Assets/Shaders/Library`, 47 modules, 17,400 lines)

- **Plain maths, kept as Slang modules:** `math`, `noise`, `ease`, `curve`, `colour`, `colours`, `gradient`,
  `pattern`, `prims`, `shape`, `space`, `tiling`, `bends`, `beams`, `flare`, `filter`, `blend`, `light`, `shadows`,
  `surfaces`, `looks`, `paint`, `lines`, `cycles`, `anim`, `march`, `field`, `sort`, `bvh`, `mesh` (its maths),
  `text` (its maths), `ui/rect`, `ui/placing`.
- **Rewritten as XSlang library code** (they own storage, identity or a contract): `store` (lists, `Stored`, blocks,
  `Commands`), `world` (the GPU world), `attributes` (the attribute vocabulary goes away), `stage` (the item contract),
  `vis` (visibility buffer), `particles`, `sprite`, `steps`, `scene`, `probe`, `shooting`, `ui/layout`, `ui/glyphs`,
  `ui/input`, `ui/screen`, `rhythm/play`.

### The compiler (`Slang/`, 152 files, about 28,000 lines)

- **The lowering chain** (`StackLowering.Lower`, run in this order): `FixtureNodes`, `ColourUniforms`,
  `PresentDraws`, `DebugNodes`, `FrameRanges`, `HostLiterals`, `TextLiterals`, `DeformGrid`, `BuildWorld`,
  `BuildSystems`, `BuildEach`, `BuildMeshEach`, `ProbeNodes`, `ShapeSites`, `WatchNodes`. Each is a set of regular
  expressions over text. **All of it is replaced.**
- **The build** (`StackBuild`, `BuildPasses`, `BuildDeclarations`, `BuildImage`, `BuildBlocks`, `BuildQueries`,
  `BuildPicked`, `GraphPlan`, `GraphGroup`, `ImagePacking`, `ListReach`, `DrawWrap`, `MeshDrawWrap`,
  `SlangShaders.*`): it reads the lowered text and Slang's reflection and makes the plan the runner reads. **Its
  output contract is kept; its input side is replaced** by the new compiler's typed program.
- **The editor's smarts** (`SlangCompletions`, `SlangHints`, `SlangLint`, `SlangRename`, `SlangProblems`,
  `SlangSyntax`, `SlangBrackets`, `SlangColours`): taught the new grammar.
- **The IDE's instruments** (`UndefinedChecks`, `ValueMap`, `CostMap`, `PixelPaint`, `FrameRanges`, `DebugNodes`,
  `ProbeNodes`, `ClipProbes`, `ColourProbes`, `RecordProbes`, `WatchNodes`, `ShapeSites`, `PixelInspect`): rebuilt as
  passes over the new compiler's program, not regexes over text.

### Around it

- **Runner and canvas** (`Rendering/`, `Rendering/Passes/`): kept. They read plans.
- **The shader IDE** (`HostCore/Tools/ShaderEditing/`, 82 files; `Tools/Shaders/`): kept, fed by the new compiler.
- **The prototype** (`HostCore/Tools/ShaderEditing/XSlang/`): its parser and emitter are the seed of the real compiler
  and are replaced by it; its runtime (`XsRuntime`, `XsChannels`) is deleted once the runner runs XSlang (phase 2).
- **Storage** (`Storage/Shaders/ShaderStackStore.cs`) and `ShaderStack` (files, roles, composing): taught the new
  extension.
- **Tests:** `Slang/Tests` (73 files), `Tests/` and the visual tests (`Tests/VisualTests`, 33 cases).

---

## 3. Decisions

**D1. The back end targets the runner's plan, not the prototype runtime. (decided 2026-12-05)**
The runner already does everything the game needs and the prototype doesn't: the prelude / exit / mid-frame split
around the canvas's render pass, `frame`, `screen` and `depth`, host lists, reported buffers, device-generated
commands, pointer-reached lists, watches, the GRAPH board. The new compiler's job is to produce what the runner
reads (`StackBuild`, `CompiledBuild`, `CompiledShader`, `GraphPlan`) from a typed program. This is not a lowerer in
the sense rule 1 forbids: no old attribute text is written; the plan is data. The prototype runtime stays only until
the runner runs the hello program (2.6), then goes.

**D2. A real front end. (decided by the move itself)**
A lexer and a recursive-descent parser for everything XSlang adds (declarations, system headers, domains, the
structural statements, `raster`, `merge`, `launch`, channels), producing a typed program with source positions.
Function bodies are tokenised, not parsed as Slang expressions: the compiler rewrites the statements it owns and passes
the rest to Slang with `#line`s. Regular expressions over source go away everywhere.

**D3. File extension `.xs`. (decided)**
A stack is the `.xs` files in its folder. During the move `ShaderStack` reads both extensions (rule 2: deleted in
phase 10 with the last `.slang` stack). The library's plain modules keep `.slang`: they are Slang.

**D4. The GPU world under the ECS keywords is `xanadu.world`, not the prototype's mask world.**
`world.slang` is already an archetype store with a command buffer, a flush and queries (`BuildWorld`, `BuildQueries`).
The keywords lower onto it. The prototype's 31-bit mask world goes with the prototype.

**D5. Where it lives: a new project `XSlang/` from phase 1, referencing nothing of Xanadu's.**
`Slang/` keeps the Slang back end (compiling, reflection, the cache) and the editor smarts until phase 11 folds what's
left into `XSlang/` or deletes it. The build bans `Xanadu.*` references from `XSlang/` the way `BannedSymbols` bans IO.

**D6. `Games/world` and `Games/arena`: wiped (decided 2026-12-05, done).**
Both were deleted. When something like them is remade, the reference copy is commit `9a51c4fc`
(`git show 9a51c4fc:Assets/Shaders/Games/world/...`). Phase 7.6 is gone with them.

**D7. Schedules with loops. (user)**
Twelve-odd stacks have a `graph()` whose order isn't just data: loops over mip levels (`dual_kawase`,
`screen_mips`), repeated rounds (`flood_rounds`), passes run conditionally on values. README §6 says order comes from
data; these need a construct. Proposal: `repeat n` on a system (`system halve in Post repeat 6 each pixel px in
mip[n]`), and `when <value>` for a system that runs only when a value says so. Both lower to plan nodes the runner
already has (repeated nodes, picked commands).

**D7 decided (user, 2026-12-05):** `system smooth repeat r < passes each …`: the system runs n times in a row, each
after the last, and the body sees its round `r` (for mip chains). `when <expr>` on a system and on `present(…)`: the
value is read on the CPU (uniforms and constants), and the plan skips the node.

**Blocks decided (user, 2026-12-05):** `block T name[n] [cached|kept];` (`block Meshes pool[PAGES] cached;`,
`block Field field[W, H];`, `block Gathered<Entity> living[CAP];`): a library-made block; the library type gives its
layout and methods, the stack its size and life.

**GPU-picked work decided (user, 2026-12-05):** launch from a resource: a system says `launched by <expr>` over a
resource another system fills (which one runs, and its count, picked on the GPU), lowering to the picked commands.

**Decided (user, 2026-12-05, second round):** systems that repeat over the same round name and count run as one loop,
in their order (`settle`, `read`, `write` each `repeat jump < FULL`); a system needed at several points is written as
several systems calling one function. A block's library pass is a top-level use like `present`
(`field.spread(fade, spread);`), ordered by data, `when` allowed. A list both sides write is `list T name[n] host;`
(inboxes stay read-only to the GPU). Early depth is said on the draw: `merge c into frame opaque;` ([Opaque]) and
`raster … ordered` ([OrderDepth]); a world group of the stack's own is `group Collide after Sim;` (built as proposed).

**Canvas decided (user, 2026-12-05):** (1) `when` on a repeated system may read its round
(`system fitLarge repeat d < rowLevels when (fitLevelsMask >> d & 1) != 0 …`), each round skipped on its own. (2) A
draw whose copies the host names: `each i given by host`. (3) `each g < chunkCount in groups of k` with `chunkCount` a
GPU count: an indirect dispatch. (4) Textures as declarations (`texture name[n];`, `texture glyphPages;`), no
binding numbers in the stack. (5) `draw.copies = n;` inside a fixture.

**D8. Converting: a one-off tool for the simple stacks, by hand for the rest.**
`Tools/StackPort` (deleted in phase 10) rewrites the mechanical cases (uniforms, `shade`, `deform`, simple passes) and
leaves `TODO(port)` lines where it can't. Graph and world stacks are ported by hand, in waves, and each wave is
reviewed against its shots.

**D9. Keywords are the ECS; the rest stay attributes (user, 2026-12-05).** The move takes out the attributes that
put the ECS in by the back door (`[Component]`, `[Tag]`, `Query<…>`, `[System(…)]`, `[Pass]`, `[Each]`, `[Pixels]`,
`[Draw]`/`[MeshDraw]` as nodes, `graph()`), not every attribute. How a thing is kept, sized or drawn stays written as
an attribute before the declaration or system: `[Cached]`, `[Kept]`, `[Shared]`, `[Host]`, `[View]`, `[Precise]`,
`[Compact]`, `[Scale(s)]`, `[Clear(v)]`, `[History(x)]`, `[OrderDepth]`, `[Opaque]`, `[Default(v)]`, `[Options]`, and
library ones (`[Words]`, `[Typeset]`, `[Screen]`, bindings). The keyword forms built before this (`cached`, `previous`,
`scale`, `= v`, `raster … ordered`, `merge … opaque`, …) were turned back into these. Sizes stay in brackets
(`list T name[n]`, `image T name[w, h]`), and `inbox`/`outbox` stay (README §6). This overrides the construct map's
modifier rows (§4) and D7's early-depth spellings.

---

## 4. The construct map

Every construct in today's stacks, and what it becomes. Rows marked **(user)** are open.

| Today | XSlang | Lowers to (runner) |
|---|---|---|
| `[Default(0.5)] uniform float x;` | `uniform float x = 0.5;` | the material's uniform block, as now |
| `uniform colour c;` (`ColourUniforms`) | `uniform colour c;`, the compiler knows `colour` | the same `[Colour]` reflection mark |
| `float4 shade(ItemInput i)` / `shade(Canvas canvas)` | unchanged as sugar; it means `each fragment` of the host's item draw | the canvas item's fragment stage, as now |
| `ItemVertex deform(ItemVertex v)` | unchanged as sugar; the corner function of the item draw | the item's vertex stage |
| `[Grid(c, r)]` on `deform` (`DeformGrid`) | `raster grid(c, r)` in the item draw | the same cut grid |
| `[Size(n)] List<T> name;` | `list T name[n];` (decided) | a buffer, as now |
| `[Host] List<T>` | `inbox T name;` (README §6) | a host-filled list, as now |
| `[Reported] List<T>` | `outbox T name;` | a reported buffer read back by the same C# |
| `[Kept] List/Image` | `kept` on the declaration | kept across frames, as now |
| `[Shared]` | `shared` on the declaration | one copy for every stack that names it |
| `[Global]` | `global` on the declaration | the stage's global buffers |
| `Stored<T> name;` | `resource T name;` | a one-row buffer |
| `Image<T> name;` with `[Scale]`, `[Compact]`, `[Target(w, h)]`, `[DepthStencil]` | `image T name scale 0.5 compact;`, `… size w, h`, `… depth` | the same images |
| `[Asset("…")]` | `texture name = "…";` | a host texture, as now |
| `[Pass(over: n)] void f(uint i)` | `system f in G each i < n` | a compute node |
| `[Pass(threads, groups: g)]` | `system f in G groups g of threads` | a compute node with that shape |
| `[Pixels] void f(...)` | `system f in G each pixel px in <image>` | a pixels node |
| `[Draw(shade: s, copies: q)] ItemVertex f(ItemVertex v)` + `s` | `each entity`/`each row` + corner fn + `raster n corners of … as list` + `each fragment … { merge … into frame; }` | a draw node |
| `[MeshDraw(…)]`, task (`BuildMeshEach`) | `launch` + `meshlet` (README §5) | a mesh draw node |
| `[Each] void move(inout Spark s)` (`BuildEach`) | `system move in G each Spark s in sparks` | a compute node over the list |
| `[Component] struct`, `[Tag] struct` | `component`, `tag` | `xanadu.world` kinds |
| `[System(G)] [With] [Without]` | `system … in G each entity e (…) with … without …` | world systems, as `BuildWorld` makes them |
| `[Group(after: X)] struct G {}` | `group G after X;` | world groups |
| `Query<T> name;` | a named query: `query name = entity with T;` (decided) | the same query lists |
| `world.spawn / set / tag / despawn` | `spawn`, `add`, `remove`, `despawn` | the world's command buffer |
| `[Block]` structs (`Pool`, `Slots`, `Gathered`, `Events`, `Field`, `Meshes`, `Trails`) | library components, resources and systems (gpu-ecs-plan §7.1) | their lists and passes |
| `Commands` / `next.run(…)` (`BuildPicked`) | `launch` of systems the GPU picks **(user: syntax)** | picked commands, as now |
| `void graph()` | gone: groups and data order; `repeat` and `when` for the rest (D7) | the plan's node order |
| `present(colour[, depth])` (`PresentDraws`) | a library draw | the same generated draw |
| `text("…")` (`TextLiterals`) | kept: the compiler turns a string into a `Text` | the same |
| host literals (`HostLiterals`: `Words`, `Typeset`, `Screen`) | kept, as inbox kinds the host fills | the same host lists |
| fixtures (`FixtureNodes`) | `fixture name { … }` blocks, IDE only | the same |
| `[View]` | `view` on an image | the same mirrored view |
| `print`, `check` (`DebugNodes`), probes, watches, shape sites | compiler passes (phase 9) | the same IDE nodes |

---

## 5. The phases

Each phase lists its steps, how it is checked, what it deletes, and when it is done. Steps inside a phase are ordered;
phases 4 to 7 can overlap once phase 3 is done.

### Phase 0: freeze the first language

0.1 D1, D3, D6, `list` and `query` are decided; D7 and the GPU-picked `launch` syntax wait until after the doc shaders.
0.2 Finish README §2–5 (the code, the ECS, the classic pipeline, the mesh pipeline) from the decisions, so the
    language the move targets is written down before code is.
0.3 Write `Docs/xslang/grammar.md`: every declaration, header and statement the compiler owns, in one page of EBNF,
    and next to each its lowering (README principle 6).
0.4 Record baselines: a shot of every stack (`./run.sh shaders --open=<stack> --preview-shot=<png>`, a sweep
    script in the scratchpad) and a full `--visual-test=all` run. These are what converted stacks are compared with.
    Delete the stray `new_shader*` stacks first.

Done when: the grammar page exists, every **(user)** row has an answer, the baselines are on disk.

### Phase 1: the front end

1.1 Create `XSlang/XSlang.csproj` (net10.0, no `Xanadu.*` references) and `XSlang/Tests`; ban `Xanadu.*` there in
    `Directory.Build.targets`.
1.2 **Lexer**: Slang's tokens plus the new keywords; comments, strings, `#line`; every token with its file and line.
1.3 **Parser** to a typed program: declarations (uniforms, lists, images, textures, resources, components, tags,
    groups, channels, queries, fixtures), systems (group, domain, parameters, filters, `reads`/`writes`, `repeat`,
    `when`), draws (corner function, `raster`, fragment block), mesh (`launch`, `meshlet`), plain Slang items passed
    through whole.
1.4 **Bodies**: tokenised; the compiler's statements (`spawn`, `add`, `remove`, `despawn`, `emit`, `merge`, `is
    none`) found by token, not by regex, and kept with their positions.
1.5 **Checks** that need no Slang: unknown names in filters and parameters, a `merge` outside a fragment block,
    structural statements in stages that can't write, two writers of one column in a group with nothing ordering them
    (README principle 4), `with` naming nothing.
1.6 **Diagnostics** worded as Slang's (`label(line): error: …`) so the editor's problem list takes them unchanged.
1.7 Tests: one per declaration and statement kind, one per diagnostic; the prototype's hello program parses.

Check: `dotnet test XSlang/Tests`. Deletes: nothing yet. Done when hello and three hand-written stacks (a shade-only
one, a graph one, a world one) parse to the program they should.

### Phase 2: the back end to the runner

2.1 **Write down the runner's input contract**: every field of `StackBuild`, `CompiledBuild`, `CompiledShader`,
    `GraphPlan`, `GraphGroup`, `HostList` and who reads it (`Rendering/Passes/*`, `CanvasEffect`, the IDE's boards). One
    page in `Docs/xslang/`. This is the target.
2.2 **Emit plain Slang per entry**: each system, draw stage and mesh stage as its own entry with `#line`s back to the
    `.xs` file; the item sugar (`shade`, `deform`) wrapped as `SlangShaders` wraps it today (`DrawWrap`,
    `SlangShaders.Draws/Pixels`), but from the typed program.
2.3 **Build the plan from the typed program**: resources from declarations, nodes from systems, order from groups and
    reads/writes, placement (prelude / exit / mid-frame) by the same rules `GraphPlan` applies now. Reflection still
    supplies bindings and sizes.
2.4 **Compile through the existing cache** (`SlangShaders`, `SlangBatch`, `SlangCache`): entries batched as now.
2.5 **The world**: components, tags, systems, groups and queries made into what `BuildWorld` and `BuildQueries`
    make, from the typed program (D4).
2.6 **Run hello through the runner**: the shader IDE opens an `.xs` stack through `EffectPreview` and the real
    runner, not `XSlangPreview`. The balls bounce as they do in the prototype.
2.7 Tests: plans of the three phase-1 stacks compared with the plans today's path makes for the same stacks written
    the old way (node kinds, resources, order). Same plan in, same picture out.

Check: tests; hello's shot. Deletes: `XSlangPreview`, `XsRuntime`, `XsChannels`, the prototype's parser and
emitter (the hook in `SessionSystem` with them). Done when hello runs on the runner and the plan comparisons pass.

### Phase 3: the editor speaks XSlang

3.1 `ShaderStack` and `ShaderStackStore` read and write `.xs` (and `.slang` until phase 10); "+ STACK" and "+ FILE"
    make `.xs`; the shelf and the grid list both.
3.2 The compile path (`CompileSystem`, `ShaderCodeEditor.Compile`) sends `.xs` stacks to the new compiler, `.slang`
    stacks to the old one.
3.3 **Syntax and colours** (`SlangSyntax`, `SlangTokenColours`, `SlangColours`): the keywords, domains and statements.
3.4 **Completion and hints** (`SlangCompletions`, `SlangHints`, `SignaturePopup`, `HoverPopup`): components in
    parameter lists, tags after `with`, groups after `in`, inbox names after `each`, the frame's fields.
3.5 **Lint, rename, problems** (`SlangLint`, `SlangRename`, `SlangProblems`, `ProblemFixes`): from the typed program,
    not from regexes; rename of a component renames it in every header and statement.
3.6 **GRAPH board, plan inspector, resources panel** (`StackGraphView`, `PlanInspector`, `ResourcesPanel`): they read the
    plan, which is the same shape, so this is checking, not rewriting.
3.7 Live templates (`templates.txt`): rewritten for XSlang (`system`, `component`, `raster`, `inbox`…).

Check: open hello and the three test stacks, edit, rename, complete, read the GRAPH board; shots of each. Done when
writing a new `.xs` stack in the IDE is as smooth as writing a `.slang` one.

### Phase 4: the item contract and the simple stacks (wave 1)

4.1 `stage` becomes XSlang library: `ItemInput`, `Canvas`, `ItemVertex`, the frame, `sampleScreen`, `sampleDepth`, the
    globals, as declarations the compiler knows; `shade` / `deform` sugar defined against them.
4.2 Build `Tools/StackPort` (D8): `[Default(…)] uniform` → `uniform … = …`, `[Grid]` → `raster grid`, attribute
    imports dropped, the file renamed to `.xs`; anything it doesn't know becomes a `TODO(port)` line and a non-zero
    exit.
4.3 Port **`Layers/` (13), `Ui/` (7), shade-only `Game/` (17), shade-only `Learn/` (15), `Misc/ShaderBackground`**: about
    53 stacks, nearly all mechanical. Port a folder, shoot it, compare with the baselines, commit.
4.4 Port what the drawers name in code (materials picked by path in `Drawers/` and `Screens/`): check every
    `Assets/Shaders/...` string still resolves (the extension is not in the names, so this is a check).
4.5 Run the visual tests: the game's screens draw through these materials.

Check: per-folder shots against baselines; visual tests. Deletes: `ColourUniforms`, `DeformGrid` and the `[Default]`
handling once no `.slang` stack uses them. Done when every shade-only stack is `.xs`.

### Phase 5: graphs (wave 2)

5.1 **Lists, images, textures, resources** and their modifiers (`kept`, `shared`, `global`, `scale`, `compact`,
    `size`, `depth`, `view`): through to the plan's resources.
5.2 **Compute and pixel systems**: `each i < n`, `groups g of t`, `each pixel px in image`.
5.3 **Draws**: `raster` with `as list | strip`, copies from a list or a query, blend from `merge … with blend`, depth
    and stencil modes; `present` as a library draw.
5.4 **Mesh draws**: `launch` and `meshlet`, the task stage, `BuildMeshEach`'s `each: grid(…)` as a domain.
5.5 **`repeat` and `when`** (D7), and GPU-picked work (`Commands`).
5.6 **Inbox and outbox** for the existing host lists and reported buffers: `notes` (NoteCopies), `data_plot`,
    `perf_lanes`, `image_view`, `probe_lanes`, the timeline. The C# that fills and reads them doesn't change (rule 3).
5.7 **Text literals, host literals, fixtures, views** carried over.
5.8 Port, in this order, a feature at a time so each new construct gets its first user from the Lab:
    `Lab/` graph stacks (45: `indirect_compute`, `sizes`, `sized_draws`, `copies`, `cached`, `post`, `post_grade`,
    `dual_kawase`, `flood_rounds`, `meshes`, `flat_meshes`, `mesh_shader`, `task_shader`, `culled_meshes`, `lod_meshes`,
    `picked_passes`, `picked_pixels`, `gpu_graph_demo`, `graph_board`, `text_*`, `trails`, `swarm`, …), then the graph
    stacks in `Learn/` (12), `Misc/` (2), `Game/notes`, `Editor/` (5), `Games/cards`.

Check: each Lab stack against its baseline as it lands; the IDE's own views (`Editor/`) by using them. Deletes:
`PresentDraws`, `BuildEach`, `BuildMeshEach`, `BuildPicked`'s text side, `HostLiterals`'/`TextLiterals`' text side,
`FixtureNodes`' text side, each when its last `.slang` user moves. Done when no `.slang` stack outside `Engine/`,
`Games/` and the world Lab stacks remains.

### Phase 6: the GPU world (wave 3)

6.1 `world` becomes XSlang library over the keywords (D4): kinds, the flush, groups, queries.
6.2 `particles`, `scene`, `vis`, `steps` as XSlang library: their blocks become components, resources and library
    systems (gpu-ecs-plan §7.1's table is the checklist).
6.3 Port `Lab/fountain`, `Lab/particles`, `Lab/vis`, `Lab/bvh_sparks`, `Lab/swarm`, `Lab/klein_swarm`,
    `Lab/raymarch_pool`.
6.4 Access checks across stacks: two stacks' systems writing one component in one group with nothing ordering them
    is an error (gpu-ecs-plan §7.6), now checked by the compiler, not by `BuildWorld`'s regexes.

Check: the world Lab stacks against baselines; a world-heavy stack timed with `./run.sh devtools autopsy` against
before. Deletes: `BuildWorld`, `BuildSystems`, `BuildQueries`, `BuildBlocks`, the `[Component]`/`[Tag]`/`[System]`/
`[Block]` vocabulary in `attributes`. Done when the world runs only through the keywords.

### Phase 7: the engine (wave 4)

The app's own drawing runs on these, so each lands behind a full visual-test run.

7.1 **`Engine/screen_mips`** (77 lines): first, small, and every frosted panel depends on it.
7.2 **`Engine/particles`** (154): the canvas's particle fields.
7.3 **`Engine/timeline`** (518) and **`Engine/rig`** (2,309): the animator's and the timeline's stacks, with their host
    lists and reported buffers.
7.4 **`Engine/canvas`** (2,039) with `ui/layout`, `ui/glyphs`, `ui/screen`, `ui/input`: the UI's layout and drawing on the
    GPU. Port it file by file inside one branch; it has to land whole. Gate: every tool opens (`./run.sh` each target
    with `--shot`), every visual test passes, and an autopsy of the editor against the baseline shows no new cost.
7.5 `rhythm/play` and whatever the game's screens still name.

Deletes: nothing new; the old path now serves nothing but what's left in `Games/`. Done when every tool and the game
run with no `.slang` stack loaded.

### Phase 8: the library

8.1 The rewritten modules (§2) are XSlang by now, each moved with its first users; this step catches the stragglers
    (`sprite`, `shooting`, `probe`).
8.2 The plain maths modules stay `.slang`, are imported by generated Slang as today, and are checked to contain no
    storage or attributes (a test that fails if one grows some).
8.3 The library docs the IDE shows (`ShaderDocs`, the DOCS page) regenerated from the new declarations.

### Phase 9: the IDE's instruments

Each one is rebuilt as a pass over the typed program and its emitted entries, with the same UI.

9.1 `print` / `check` (`DebugNodes`) and the frame's clear.
9.2 UB, VALUE and COST maps (`UndefinedChecks`, `ValueMap`, `CostMap`, `PixelPaint`, `FrameRanges`): wrapping by
    token positions instead of text matches.
9.3 Probes (`ProbeNodes`, `ClipProbes`, `ColourProbes`, `RecordProbes`) and the clip timeline.
9.4 Watches (`WatchNodes`) and the DATA dock's views.
9.5 Shape sites and handles (`ShapeSites`, `PreviewHandles`, `ShapePicks`).
9.6 The pixel inspector, SPIR-V tab, compare, PNG, run control: these read the plan or the frame, so they are
    checked, not rebuilt.

Check: each button against a stack it was built on (UB on `Learn/fire`, VALUE on a Lab stack, COST on `Learn/clouds`),
shots before and after. Deletes: the text-based versions, as each lands.

### Phase 10: delete the old path

10.1 `StackLowering` and every lowering it calls; the text side of the build; `.slang` stack support in
     `ShaderStack`, `ShaderStackStore` and the compile path; `Tools/StackPort`; `attributes.slang`'s old vocabulary.
10.2 Docs: `render-graph.md`'s attribute sections replaced by pointers to the XSlang docs; `host.md` and
     `gpu-ecs-plan.md` brought in line; the README's "Earlier draft" removed.
10.3 Tests for removed lowerings deleted; their cases, where they still mean something, rewritten as XSlang tests.
10.4 `LineCap.txt` entries lowered for every file that shrank.

Check: grep for `[Pass`, `[System`, `[Draw`, `StackLowering`, `.slang"` across stacks and C#: nothing but the plain
library modules. Full test and visual runs.

### Phase 11: the portable project

11.1 What is left of `Slang/` that isn't Xanadu's (the Slang back end, the cache, reflection) moves into `XSlang/`;
     the editor smarts move with it or to `HostCore`, by whether they know the IDE.
11.2 The plan becomes a file: `XSlang` writes SPIR-V plus the plan; `Rendering` reads that file. This is README §7's
     portability, and it is where the CPU-side work (README §6) can start.

---

## 6. Order of waves, at a glance

| Wave | Phase | Stacks | Lines | Why this order |
|---|---|---|---|---|
| 0 | 2 | hello + 3 test stacks | ~300 | prove the compiler on the runner |
| 1 | 4 | Layers, Ui, shade-only Game / Learn / Misc | ~2,000 | mechanical, used everywhere, cheap to check |
| 2 | 5 | Lab graphs, Learn / Misc graphs, notes, Editor, cards | ~10,000 | each graph feature lands with its own Lab stack |
| 3 | 6 | world Lab stacks + world library | ~2,500 | the ECS keywords on the real world |
| 4 | 7 | Engine (canvas last), rhythm | ~5,000 | the app depends on them: last, gated hardest |

---

## 7. Risks

| Risk | What we do |
|---|---|
| The canvas port breaks every tool at once | it lands last, whole, behind every tool's shot, all visual tests and an autopsy; the old canvas stack stays until the new one passes |
| Plans differ subtly (placement, order, bindings) | 2.7's plan comparisons; per-stack shots; `--run-to` to stop a frame mid-way on both paths |
| Two compilers doubling maintenance | rule 2: each old lowering deleted the step its last user moves; phase-by-phase "Deletes" lines are the checklist |
| `graph()` stacks whose order can't be expressed | D7 settles `repeat` / `when` first; anything still left is reported, not hacked |
| Compile time grows (per-system entries) | entries batched through `SlangBatch` and cached as now; measured on `Games/world`-sized stacks before phase 6 ends |
| The editor's smarts lag the grammar | phase 3 before any wave; a stack isn't "ported" until editing it in the IDE works |
| A stack nobody remembers | the baseline shot sweep (0.4) is the list: every stack has a before picture |

---

## 8. Tracking

Each phase gets a checklist section here as it starts, one line per stack or file, ticked as it lands. Progress notes
go in this file, not in memory (agents.md).

### Phase 0, doc shaders (started 2026-12-05)

- [x] Grammar page: `Docs/xslang/grammar.md`. Its §7 lists five open points, B's first.
- [x] Open points: built as proposed, open to change (user, 2026-12-05).
- [x] Baselines: a preview shot of all 72 steps, outside the repo (`./run.sh shaders --open=Assets/DocShaders/<chapter>/<step>
      --preview-shot=<png>@40 --shot=<png> --shot-frame=60`; `--shot` only makes the tool quit). Run them one at a
      time: three at once fail to get a Vulkan device.

### Phase 1, cut to the doc shaders

- [x] `XSlang/XSlang.csproj` and `XSlang/Tests`; the build fails (XAN0500) if XSlang references a Xanadu project.
- [x] Lexer (`Lexer`, `Tokens`), parser to a typed program (`Parser`, `SystemParser`, `Syntax`), the access and merge
      checks (`Checks`), plain Slang out at the same lines (`Emit`).
- [x] `.xs` read by `ShaderStack` (`IsFileName`, `Held`, `IsStack`); shade-only `.xs` stacks compile (batch A).

**Where XSlang is lowered.** The body string is what every consumer passes around (materials, previews, tests), so
`ShaderStack.Compose` joins `.xs` files as written under their `#line 1 "stack/file.xs"` marks, and the compile lowers
those sections: `XsStack.Lower` in `Slang/XsStack.cs`, called from `StackLowering.Lower`. It parses and checks the
sections, then puts each back as plain Slang at its own lines (`Emit.Plain`). It refuses anything the back end doesn't
build yet, naming the line.

### Ports

- [x] **Batch A** (36 steps): renamed to `.xs`, `static const` written `const`. Shots against the baselines: the still
      steps match pixel for pixel; the moving ones match by eye (the preview's time is the wall clock's, so frame 40
      is never the same moment twice). Prose unchanged: those pages name no old syntax.
- [x] **Batch B** (16 steps): `image`, `cached`, `previous`, pixel systems, `reads`, `present(shown);`. Converted
      by a one-off script (scratchpad, not kept). Prose: `Caching`, `RememberingFrames`, `Filters`.
- [x] **Batch C** (`marble`, 6 steps): `list`, `resource`, `once`, `each i < n [max m]`, `writes`. Steps 1–4 match the
      baselines pixel for pixel; 5 and 6 differ only in the clock's digits and the sliding pad. Prose: `MarbleGame`.
- [x] **Batch D, steps 1–2** (`crowd`, `memory`): the draw (grammar.md §4) and `each row`. Built in
      `Slang/XsDraws.cs`: a draw's body becomes a namespace at its own lines (its domain's variables are per-thread
      statics set from `copy` in both stages, `item.corner(k)` hands back the quad's corner, the fragment block is a
      function returning what it merges), plus two wrappers after its brace as the vertex and shade entries. Only
      `raster 4 corners of f as strip` (the item's quad) and `merge … into frame [with blend m];` are built; the rest
      say so. A draw over a list's rows reads them, so it orders after their writer. A row system is a function taking
      its columns plus a pass function that reads the row, calls it and writes back the `out`/`inout` columns. Shots:
      both match the baselines by eye (moving). Prose: `FirstParticles` steps 1–2.
- [x] **Batch D, steps 3–6** (`life`, `forces`, `looks`, `pointer`): the world, phase 6 pulled forward (user,
      2026-12-05). Built in `Slang/XsWorld.cs`: `component` is the struct plus its kind number, `tag` an empty struct,
      `query` a `Gathered<Entity>` block at its declaration, `system … in G each entity e (cols) [with/without]` a
      body function at its lines plus a wrapper over the world's rows in a generated tail (`WorldSystem.Wrapper`,
      shared with the old path, which adds its attribute), `spawn`/`add`/`remove`/`despawn`/`is none` library calls
      on `world`. Typed parts: the world and each query are blocks laid by `BuildBlocks.Lay` (no declaration text),
      each group ends with `BuildBlockCall`s the plan turns into calls of `xanadu.world`'s flush passes (library code,
      old syntax, called by name: the user's answer 2), then the queries' fills (`BuildQueries.Fills`, shared). The
      groups (`GraphGroup[]`) come out of `XsStack.Lower` for `WorldFrame`. A draw `each entity e (in T t) in q`
      copies over the query's count and reads each column with `world.get`. Not built: `spawn` with kinds, a stack's
      own group (no `group` declaration yet), an entity system without `in`. Shots: all four match the baselines by
      eye. Prose: `FirstParticles` (intro, steps 3 and 5). Tests: `Slang/Tests/XsWorldTests.cs`.
- [x] **Batch E** (`mesh_shaders`, 6 steps): grammar.md §4's mesh draw, built as proposed (open: §7.5).
      `Slang/XsMeshDraws.cs`; `MeshPart.nth` (the launch number, set by the mesh wrappers for every mesh draw) replaces
      the old path's `uint nth` parameter. Shots: all six match the baselines by eye (time turns the stars and moves
      the wave). Prose: `MeshShaders`. Tests: `Slang/Tests/XsMeshDrawTests.cs`, `XSlang/Tests` (meshlet parse).

**Phase 0's scope is done: every doc shader is XSlang.** Next by migration.md: the rest of phase 3 (the editor), then
the waves of §5 over `Assets/Shaders`.

### Phase 3, started

- [x] 3.3 colours, the keyword part: `SlangSyntax.Tokens(…, xslang:)` colours XSlang's own words (`system`, `each`,
      `once`, `reads`, `list`, `raster`, …) as keywords in an `.xs` file only; the editor host learns which from the
      tab's file (`SlangEditorHost.Load`). Words a body also calls (`max`, `add`) stay out. Checked by a shot of
      particles/2_memory in the IDE.
- [x] 3.1, the making part: "+ STACK" makes `shade.xs`, "+ FILE" names files `.xs` (`ShaderStack.FreeName`), a
      rename keeps the file's extension, and the shelf lists a folder holding only `.xs` files
      (`ShaderStackFolders` uses `ShaderStack.IsStack`). The presets are XSlang (`StackPresets`: Empty, Shade, Deform,
      System, Image pass, Mesh, Particles); nothing says when they run, so `InGraph` went. The old Mesh preset (a
      `Meshes` pool built by passes) is a meshlet star now; the pool comes back when blocks are XSlang (phase 8).
      `DeformGrid` leaves a `[Grid]` deform as it is beside XSlang systems, as beside a `graph()`. Checked by shots of
      each preset in a scratch stack.
- [x] 3.7 live templates: `list`, `image`, `system`, `pixels`, `draw`, `component`, `query` added to
      `Assets/Shaders/templates.txt` (the old ones stay while `.slang` stacks do).
- [ ] The rest of phase 3: 3.4 completion and hints, 3.5 lint, rename and problems from the typed program, 3.6 the
      boards checked on `.xs` stacks (the footer already names .xs and systems).

### Phase 4, wave 1 (2026-12-05)

**On "matches by eye" (corrected 2026-12-05):** earlier entries here said "pixel-identical", from a compare script that
looked only at alpha (Pillow's `getbbox` on RGBA). Rechecked in colour: preview time isn't pinned to the frame, so an
animated stack's shot differs from run to run even unchanged (two shots of one untouched stack differ). Every differing
pair was looked at side by side: the same picture at a slightly different moment. Static stacks still compare exactly.

- [x] `uniform T name = value;` (grammar.md §2): the value becomes Slang's `[Default(…)]`, numbers from a
      constructor, a library name as written; a uniform with both is refused.
- [x] 4.2, cut down: D8's port was a one-off script (outside the repo), not `Tools/StackPort`: `git mv` to `.xs`,
      `static const` → `const`, `[Default(…)] uniform` → `uniform … = …`. Nothing in the 53 stacks needed more.
- [x] 4.3 the 53 shade-only stacks (`Layers/` 13, `Ui/` 7, `Game/` 17, `Learn/` 15, `Misc/ShaderBackground`): each
      shot before and after its port, preview and full frame. All matching by eye but `Ui/window_icon`'s preview,
      which turns with `time`.
- [x] 4.4 the drawers name stack folders, never files, so every `Assets/Shaders/...` path still resolves.
- [x] 4.5 visual tests: all pass.
- [x] Not shade-only, so not in wave 1: `Game/notes` (the host's looks: `inbox Shown looks[LOOKS];`) and
      `Learn/tour_bends` (`raster grid(31, 17) of corner`). Bends' shot is matching by eye; notes checked in play
      (`./run.sh game --play`) against the old stack, the same but for the song's time.
- [x] The stray `new_shader*` stacks (eight copies of the "+ STACK" template) deleted.
- [x] Wave 2, the shade-only stacks outside wave 1's folders: `Editor/waveform`, `Lab/post_grade`, `test_card`,
      `text_line`, `text_wave`, `view_scene`, `TextParticles` (the "+ STACK" template under a name: kept). All
      matching by eye.

### Phase 5, started (2026-12-05)

**`Assets/Shaders/Lab` deleted (user, 2026-12-05): "stop wasting time on the lab, nuke all its shader stuff".** Every
Lab stack is gone, ported or not, with what existed only for them: `LabStacks`, the shader tool's still thumbnails
(`StillSystem`, `Still`), the Labs tool's CHESS tab, and the tests that compiled Lab stacks (`StackGraphTests`,
`VisTests`, three `WorldTests`; `ProbeNodeTests` and `WatchNodeTests` now carry their own snippets). `graph_board`
was the shader editor's graph underlay, not an experiment: it moved to `Editor/graph_board`. The Lab entries below
are the history of what each construct was first built for; the constructs stay.

- [x] 5.4 without blocks: `Lab/mesh_shader`, `Lab/task_shader`, `Lab/text_letters` are meshlets (`launch grid`,
      `count`, a shape); the cell `c` is set in the count function and the fragment block too. Matches by eye.
- [x] `present(shown, depth)`: the depth through `SV_Depth`, pixels with no colour writing none. `Lab/trace_wave`
      (`groupshared`, `group.thread` in a pixel system, as plain Slang) uses it. Matches by eye.
- [x] 5.6 `outbox T name[n];`, the `[Reported]` list. `FrameRanges` keeps an XSlang stack's ranges in one, rolled by a
      `once` system (the IDE's VALUE and COST maps on `.xs` stacks with systems; the sweep in `PixelMapsTests`).
- [x] `Editor/data_plot`, `Editor/perf_lanes`: inboxes read by a pixel system. Matches by eye.
- [x] Reserved names (grammar.md §2): `print`/`check` keep their ring and checks in outboxes cleared by a reserved
      `once` system, run first, as the ranges are; bodies use them unnamed. The UB sweep (`UndefinedChecksTests`)
      passes on the `.xs` stacks again.
- [ ] Waiting on a decision: stacks that declare a library block (`Meshes`, `Pool`, `Field`, `Gathered`, …): how a
      block is declared in XSlang (phase 8 rewrites them as library components; until then, a declaration for an
      old-syntax block?). `Learn/tour_mesh*`, `beat_tunnel`, `ocean`, `planet`, `fold_on_beat`, `Lab/meshes`, …
- [x] 5.1 `shared` lists, resources and images, `view` images: `Lab/shared_paint`, `Lab/shared_look` (shot as a pair,
      `--beside`), `Lab/view_mirror`. Matches by eye.
- [x] Image sizes: `scale s` and `[w, h]`; a pixel system over a sized image covers it. `Lab/post` ported,
      matching by eye.
- [x] `clear v` on images. `Lab/trails` (kept, previous), `Lab/cached` (cached, clear), `Lab/copies` (a `once`
      system counting into a resource that a draw's `each n < lit` copies from, indirect). Matches by eye.
- [x] Draws into images: `merge … into img;`, several images from one fragment; `once` draws. `Lab/sized_draws`
      (a fixed 512 x 512 target, a two-image half-size G-buffer) is matching by eye.
- [x] `Lab/swarm` (its `made` flag, read before the system that set it, became "a dot of no size isn't made yet"),
      `Lab/grass_field` (a task stage over a 16 x 16 launch grid). Matches by eye. `StackGraphTests`' swarm test
      now compiles a snippet of its own; the fixture's other tests still compile Lab stacks by name (agents.md: to
      convert when touched).
- [x] `Lab/dual_kawase` (scaled images, a pixel system each step), `Lab/graph_board`, `Lab/klein_swarm`.
      Matches by eye. Watches got an XS form: outboxes and copy systems in a `watch (generated).xs` section, an
      image copied by a pixel system over the fixed-size shared watch image.
- [x] `after` works: it was parsed but never ordered anything. A system waits on what it names, and two writers of
      one thing are fine once an `after` (direct or through others) says which goes first; without one the error names
      them both. `Lab/indirect_compute` (a count gathered on the GPU, two systems over GPU counts), `Lab/raymarch_pool`
      (a row draw a sphere each), `Lab/raymarch_tiled`. Matches by eye.
- [x] Phase 7.1 pulled forward: `Engine/screen_mips` (six pixel systems over scaled images) with `precise` and
      `compact` on images. The editor shot matches exactly; song select's frosted panels match by eye.
- [x] Built-but-open: `each i < n in groups of k` (the workgroup), `outbox T name;` (one row by its plain name),
      and `after` putting a reader before a writer (it reads what the frame had before that writer). Ported with
      them: `Lab/chess` (a root a group, `build()` order kept with `after`), `Lab/layout_sizing` (512-thread groups,
      `groupshared`), and `Editor/image_view` (`latch` reads `heldInfo` before `measure` writes it; `measure` is now a
      `once` system; `probe` and `stats` one-row outboxes). Static shots compare exactly; image_view's shot is its
      empty view (watching an image isn't exercised in a shot). Left: `Lab/layout_scaling` (loops in `graph()`: D7's `repeat` is built now).
      Pixel-system bodies used `i.screenUv` / `i.pixel`, the lowering's own names: `Pixel` now carries them
      (`px.screenUv`, `px.screenPixel`) and post, dual_kawase, shared_look, shared_paint, view_mirror and image_view
      use those.
- [x] `Lab/fountain` on XSlang's world (component, tag, query with a tag, spawn/add/despawn, a draw over the query).
      Matches by eye (a random sim). Not yet: `Lab/bvh_sparks`
      (a world group of its own, `[Group(after: Sim)]`, and `globallycoherent` lists), `Editor/probe_lanes` (a shared
      outbox, and the probe instrument's XS form, 9.3).
- [x] Blocks built (`block T name[n] [cached|shared];`, laid by BuildBlocks.Lay as before) and a meshlet's `counts v`
      (built as proposed). Ported: `Learn/beat_tunnel`, `fold_on_beat`, `ocean`, `planet`, `tour_mesh`, `tour_mesh_2d`,
      `tour_mesh_more`, `tour_mesh_overlap` (a one-off script: the page-building pass in groups of 128, the counted
      mesh draw launched a page a copy). Match by eye (they turn with time). `repeat` over one round makes one loop of several
      systems: `Lab/layout_scaling` ported (its graph written out as systems in an after chain; keep and clearAll, called
      at several points, are several systems calling one function). Matches exactly (static).
- [x] A block's pass at the top level (`field.spread(fade, spread);`, decided), resolved inside `when` and loops too.
      The world's groups now come first in the order, so a stack's own system after them never waits in a loop.
      `Lab/particles` ported (fountain, fireworks, trails; a helper named `spawn` renamed `bear`, the keyword). Matches by
      eye at frame 200 (a random sim).
- [x] `list … host` and `list … cached`; early depth (`raster … ordered`, `merge … into frame opaque`). `Lab/osu_slider`
      ported (a counted, task-launched meshlet a slider, opaque and ordered, then an opaque backdrop). Matches exactly.
- [x] Phase 7.2: `Engine/particles` (the canvas's particle fields): the ring of particles a `list … host` the GPU
      steps, the effects and mesh corners unsized inboxes, `live` a `Gathered` block, the quad and mesh draws picked
      with `when meshTris …`, both `ordered`. The Labs PARTICLES tab matches by eye (random bursts).
- [x] Phase 7.3, timeline: `Engine/timeline` ported. Decided with it (user, 2026-12-05): `outbox T name[];` (the host
      sizes it) and `fixture name { values; sizes; systems }` (grammar.md §2). The IDE's fixture preview compares
      exactly; the editor's timeline exactly; the animator's by eye (it plays).
- [x] Phase 7.3, rig: `Engine/rig` ported (nine files). Built with it: `list T name[];`, a list the host sizes and the
      systems fill (the old unsized `List<T>`), following `outbox T name[]`; built-but-open. Grouped passes read their
      group and thread from the index (`i / CLOTH_THREADS`, `i % CLOTH_THREADS`) instead of `dispatch`. `rigDraw` keeps
      the old one-triangle-a-copy trick: the quad's six vertices, picked by `item.corner(q).index % 6`, the second
      triangle collapsed. Open: `raster 3 corners of f as list` (a triangle a copy) would say it directly. The
      animator matches by eye (its idle clip plays).
- [x] `Misc/ghost_trail`: `[History(x)] list T name;` (a list's other half, its source's size) and a mesh draw
      merging into several images (draws' merges shared in `Slang/XsMerges.cs`). Matches by eye (the tumble builds
      up from `dt`).
- [x] `Misc/patterns`: a block's library schedule lent a system (`motif.rebuild(make);`, `tiles.lay(place);`; XSlang's
      block calls now reach the old path's schedule inliner) and a meshlet launched over a block's rows (`launch row at
      in tiles`). Both built-but-open. Matches by eye (the view turns with time).
- [x] `Games/cards`: `[Words]`, `[Typeset]` and `[Screen]` on unsized inboxes (HostLiterals takes the XSlang form);
      three counted draws over the frame in an `after` chain. The shot compares exactly.
- [x] `Editor/probe_lanes`: `[Shared] outbox` (the clip probe's list); its four passes an `after` chain (three write
      `range`), the draw's fragment reading `i.canvas`. Not checked by eye: the lanes panel is off (`ProbeNodes.Motion`
      is false), so only `ProbeNodeTests.TheLanesStackCompiles` covers it. The probe instruments still write old
      attributes into the stacks they instrument (9.3).
- [x] Phase 7.4, the canvas: `Engine/canvas` ported (eleven files), on the constructs decided for it: `when` asked each
      round of a `repeat` (the large path's fit, deepest level first, skipping unmarked levels), `each k given by host`
      (`prepass`, `ordered`), `each i in chunkCount groups of 64` (`expand`), `texture` (its eight and the glyph pages;
      `Game/note_background` too), fixture `draw.copies` / `draw.screen`, and `[Host] list T name[];` (`instances`). Its
      `graph()` is a chain of `after`s with `when`s. The editor's shot compares exactly; song select matches by eye (its
      notes drift and its bars follow the audio). **No `.slang` stack is left.** Not checked: the IDE's FIXTURE preview of
      the canvas (`--fixture=smallTree`) never reaches its shot, before the port as after.
- [ ] Waiting on more than one construct: `Lab/gpu_graph_demo` (a depth-only image, `Image3D`, `sampleScreen`, a draw
      over the presented frame). Waiting on block declarations (`Meshes`): `Learn/planet`, `beat_tunnel`,
      `fold_on_beat`, `ocean`, `tour_mesh*`, `Misc/ghost_trail` (also `[History]`), `Lab/scene_room`,
      `Lab/forward_deferred`.
- [x] D7 built: `repeat r < n` and `when v` (systems and present). `Lab/build_bars` (repeat), `Lab/sizes` (when; its
      present of the quarter-size `glow` needed present of scaled images, now PresentDraws' lookups; and its sheet
      drawn after the presents). Frame draws now run after the presents. Match by eye (both animate).
- [x] 5.5 built: `launched by` a `block Commands` (picked compute and pixel systems; picked draws not built). `Lab/picked_passes`,
      `Lab/picked_pixels` ported. Match by eye (the pick follows time).
- [ ] Not built: `[Asset]` (`Lab/bindless`),
      `Editor/probe_lanes` (shared, reported), and the probe, shape-site and fixture instruments (9.3–9.5), which still write
      old attributes.
- [ ] 9.2 gap: the COST and VALUE maps paint draw fragments and plain functions taking `ItemInput`, not an XSlang
      pixel system's body (`trace_wave`, batch B's steps show no map).
- [ ] Deletes once no `.slang` stack uses them: `ColourUniforms`, `DeformGrid`, the `[Default]` handling.

### Phase 10, done (2026-12-05)

- [x] 10.1 The old attribute path is gone: `BuildDeclarations`, `ImageDeclarations`, `BuildSystems` + `RowSugar`
      (`[Rows]` systems), `BuildEach`, `BuildMeshEach`, `FixtureDraws`, `WorldGroups`, and `graph()` reading. Stacks
      are `.xs` only (`ShaderStack`, the history folder, the templates; the `graph` template went). `attributes.slang`
      keeps only what is still read (`[Default]`, `[Fit]`, `[Options]`, `[Colour]`, `[Global]`, `[Grid]`,
      `[Translucent]`, `[Target]`, `[Asset]`). The prototype (`HostCore/Tools/ShaderEditing/XSlang/`, its
      `SessionSystem` hook, `IEditorPreview.UseKeys`, `CanvasPipelines.Device`) went with it, overdue since phase 2.
      `StackLowering` stays as the chain of the IDE's instruments (debug prints, ranges, probes, shape sites, watches,
      gridded deforms, host literals, fixtures) in front of `XsStack.Lower`: they are features, not the old syntax.
- [x] 10.2 Docs: `render-graph.md` describes the runner in XSlang terms and points to grammar.md for spellings (the
      `Systems over rows` and `Each` sections went; Lab references dropped); `host.md`'s live mentions;
      `gpu-ecs-plan.md` gets a syntax note at its top; the README's earlier draft is gone, §2–5 point at grammar.md
      and its portability section is §7. grammar.md's middle column is now "Old attribute DSL (deleted)".
- [x] 10.3 Tests of removed lowerings deleted or rewritten as XSlang (`PickedPassTests`, `IndirectComputeTests`,
      `SizedDrawTargetTests` and others ported); the shipped-templates test expects the XSlang templates.
- [x] 10.4 No line-cap warnings.
- Runner features with no XSlang front end now: GPU-picked pixel systems and draws, and picked systems with
  arguments; a stack's own world group (only the library's are named); `[Asset]` (bindless). The 9.2 gap stands:
  COST and VALUE don't paint an XSlang pixel system's body.
- Check: all four suites green, visual tests green; editor, song select, animator and the IDE (`Learn/tour_bends`)
  shot and drawn as before.

### Batch B's back end (built 2026-12-05)

`Slang/XsBuild.cs` and `XsStack.Lower`, as planned below; `StackBuild.From(code, BuildParts)`; tests in
`Slang/Tests/XsStackTests.cs`. The plan the runner reads is `StackBuild`. Today its constructor reads everything from text by regex; the XSlang
path hands it the parts instead (the "input side replaced" of §2):

1. `StackBuild` takes its buffers, images, passes and schedule steps from a `BuildParts` record when given one,
   reading text only when not; `StackBuild.From(code, parts)`. Everything after the reading (count buffers,
   `OverImage`, `ImagePacking.Apply`) stays shared.
2. `XsStack.Lower` runs **last** in `StackLowering`, so the offsets it records are the final text's. The old
   lowerings find nothing of theirs in XSlang sections (no attributes, no `graph()`); the kept ones (`TextLiterals`,
   `DebugNodes`, …) work on them as on any Slang.
3. Per construct (grammar.md §2–4): an `image` becomes a `BuildImage` whose span is the declaration's (so `Rewrite`
   swaps in the binding); `cached` is `ImageLife.Cached`, `previous` a history (`Source`). A pixel system becomes
   `void name(ItemInput i, Canvas canvas) { Pixel px = …; body }` at its own lines plus a `BuildPass` with
   `Pixels = (8, 8)`; `px.value` lowers to `image[px.at]`. `present(shown);` becomes the draw `PresentDraws` makes
   today (its generator, called from the typed side) and a `BuildPresent` step. The steps are ordered from
   `reads`/`writes` (writers first), `present` last.
4. The pixel row (`Pixel`: `at`, `canvas`, `centred`, `size`) goes in `xanadu.stage` as an XSlang support type.
- [x] Prose read. Pages that name old syntax, and what they name:
  - `Caching.cs`: `[Cached]` (step 3).
  - `Filters.cs`: "two passes" and "Pixels" in the intro and step 2 (words, not syntax: reread when B lands).
  - `RememberingFrames.cs`: `[History(shown)]`, `graph()`, "the pass" (step 2).
  - `MarbleGame.cs`: `Stored<Marble>` (step 2).
  - `FirstParticles.cs`: `[Pass]`, `[Draw]` with copies (intro); `copies: 400`, `copy` (1); `List<Dot>`, `[Each]`,
    `[Draw(each: dots)]`, `graph()` (2); `[Component]`, `world.spawn()`, `world.despawn(e)`, `Query<Spark>` (3).
  - `MeshShaders.cs`: `[MeshDraw]`, `[Draw]` (intro, 2, 3); `each: grid(5, 1)`, `each:`, `count:`, `copies:`,
    `task:`, `m.thread` (4, 5, closing).
  - Batch A's pages (`FirstBox`, `Beams`, `MovingToTheBeat`, `Flares`, `LinesAndText`, `Mirroring`) name none.
