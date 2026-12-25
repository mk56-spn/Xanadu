# Frame lists: the Spine's new syntax

> This file holds what is left to do (§1), the rules, and the language reference (§5–§8, cited by number in the code). Finished work is
> in git. Every module in `Assets/Shaders/Spine` is written this way.

## 1. What is left, in order

1. **The rest of the libraries and panels**, written fresh as each is needed. An old module is a reference for what it must do, not a shape to keep, and is dropped if no longer wanted.
   - [x] ~~All `Spine/ide` panels and libraries~~ (`Frames/ide/frame`): `ide.page`, `ide.headings`, `ide.manual` (on `ui.document`), `ide.requests` (verbs 64–67 for code panel), `ide.game_panel`, `ide.explorer` (`ui.tree`, demo `learn/tree`), `ide.world`, `ide.resources`, `ide.inspect`, `ide.output` (`ui.lines`), `ide.perf`, `ide.data` (`ui.table`), `ide.projects`, and `ide.code` (`ui.code_view`, tabs and status bar). (`ide.words` isn't needed: frame lists have string literals.)
   - [x] ~~IDE opens a frame-list world~~ (`IdeWorld` compiles `ide.frame`, sends `idePageWas`, `ideNamed` keyed by rename count and item key, `IdeWorldTree` reads `ideWorldOpens`, `ide.explorer` lets go on `FocusText`).
   - [x] ~~GPU code chrome~~ (`IdeCodeChromeLink` + verbs 64–67 `ShowCodeTab`, `CloseCodeTab`, `SplitCode`, `CloseCodeView`; CPU tab strip `EditorTabs` and status bar `EditorChrome._bar` skipped in IDE mode; docs pages without an `IdeWorld` keep them).
   - [x] ~~Switch-time follow-ups~~ (`SpineRunner` preserves `_begins`/`_cutShort` across frame-0 pool overflow readback gap; `ide.data` `DataPanel` transparent so image `HostPlace` shows through; `ide.frame` compiles cleanly with `watch: true`, `SpineWatchGpuTests.IdeFrameCompilesWithWatch`).
   - [x] ~~Minimal single-look example~~ (`Assets/Shaders/Spine/learn/canvas.xs`); old `Assets/DocShaders` conversion dropped (obsolete pre-Spine examples).
   - [x] ~~`touch`~~ (`engine.touch`: `FindTouches()`, `Touching`, `TouchStarted`, `TouchEnded`; demo `learn/touch`).
   - [x] ~~`physics`~~ (`engine.physics`: `Step()`, bodies, joints, ropes, soft bodies; demo `learn/physics`).
   - [x] ~~Rich text~~ (`engine.font`, `engine.rich.rich` with `path`, `kinetic` and `edit`; demos `learn/rich`,
     `learn/rich_effects`).
   - [x] ~~`render`~~ (`render.scene`: `LightScene()`, `sceneTarget()`, `LitMesh`; demo `learn/render`). `Spine/render/layers`,
     the 2D item effects, wait for a 2D item library.
   - [x] ~~Particles~~ (`engine.particles`: `Update()`, `Burst` and `Stream` calculated in the vertex shader, `WorldParticles` as
     entities; demo `learn/particles`).
2. **Tools:**
   - [x] ~~Graph, PERF, step cut, inspector, and error labels on call paths~~ (`Doll1Step.Path`/`Label`, `SpinePlanCache` v10, `SpineDisplay`, `SpineGraph`, `SpineSteps`, `SpineInspector`, `SpineWorldFullException`).
   - [x] ~~Outline, syntax, completions, lint, step markers, and late-read warnings~~ (`SlangOutline`, `SlangSyntax`, `SlangCompletions`, `SlangLint`, `Bodies.cs`, `EditorBands` step markers, `FrameLateReads` honoring `[LastFrame]`).
   - [x] ~~Symbol rename in frame-list files~~ (`FrameRenameTests`): prefabs, singletons, `ref` parameters, fields read through a prefab.
   - [x] ~~Compiler warnings in the IDE's problem list~~ (`SpinePlan.Warnings`).
3. **The swap** is done: the old modules are deleted, the engine boots without a world of its own (the canvas draws all of the
   CPU UI), and frame lists are all the Spine compiles: the runtime's tests are written in them, and the old syntax's front end, its
   half of `SystemParser`, its packages, and the back end's `repeat` rounds, ranges in `where` and stencil modes are deleted. The canvas
   stacks (`Assets/Shaders/Game`, `Ui`, …) keep the rest of `SystemParser`. Left:
   - [ ] Not ported, written fresh when wanted: gameplay, swarm, the mannequin, `ui.ui3d` and its gizmos, timelines, rigs,
     2D item effects.

## 2. The rules

1. **A system is a function.** Its parameters say what it runs over.
2. **`Frame()` lists what runs, in order.** Lists call systems and other lists. A game's order is in `frame.xs`, with
   its `Start()`.
3. **A plain `=` happens now; `cmd.` happens when the call ends**, before the next call starts.
4. **A line that describes memory, not the game, is the engine's job.** Sizes are given only for what the game fills.
5. **Standard names.** Components in `components.xs`, then `prefabs.xs`, `singletons.xs`, `events.xs`, `frame.xs`, and a
   file for each feature's systems and looks. Large projects prefix them: `combat_components.xs`.
   - **Names are plain and literal.** A system is a verb and its object (`UpdateHud`, `SpawnNotes`, `HandleClicks`), a
     component or field is the thing it holds (`position`, `maxOffset`), a constant is a limit or a unit
     (`MaxCodeTabs`). No metaphors, no personification. Comments follow the same rule.
6. **Every dispatch is paid for, even an empty one.** Where two designs read the same, the one with fewer dispatches
   wins (§8). Barriers between dispatches are free (§9).

## 3. Limits and gaps

**Never tried**
- A real keyboard and mouse in the fields and menus; everything so far ran on input tapes.
- The launcher with a real pack: warps, delays and holds have run only on generated charts. The judging windows, percentage points and the
  loader's handling of negative tempos are from memory, not checked against StepMania. Combo counts notes, where StepMania counts rows.

**Text**
- A `Text` holds 64 characters, so a field does too, and a menu item's label shares them with its shortcut. The status bar cuts
  the 128 the host sends.
- A `Text` draws only the font strip's characters, ASCII and 32 more; any other is '?'. Rich text draws from outlines.
- Rich text shapes Latin, Greek and Cyrillic only: no right-to-left, CJK or Indic. Emoji are monochrome, and joined
  emoji and flags show as separate glyphs. It is cut by `DrawRect.cut`, not by its box.
- A rich text holds 2,048 bytes of markup; a tag is 64 bytes at most and tags nest 16 deep. `rich.Update()` is about
  ten calls a frame even when nothing changes.
- A rich edit field should hold plain text. Its typed-character inbox, clipboard, IME, double and triple click, Up and
  Down and Ctrl word moves have never been tried.

**Widgets**
- `WidgetLook` counts about 1,500 cycles a pixel even for a plain background (`Tools/Bench`): mostly the waits of
  fetching `Box`, `Style` and `Text` (two dependent loads each), which pixels in flight overlap. Summed, a full-screen layer is
  about 3,000M cycles a frame (`learn/dock` 6,800M). Cut it if the IDE's frames show it.
- Layout gives all of a parent's children to one thread: 50M cycles for a list of 60 rows. A list of thousands should hold only the
  rows in view, as `ui.tree` does.
- `ui.tree`: 6 trees of 4,096 items, with paging (`setPage`, `openKey`, `folds`, `openKeyAt`, `topRow`, `visibleRows`,
  `totalRows`, `filterLength`, `filterWord`, `takeKeys`, `letGo`, `Dimmed`, `DepthShift`). A filter matches anywhere in the name, ignoring case
  for ASCII only. An open set full after 8,192 different folds ignores more. `TreeRowLook` counts about 3,200 cycles a pixel.
- `ui.lines`: 4 lists of 512 lines (swatch, optional head column, up to 64 characters of words), 48 row widgets per list.
- `ui.table`: typed columns (`uint`, `int`, `float`, `bool`, `entity`, 1–4 lanes, hex toggle), 64 columns, 65,536 words per
  page with paging over `total`, 48 row slots × 12 visible columns, pinned column 0 with Shift+wheel horizontal scrolling.
- Page Up, Page Down, Home and End scroll what the pointer is over, not what has the focus; a focused field or tree takes them itself.
- A menu taller than the target is cut, not scrolled. A right-click outside an open context menu only closes it.
- Fields have no undo within an edit; Escape undoes all of it. Cut and Copy aren't dimmed when nothing is selected.

**Touch**
- A table short of room holds the whole world until it has grown (§7.1), 2 to 3 frames a table. A big scene's first frames can be held several
  times, a table after another.
- `ballCast` and `rayCast` see the shapes as `FindTouches` last filed them, so before this frame's physics step moved them.
- Rows dropped while an event stream grows are lost, so a game that counts `TouchStarted` against `TouchEnded` can drift.
- A shape record is about 130 bytes and there is one for each entity id, 40,960 (5 MB) from the start.

**Physics**
- `physics.Step()` is one step: call it once in the game's `FixedStep`. What a step can't keep up with is `GameClock`'s to drop (§7.1).
- A run plays the same each time, whatever the frame rate (§7.1), on one kind of GPU and driver. Other GPUs aren't tried.
- A soft body wedged between two things that push it (`learn/physics`: a post and the seesaw) may never fall asleep.
- A sleeping body doesn't notice a wall whose Position is written by hand until the gap is 2 cm. Move it as a `Mover`, by its Velocity.
- A body takes about 200 bytes and its components 160, a touching pair of bodies 740 (1,060 in 3D), a joint 300; tables double when
  three quarters full.
- 3D has been tried with a tower, a tumbling box and a rolling ball, not with 3D joints or large piles.
- Cycles summed over all threads for one step (`Tools/Bench`, pyramids of 55 crates): 1,000 bodies 750M, 10,000 awake 20,600M, 10,000
  asleep 10,500M, of which finding contacts and preparing them is 7,800M and isn't skipped for sleepers.

**Particles**
- Calculated particles take no memory and have no cap. A stream keeps 14 places of its path (one each 1/13 of its longest
  life) and curves between them, so quicker turns and changes of `rate` are smoothed, and its longest life can't grow later.
- World particles: 50,000 at most in the world, the oldest replaced (`particles.World.count`, `.replaced`). A row is 48 bytes, since
  rows are 16-aligned. 50,000 use about 10 MB of the room a new world already has.
- They feel `engine.touch` shapes through a grid of `engine.particles`' own (`findShape`, `meets`), as `touch` has no public search. A
  world of over 8,192 shapes is held while that grid grows. Stuck particles don't follow a shape that moves.
- Each kind draws every world particle and skips those of other kinds, so many kinds cost corners.
- In 3D, `engine.mesh` shapes are drawn over all particles on the same target, also those in front of them.

**Render**
- `LitMesh` geometry casts no shadow and no ray sees it; only `engine.mesh` shapes with a `Material` are traced.
- Every ray tests every shape behind a bounding-sphere skip, 576 probes of 32 rays each frame included. A cluster
  holds 32 lamps and the probe grid is 24x4x24. Curved mirrors have a dashed dark fringe on their silhouettes.
- GPU cost has not been measured, for `render` or rich text.

**Compiler and host**
- A singleton named like a library's struct is an "ambiguous reference".
- Named arguments (`touch.Shape(radius: 5)`) work in spawns and prefabs, not in ordinary code.
- A `Start` that gives commands itself is code, so it can't also call `[Threads]` systems: give the commands in a system of their own.
- A system called twice compiles as two shaders, unless the calls are alike but for a whole number passed first and it gives no
  commands, as a `for`'s rounds are.
- `[Threads(n)]` systems that spawn get their entities' ids in the order the threads ran, which differs from run to run.
- A replay reads song files again, so an answer may land in another frame than it did.

## 4. What reads badly

For the user to judge; the syntax changes wherever it says so.

Nothing open here right now.

## 5. Syntax

### 5.1 Systems

| Was | New |
|---|---|
| `once` | `void UpdateSongTime()` |
| `each entity e (inout T t, in U u) with A without B` | `void Move(Entity e, ref T t, in U u, A, !B)` |
| `with Note` + its components | `void MissPassed(Note n)`: entities made from `Note` or a prefab built on it; `n.time` |
| `each fragment px of entity e (in T t) with A` | `colour TapLook(Tap t, Pixel px)`, its colour returned |
| `each i < n` | `[Threads(n)] void Clear(uint i)` |
| `groups n of k` | `[Groups(n, k)] void Scan(uint group, uint thread)` |
| `each event h of Hit` | `void CountJudgements(Judged j)`: one thread per event |
| `at<T>(target)` on an event's target | `void JudgePresses(Lane l, Press[] presses)`: each entity's events this frame, or all of them when the event's first field is no `Entity` |
| `each relation b of Buff of entity e` | `void TickBuffs(ref Buff b, Entity owner)` |
| `where Team == 2u` | `[Where(Team == 2)]` |
| `each meshlet m (81 corners, 128 triangles) of entity e (in T t) parts f(t)` | `[Meshlet(81, 128, f(t))] void Place(Meshlet m, Entity e, in T t)` |
| `each corner c < 6 of Row r of entity e (in T t)` | `[Corners(6)] void Place(Corner c, Row r, Entity e, in T t)` |
| `each point p of grid (24, 16) of entity e (in T t)` | `[Grid(24, 16)] float3 Place(GridPoint p, in T t)`, its point returned |
| `each pixel` | a look on an entity with `FillsTarget` and a `Target`; to fill a buffer, `[Threads(w * h)]` |

- **A system is a function a list calls.** The compiler fills its parameters in. A list may pass only a loop counter or
  a literal: `FollowParent(depth)`.
- **A list is a function that takes nothing and only calls** (§5.2): its body holds only list statements, and at least one of
  them calls one of the program's functions. `Frame` is always a list, and an error says what doesn't fit; `Start` and an
  engine module's `BeforeFrame` may be either a list or direct code running once.
  - It is code instead when code calls it, or calls a function it calls, and nothing it calls runs over entities, events or
    threads: `void both() { one(); two(); }` is a helper when a system calls `both` or `one`.
  - Passing a call what no list can makes it code too: `void Begin() { playSong(song, 1.0, 0.0); }` is a system around a helper.
- **A helper is a function that systems, looks or other helpers call**, with arguments. A function used as two of these is an error.
  - **Helpers may share a name** when their parameters differ, all public or none: `textAdd` takes words or a number. Lists,
    systems and looks are named alone.
- **A system-shaped function that nothing reaches from `Frame` or a `Start` is an error**, so a forgotten system never
  goes silently unrun.
- **`Press[] presses`** holds this frame's `Press`es whose first field, an `Entity`, names the entity, in the order they
  were sent: `presses[i]` and `presses.count`. An event whose first field is no `Entity` is about nobody, and every
  entity gets all of them. The system runs only on entities that have at least one (of any, when it
  takes several arrays).
- **A look** is a function with a `Pixel` among its parameters. It isn't listed: it draws after the frame, by `Target`
  and `DrawOrder`.
  - It blends by mix unless it says `[Blend(Premultiplied)]` (or `Add`, `Multiply`, `Max`, `Replace`).
  - `[Opaque]` and `[OrderDepth]` stay as they are. An opaque look covers what is behind it, so it takes no `[Blend]`.
  - It only draws: no commands, no `ref` components, and no writes to singletons, itself or through a helper. It reads them as the frame's last
    call left them.
  - `in Backdrop b` reads what is drawn behind it.
- **Geometry** is a function that shapes what looks draw: one with a `Meshlet`, a `Corner` or a `GridPoint`. Like a look it isn't
  listed, and it only draws.
  - It takes components, tags and prefabs an entity must have. A look draws an entity through the first geometry function in the
    program that names a component or tag the look names too, and whose own the entity has all of. It can't filter out (`!T`).
  - **`[Meshlet(corners, triangles, meshlets)]`**: a workgroup of 32 threads per meshlet. The first two are the most it has, as numbers
    up to 256; the third is how many meshlets an entity takes, an expression over the components it reads (1 when left out). The body calls
    `m.setCounts`, `m.setCorner` and `m.setTriangle`, and reads `m.part` (which meshlet) and `m.thread`.
  - **`[Corners(n)]`**: one call per corner of each primitive in the entity's `DynamicMesh`. Its struct parameter, if it has one, is the primitive.
    `c.index` is the corner's number, `c.primitive` the primitive's, and `c.place(…)` puts it on the target. Without a struct the
    primitives have no rows: `mesh = DynamicMesh(n);` draws n of them. A system fills the mesh each frame:
    `mesh = DynamicMesh(rows);`, where `rows` is a `frameArena.alloc<Row>(n)`. Only a look that names `DynamicMesh` and everything
    the corner function names draws it.
  - **`[Grid(across, down)]`**: one call per grid point, which returns where the point is in the entity's own space. `p.uv` is its place on the
    grid, 0 to 1. `engine.mesh` cuts it into meshlets, puts it at the entity's place (§7.3) and works out normals.
- **Parameters, exactly:**
  - A component written plain or `in` is read; `ref` or `out` writes it. Writing one that is only read, or handing it to
    a helper's `inout`, is an error, as it is for an event: the body has a copy, so the write would be lost.
  - Bare components, tags and prefabs are filters, and `!` filters out.
  - A singleton is never a parameter: code reaches it by its name (§5.4).
  - A named prefab means made from it, its fields read through the name.
  - There is at most one `Entity`; beside a relation's row it is the row's owner.
  - Numbers after `[Threads]`'s one or `[Groups]`'s two are the ones the calling list passes, in order.
- **Prefabs:** `prefab Note : Sprite { NoteTime; Lane(0); }`. Members are components and tags, bare or with
  constructor arguments, or a function that returns a component: `ui.buttonText("Clear");`. Never fields. Its own member
  replaces its base's.
  - What it makes is known by its name and its bases': `Note` matches what any prefab built on it made, for as long as
    the entity lives, and DATA shows it. The name costs no tag: prefabs are numbered in tree order and an archetype holds
    one number (`spine.md` §10), so a program can have thousands of them. An entity is made from one prefab.
  - `n.time` finds the one component of the prefab with that field; two with it is an error. It is only read: to
    write, take the component (`ref NoteTime t`).
- **Names across modules:** `alias.Name` reaches only what that module marks `public`. An alias may share a name with
  variables, parameters and fields: a local variable or parameter hides the alias as a value in its scope, while `alias.Type`
  still resolves the module's type. A `using` without an alias opens its public names.
  - Two modules may declare the same name, public or not: each means its own. DATA, PERF and errors show such a name with its
    module's before it (`lib.play.Size`). Adding the second one renames the first in a running world, so what it held starts again.
  - A bare name that two opened modules both make public is an error. So is an inbox, outbox or uniform two modules
    declare, for the host finds those by name.
- **Numbers are written bare:** `uint i = 0`, `float2(0, 24)`, `max(x, 0)`. Slang makes each what the place needs. A suffix
  or a `.0` stays only where leaving it out changes the answer:
  - Two bare numbers divided are whole numbers: `1 / 30` is 0, so `1.0 / 30`.
  - A function with both an `int` or `uint` and a `float` version takes the whole-number one.
  - A decimal of 2147483648 or more without `u` is 64 bits wide.
- **The engine's own components need no `using`:** `Target`, `Reads`, `DrawOrder`, `DrawRect`, `FillsTarget`, `DynamicMesh`,
  `MaterialRef` and `ThemeRef`. A program can't declare those names.
- **A look reads a component from its entity, else from its entity's material, else from its theme.** One with an array in
  it is read where it is, not copied, so a pixel pays only for the rows it reads, and a look passes it directly (`in Text t`)
  to a helper taking `T*`.
- **One-slot `pool Buffer`:** `[1]` may be omitted on `pool Buffer`, and it indexes directly (`buf[i]`, `buf.rows`, `buf.count`).
- **`Entity` equality:** `==` and `!=` compare both `id` and `gen`.
- **Square brackets are settings.** Nothing in them says when a system runs. `[Threads(n)]` and `[Groups(n, k)]` take
  any expression a condition could (§5.3), which the GPU works out each frame.

### 5.2 Lists

```c
void Frame()
{
    switch (Game.screen) {
        case Screen.SongSelect: UpdateSongSelect(); break;
        case Screen.Playing:    UpdatePlay();       break;
        case Screen.Results:    UpdateResults();    break;
    }
    text.Layout();
}

void UpdatePlay()
{
    UpdateSongTime();        // from the music position
    JudgePresses();          // each lane's presses against its next notes
    JudgeHolds();
    MissPassed();
    CountJudgements();       // this frame's Judged events
    if (SongEnded()) ShowResults();
}
```

A list holds calls, `if`/`else`, `switch`, and `for` with a literal limit. Anything else in one is an error.

- **`Frame()`** runs every frame. Input is ready before it; sound and looks come after it (§6).
- **`Start()`** runs when a world is new (§7).
- A list may be called from several places. A list that reaches itself is an error naming the loop.
- A `for` may pass its counter to a system: `for (uint d = 0; d < 4; d++) { Count(d); Scan(d); Scatter(d); }`.
- `if (false) Step();` and `const bool` conditions work to switch a step off while still keeping it counted as called.
- Helpers may take Slang function arguments (`firstWhere<F : IFunc<bool, uint>>`) and cross-module `interface` generic parameters (`eval<S : ISkin>`).

### 5.3 Conditions and results

- **A condition reads what a system could:** singletons, uniforms, inboxes, pools (`list.count`), deliveries (`Output.arrived`), requests (`OpenMap.answered`, `OpenMap.pending`), engine globals (`time`, `dt`, `frameIndex`, `screenSize`), `Count<T>()`, and at most one system call.
  Systems and helpers read `Count<T>()` too.
- **A call is a helper's when it only reads**: `if (keyPressed(KeyEscape))`, `if (songEnded())`. A condition takes any number of
  them. One that passes nothing and writes a singleton, gives a command or runs over many is a system's, at most one.
- **A system's call runs whenever the condition is reached**, and the rest of the condition reads data. `if (!StartNextSong())`
  is fine; `if (A() && B())` with two systems is an error, because B would run whatever A said.
- A system that runs once may return a `bool` or an enum, for `if` and `switch`.
- A system that runs over many may return only `bool`: true if any of them returned true.
- A system that doesn't run, or runs on nothing, returns false.

### 5.4 Singletons

**One kind of singleton.** Whether it holds fields or components, a singleton is one entity. The engine makes it before
`Start` and never destroys it. It is in snapshots, carried across edits, and shown in DATA.

```c
singleton Play { float time; uint combo; uint marvelous; uint missed; }   // fields: its own row
singleton Playfield : Sprite { Fullscreen; DrawOrder(0); }                // components, as a prefab
```

- **It is a global.** Systems, helpers, looks and conditions read and write `Play.combo` by its name, and nothing takes it as a
  parameter. `Play` alone is the whole value: `Play old = Play;`. Another module's is `ui.PointerState.clicked`.
  - A variable or parameter of the same name hides it.
  - What a helper writes, its callers write: the rules below count every helper a system calls.
- **One built as a prefab is an entity like any other.** `Playfield.order` is the field of whichever of its components has
  it, read and written under the same rules as a singleton's own; `Playfield.Component` is the whole component lvalue (for
  `inout` helpers, or `Playfield.Component.field` to name a component directly). `Playfield` alone is the entity:
  `cmd.AddChild(Playfield, e)`, and `Playfield.id` its number.
  Its bare name filters as a prefab's does: `void Find(Entity e, Playfield)`. It can't be deleted.
- Initial values are its first values, there before any `Start`. `Play = Play {};` starts it again, from a system that
  runs once.
- **A system that runs over many writes a singleton's whole-number fields by `+=`, `-=`, `++`, `--`, `&=`, `|=`, `^=`,
  `f = max(f, v)` or `f = min(f, v)`**, which become atomics (`Play.marvelous++` from every note judged).
  - `f++`'s value can be used, so each thread can take a unique number. `++f` is the value after; `f += v`, `f -= v`,
    `f &= v`, `f |= v`, `f ^= v` and `f = max(f, v)` give the value before (an atomic hands back only that).
  - A system may also assign (`=`) to a singleton field or `Singleton.Component` when it does not read or otherwise update
    that same field or component.
  - A system that updates a field this way may not otherwise read it.
  - Assigning a whole field singleton or any other non-atomic read-modify-write from many is an error.
- **Fields may be fixed-size arrays.** A `[Scratch]` singleton is a library's working memory: kept across frames, but
  not snapshotted, carried or shown.

### 5.5 Events and commands

- `cmd.Emit(Judged(note, Judgement.Great))` and every other `cmd.` lands when its call ends, before the next call
  starts. The verbs:

  | Command | What it does |
  |---|---|
  | `cmd.Emit(Hit(e, 3));` | Emits an event |
  | `cmd.EmitAfter(2, Hit(e, 3));` | Emits it once 2 seconds have passed |
  | `Entity e = cmd.Spawn(Note, Lane(2));` | Makes an entity of a prefab's parts (the prefab is optional, written first) and the parts given. A component given replaces the prefab's |
  | `Entity e = cmd.SpawnChild(parent, Note, Lane(2));` | Like `Spawn`, attached as a child of `parent` |
  | `cmd.Delete(e);` | |
  | `cmd.Add(e, Health(3), Frozen);` | Adds components, tags and relations, or replaces their values |
  | `cmd.Remove(e, Health, Frozen, Buff(key));` | A relation goes by its key |
  | `cmd.Set(e, Frozen, cond);` | Adds the tag if `cond` is true, else removes it |
  | `cmd.AddChild(parent, child[, index]);` | Last, or at an index |
  | `cmd.RemoveChild(parent, child);` | |

- **Work that spans frames** ("wait 2 s, then show the results") is `cmd.EmitAfter(2, SongEnded());` and a system that
  reads the event. Sent in a `FixedStep` it comes in the step it is due in, else in a frame. The event waits on an entity of its own, so it is in snapshots, shows in DATA, raises `Spawned`, and
  RESET drops it. A generated system sends it before `Frame`, in the first frame whose `time` has passed, so a reader
  may delay the event it reads. It takes the event's fields in order. Each event sent this way costs one more call a
  frame.
- **The entity is always first.** A command is a statement of its own. Only a new entity has a value, kept in a variable;
  a helper may also `return cmd.Spawn(…);` or `return cmd.SpawnChild(…);`.
- **A component may be given as a variable that holds one, or a function that returns one:**
  `cmd.Spawn(Tab, TabIndex(index), ui.buttonText(label));`.
- **A helper's commands are its callers'**, however deep: they land, stream and keep their order as if written in the
  system. A look gives none, itself or through a helper.
- **One stream per event per frame: every sender runs before the first reader.** A reader listed before a sender is an
  error naming both call paths. So `for (…) { A(); ReadE(); }` with A sending E is an error, and so is calling a sender
  again after a reader.
- **Built-in streams** (`Spawned`, `Deleted`, `Added<T>`, …) count every call whose commands can raise them as a
  sender, library calls included. The same rule and error apply.
- **A plain loop of spawns runs as threads.** A system whose code ends in `for (uint i = 0; i < N; i++) { … cmd.Spawn(…); }`
  runs a thread a round when no round can tell (`SpawnLoop`): N is whole numbers and its module's constants, each round
  writes only variables it declares, and its spawns are under no condition. `cmd.SpawnChild` counts when the round made the
  parent. Ids are given in the order of the threads, so entities get the same ids as from the loop. Any other loop runs on one thread.
- **A spawn is one command**, whatever it is made of: its key and values are one block, which playback copies straight into
  its archetype (`SpineWholeSpawn`). A relation, a child's place and anything done to it afterwards are commands of their own.
- A stream's order is the senders' call order, then the thread, then that thread's sends, as now.

### 5.6 Strings

- **Many `textAdd` of a literal in one function are slow to compile.** Each is written out where it is called, 260 bytes and a loop, and a table of 60 names used by three systems never got done.
  Pack such names into `uint4`s and add the letters in one loop, as `actions.addKeys` does.
- **`"COMBO "` in a function's body is a `Characters`:** `count`, and `points`, a code point each, 64 at most (including `""`,
  where `count` is 0). Pass it to a helper (`textAdd(t, "COMBO ");`), keep it in a variable, or write it in a prefab's member.
  The escapes are `\n \t \" \\ \'` and `\xNN`.
- **A constant holds words too**, so buttons and menus are a table and one loop:
  `static const ui.Named Buttons[2] = { { Play, "Play" }, { Stop, "Stop" } };`, then `ui.buttonText(Buttons[b].words)` in a `for`.
  Write them this way: each `cmd.SpawnChild` in the code is compiled on its own, which takes the driver 20 to 50 ms.
- **Character literals** (`'a'`, `'×'`, `'…'`) are `uint` Unicode code points usable in expressions, constants, prefabs and
  singletons.
- **Words known when the entity is made** go in its prefab, singleton or spawn: `makeText("Songs", 56)` is a `Text`, and
  `ui.buttonText("Reset")` a button's.
- **`setText(e, "Songs")`** replaces the words of an entity's `Text`, also with a number. To join several, use `textClear(t)`, then `textAdd`
  for each string or number; `textAddChar` appends one character by its code point.

### 5.7 Scenes (being tried)

```c
scene Menu
{
    ui.Column Window {
        ui.Box(float2(400, 0), 12);
        ui.Button Quit { ui.buttonText("QUIT"); }
    }
}

void Start() { Menu(); }
```

- **A scene is entities written as a tree of values.** An entity is `Prefab [Name] { … }`: its components and tags, written as in a
  prefab, then the entities inside it. No loops, conditions or statements stand in one.
- **It is a system named for the scene**, which a list calls to spawn it. `Name` is a tag, so a system finds the entity by it:
  `void Count(ref Text t, CollapseTime)`. Each named entity therefore costs a tag.
- **`SceneSource.Set` writes a field back into the source**: only the numbers that changed are replaced, and a value worked out by code
  is refused, with its line. Each entity's `_sceneNode_<Scene>` holds its number in the scene and the scene's shape.
- **INSPECT writes a field it sets into the open source** (`SceneWriteBack`), once a drag ends or a number is typed, as one undo step
  in the code. The world has the value at once, and the recompile that follows keeps the world. It is refused after entities were
  added, removed or renamed in the source, until RESET spawns them. A duplicate has no place in the source, so it isn't written.
- **Only field values are written**: not the world's undo, nor entities and components added, deleted or moved in INSPECT.
- **The IDE's UI tab edits scenes live** (`Tools/Shaders/Design`). The document is a `SceneDocument` (`XSlang/Frames`): the
  scenes, and the steps that made them. An act is a step in it and the same edit of the running world, through the edit journal
  (`SpineEdits`, one group a step), so it shows in a frame or two with nothing compiled or started again. Undo and redo take the step
  in both, also across a save.
- **Its palette is 23 widgets** in four groups (`ScenePalette`, drawn by `ide/design.xs`), some of several parts, as a dialog. Adding one
  brings its module's `using` and its `HandleInput` and `Layout` calls into the file (`SceneKits`). Those calls run from the next
  compile, so until then a kind of control the game didn't use before shows but doesn't answer.
- **Its properties are the fields of the selected widget** (`DesignFields` says which, `ide/properties.xs` draws them): name, layout, children, text,
  look, transform, behaviour and what the control has of its own. Each set is a step. `SpineEdit.SetWords` sets a field by its bits,
  16 bytes at a time, for text and halves.
- **Its canvas zooms and pans** (`ide/canvas_view.xs`), from 10 % to 3200 %, about the pointer. The wheel zooms, Shift and the wheel go
  sideways, and a drag with the middle or right button, or with Space held, pans. Ctrl+0 fits the game, Ctrl+1 is 100 %, Ctrl+2 goes to the
  selected widget, Ctrl+= and Ctrl+- step; the bar over the canvas has the same. The IDE's world owns the view (`View`) and sends it in
  `ideDesignView`. The host draws the game's picture there (`SpineStage.Seen`) and sends back the view it drew with the widgets'
  rectangles (`ideDesignAt`), so the outlines never leave the picture. Over 100 % the picture's pixels stay sharp.
- **Edges and moves snap** to the edges and middles of the widget's container and siblings, with guides, else to 8 px; Alt goes by the pixel. A
  free widget has eight grips, one in a line the right and bottom ones. The arrow keys move a free widget 1 px, with Shift 8 px,
  and one in a line past its neighbours. Escape gives up a drag, else selects the container.
- **The library has for it** `ui/controls.xs` (check box, radio button, progress bar, divider, spacer, card), `Position.anchor` (the corner or side a
  free widget is placed from) and `Stack.columns` (a grid).
- **The source is written when it is wanted, off the frame** (`SceneDocument.Lowering`): for SAVE, for RESET, and after a second
  without edits for the journal of unsaved edits. What it wrote is read back and compared before it is used, so a failure is
  said and leaves the text, the file and the edits as they were. Edits made meanwhile belong to the next save.
- **After a save the program compiles in the background and waits** (`HoldsProgram`), as the world has the edits already. It is taken
  over, keeping the world, when the tab is left.
- **Leaving never drops an edit:** leaving the tab, opening another file, moving one and closing the IDE first put what waits into the
  code (`SettleFiles`). REVERT, and RELOAD when the disk changed (which asks), are the ways to drop them.
- **Code changed under live edits:** other values in the same entities are taken over, the edits are done to them again and the
  world restarts. With other entities the edits can't be: the scenes start from the new code, and the edited ones are one undo step
  back in the text.
- **A compile never waits in silence, or for ever** (`CompileProgress`, `CompileOnce`, `CompileSystem`). The preview and the tab say what is
  being done, how many of how many, which one is left, and for how long. Code changed since takes the place of a compile older than
  2 seconds. One that finishes nothing for 60 seconds is started once more, then given up as a problem, and an edit or RESET tries
  again. Work shared between compiles is made afresh when the one making it was stopped or is stuck.
- **The tab names what it waits for** (`DesignSource.Waits`): the compile, the edits being written, the game's widgets, or a game that
  stopped. A game that answers nothing for 4 seconds is started again, twice at most, and then the tab says so.
- **Limits:** of a scene spawned more than once, an edit shows in one of them until RESET. The tab shows 256 rows in all, and says so when
  a scene has more.
- **Scenes and prefabs say how they react** (`when`, `always`, `on`, `each letter`): `reactive-ui.md`, shown by `learn/reactive.xs`.
- `scene Name = "file";` still names a binary scene file. The demo is `learn/magi`.
- Found by it: a repeated group (the demo's three arms) has to be written out each time, since a scene can't use another.

## 6. Worlds and libraries

**The game owns the frame.** A world is one entry module with a `Frame`: the launcher, the IDE, a demo.

1. **The engine runs only what has one right place.**
   - Before `Frame`: input (keys, pointer, pads, timed presses) and the music's place. An engine module lists it in a
     `BeforeFrame()`, which only modules named `engine.…` have, and which costs nothing when the module isn't used.
   - After `Frame`: the host plays the sounds the frame asked for, and looks draw.
   - Nothing else runs unless a list calls it.
2. **A library offers a few public lists, each named for what's true once it has run.** That sentence is the list's
   doc comment and the library's whole contract. Its inner order is its own.
3. **Game code never runs inside a library list.** If it needs to, the library is missing a seam: split the list.
4. **Data crosses between game and library through events and singletons**, never by running in between. The UI theme
   is a singleton anyone reads; a press is an event.
5. **Libraries call each other inside their own lists.** The UI uses text; the game never sees it.
6. **Library lists are named through the module's alias**, as `using … as` allows:
   `using engine.text as text;` then `text.Layout();`.

```c
void Frame()                 // the IDE, or any UI app
{
    ui.HandleInput();        // emits clicks, drags and edits as events on widgets
    OpenSelectedFile();      // the app handles them and changes widgets
    UpdateExplorer();
    ui.Layout();             // computes sizes and positions; widgets are drawn after the frame
}
```

- **`text.Layout()`** gives every `Text` changed this frame its glyphs.
- **A module with no `Frame`, opened alone in the IDE,** draws its looks and runs no systems, and the bar says so.

## 7. Start

- **Every module may have a `Start()`.** It runs when that module's state is new to the world: first launch, RESET, or a
  hot reload that adds the module.
- **It does not run** on a hot reload that keeps the module's state, also when the edit is what wrote the `Start` (RESET
  runs it), or on a snapshot put back, unless the snapshot is older than the module.
- **Singletons keep their values through an edit, field by field.**
  - A new field starts at its first value. So does one whose type changed.
  - A new singleton is made, with its entity when it is built as a prefab. A part added to one is added to its entity;
    a part taken out of the code stays on it until RESET, and a first value edited in the code waits for RESET too.
- **Libraries' `Start`s run before the game's, dependencies first**, in `using` order. No list calls them.
- The CPU picks which `Start`s to record from the module names the world came with (`SpineBegins`).

### 7.1 The fixed step

A game's rules go in `FixedStep`, its looks in `Frame`:

```
void FixedStep() { Jump(); physics.Step(); CountGoals(); }
void Frame()     { ShowScore(); }
```

- **`void FixedStep()` runs 240 times a second of the game's time**, whatever the frame rate; `[Rate(120)]` changes it. A frame runs the
  steps that are due, none or up to 16, then `Frame`. What is owed waits for the next frames; past a second it is dropped (`GameClock.lost`).
- **`time` and `dt` are the step's in a step** and the frame's in `Frame`. **`gameTime`** is the game's time in both: in `Frame` and looks
  what is shown, between the last two steps. Use it for a look that starts from something a step wrote down.
- **`GameClock`** is a singleton: `time`, `step` (how many), `length` (of one), `blend` (how far the frame is into the next step, 0 to 1),
  `lost`, and two a game may write: `speed` and `paused`.
- **Events:** a step's systems see what that step sent. `Frame` sees those of all the frame's steps.
- **Input:** a press, release or move goes to the step its own time falls in, so a 30 fps game answers as a 240 fps one does. A press while
  the clock is paused is only the frame's. Song judging keeps using the exact times.
- **Engine modules** may have `BeforeStep()`, run before each step, and `BeforeSteps()`, run once a frame ahead of them all.
  `[EachClock]` on a singleton or an event gives the steps one of their own and the frame another, as `engine.input`'s need.

**The same input plays the same each time:** same frame rate or not, stalls, several worlds at once. What that takes, and what a game must mind:

- Ids, rows and playback go by thread number, never by which thread was first.
- **Nothing runs short halfway.** A step that lacks room for ids, events, an index or a buffer it `reserve`s holds the world before it begins.
  The CPU makes room and the missed frames run then, in order. A snapshot taken at that moment is of half a frame.
- **Programs of a step round the same however they are compiled** (`SpirvExact`). NVIDIA's driver compiles a program again some seconds into
  a run, and then `a * b + c` may round once where it rounded twice. Without this about one run in two of `learn/physics` parted. It costs
  nothing that can be measured.
- A `float` sum over threads (`+=` on a singleton) rounds in the order they come: sum whole numbers in a step, or on one thread.
- `buffer.reserve(n)`, first thing in a one-thread system: false when there are fewer rows, and the system runs again once there are.
- `threadIndex` is the thread's number, a row of one's own without counting. `entityIds()` is one past the highest entity id,
  `Count<Relation>()` how many there are.
- `[Uncompared]` on a component or pool says it is working memory, left out where two worlds are compared (`SpineWorldHash`).

`ScenesRepeatTests` measures a scene of yours by hand; `WorldRepeatGpuTests` keeps the rule.

### 7.2 States

What a game is in: a menu, a level, paused.

```
state Screen { Menu, Playing, Results }              // starts in its first value
state Pause in Screen.Playing { Running, Paused }    // is there only while the screen is Playing

[Enter(Screen.Playing)] void StartLevel() { SpawnLevel(); SpawnHud(); }
[Leave(Screen.Playing)] void EndLevel() { SaveScore(); }
prefab Brick { DrawRect; During(Screen.Playing); }   // deleted when the screen leaves Playing

void Frame() { switch (Screen.now) { case Screen.Menu: UpdateMenu(); break; case Screen.Playing: UpdateLevel(); break; } }
void UpdateMenu() { if (keyPressed(KeyReturn)) Screen.next = Screen.Playing; }
```

- **`Screen.now`** is what it is in, `Screen.last` what it was in before, and a system that runs once writes **`Screen.next`**. They are fields like
  a singleton's, for lists, systems, helpers and looks.
- **It changes at one point: the top of `Frame`.** The last value asked for wins. Asking for the value it is in leaves and enters it again.
  Asking while entering changes it a frame later.
- **In order:** the `[Leave]` lists, states within first; then what was there `During` it is deleted; then `now` changes; then the `[Enter]` lists,
  outer states first. The first values are entered in the first frame, after `Start`.
- **A step that asks is the last until it has changed.** The steps owed run in the next frame, so the change comes between the same two
  steps at any frame rate. Its lists run as part of a frame, so `time` and `cmd.EmitAfter` in them are the frame's.
- A state within another starts at its first value each time the outer one comes, and is `None` while it is elsewhere.
- `[Enter]` and `[Leave]` go on a list or a system without parameters of its own to be given, in any module. Several may name one value: they run in file order.
- State names are the whole program's, so two modules can't both have a `Screen`.
- They are singletons underneath (`FrameStates` writes them out as frame lists), so snapshots, rewind and edits keep them.

**Pause and slow motion:** `GameClock.paused = true` and `GameClock.speed = 0.25`. They hold or slow the steps, `gameTime`, physics,
particles and events sent after a time from a step. `Frame`, `time`, input and the UI go on as before. What only `FixedStep` changes doesn't move by a
bit in a pause (`APausedWorldStandsStill`).

### 7.3 Places, and things carried by others

`engine.place` holds where a thing is: `Position`, `Rotation` (a unit quaternion) and `Scale` (one number). Shapes, touch, physics, particles
and lights all read these and nothing else, so a solid 3D shape is one entity with one place.

```
Entity ship = cmd.Spawn(Ship, place.Position(at), place.turned(float3(0, 1.2, 0)));
Entity gun = cmd.SpawnChild(ship, Gun, place.Local(position: float3(0, 1, 2)));
void Frame() { MoveShips(); place.Follow(); mesh.CutShapes(); }
```

- **They are always the place in the world.** Only a child with a `Local` is carried: `place.Follow()` works its place out from its parent's, so write
  its `Local` to move it. Nothing else has to know about parents.
- `Follow` is one dispatch at any depth, since each child walks up to the first ancestor that isn't carried. A world without a `Local`
  dispatches nothing. The steps of a `FixedStep` follow by themselves before anything else in the step.
- **Given another parent**, a child keeps its `Local` and jumps to that place on the new one; `cmd.Add(child, place.localOf(child, parent))` beside
  `cmd.AddChild` leaves it where it is. **Let go** with `cmd.RemoveChild`, it stays where it is. **When its parent is deleted**, it and all it carries are too.
- **Physics:** a body with a `Local` goes where its parent takes it; one without moves freely, whatever its parent.
- **`Smooth`** draws a thing between its last two steps, a step behind, so it moves evenly when steps and frames don't line up. `place.shown(id)` is where
  to draw it; shapes and lights use it. Set its `kept` to false after a jump.
- `isAlive(e)` is whether an entity is still there: not `ENTITY_NONE`, and not deleted since.

### 7.4 Scene files, saved games and big maps

`engine.scene` loads, saves and unloads many entities together while the game runs.

```
scene Cave = "levels/cave";                     // Assets/Scenes/levels/cave.xscene
void Start() { scene.load(Cave, 7); }           // its entities get SceneId(7)
void Opened(scene.Loaded l) { … }               // once every one of them is there
void Leave() { scene.unload(7); }
```

- **What a scene file keeps** is each entity with a `SceneId`: its `[Saved]` components, tags and relations, its place in the tree, and links to others in the
  file. An entity without one is never saved or unloaded. A singleton isn't kept: put what must be in a component on an entity of the scene.
- **Asked things are done in the order they were asked**, a few frames later, over as many frames as it takes. So `unload(7); load(Cave, 7);` starts a level again, and an
  unload right after a load takes away all that the load brought. `Loaded`, `Saved`, `Unloaded` and `Failed` say what came of each; `Loading.asks` and
  `Loading.progress` are for a loading bar.
- **`loadUnder(file, id, parent)`** puts a file under an entity, as often as wanted.
- **Saved games:** `saveGame(slot, id, version)`, `loadGame(slot, id)`, `deleteGame(slot)`, 32 slots a game in the player's folder (`user://saves/<stack>`), and
  `Slots.all[slot]` for the menu. Fields are matched by name and type, so an old save still loads: what is new has its default, what is gone is left out. `Loaded.version` is
  what the game gave `saveGame`, for what that can't settle.
- **A missing, broken or cut-off file is a `Failed` event** and leaves the world as it was.
- **`engine.map`** is for maps too big to be there whole: `map.open(Ridge, cellSize, near)` and `map.follow(point)` keep the cells within `near` of a point
  loaded, one scene file each (`maps/ridge/<column>_<row>`), and let go of those further than one more. `map.isThere(point)` says whether a place has come in. A cell without a file is empty.
  `map.save(Ridge, cell)` writes the entities with `SceneId(map.cellOf(Ridge, cell))`. A cell that comes back is as its file has it.
- **Cost:** crossing four cells a second, with nine to fifteen loaded, the worst whole frame of 1,200 was 1.7 ms with 2,000 things a cell and 3.2 ms with 10,000 (120,000 loaded);
  standing still it was 0.2 ms (RTX 4060 Laptop, a small world with nothing else in it).
- Demo: `learn/saves`.

**Scenes inside scenes.** A `scene Name { … }` tree (§5.7) can stand in another of the same file, as if it were a prefab:

```
scene Card { ui.Panel Face { ui.Box(…); Words Title { text("CARD"); } } }
scene Menu {
    ui.Column Page {
        Card Play { ui.Box(padding: 24); Title { text("PLAY"); } }
        Card Quit { Title { text("QUIT"); } Badge { } }
    }
}
```

- What stands in the braces changes that use alone: a member is the topmost entity's, a name of the used scene (`Title`) gives that entity's members, and any other entity is
  added inside. A member replaces the one written with the same word (`text(…)`), whole.
- The used scene has one entity at its top. It costs nothing at run time: each use is spawned as if it had been written out.
- INSPECT and the UI tab write a changed value into the use. A value the use doesn't have is refused there: write it in the use once, or change it in the used scene for all. In the
  UI tab a use's parts can't be moved, copied or deleted, and new uses are written in the code.

### 7.5 Motions

A `motion` is values that change over time, written as keys, for one entity or a tree of named parts. `engine.anim` plays it.

```
const uint Wing = 1;
motion Fly loop {
    Turned.angle { 0: 0; 2: 6.28; }                                  // no part named: the entity that plays it
    Wing place.Local.position { 0: up; 0.5: down : smooth; 1: up : out; }
    at 0.5: cmd.Emit(Flap(self));                                    // once each time round
}

Entity bird = cmd.Spawn(Bird, anim.Player);
cmd.SpawnChild(bird, Feather, anim.Part(Wing));

void Choose(ref anim.Player p, in Speed s) { anim.go(p, s.speed > 1 ? Fly : Sit, 0.2); }
void Frame() { Choose(); anim.Play(); place.Follow(); }              // or in FixedStep
```

- **A key is `time: value : easing;`.** Times are numbers, in order. A value is any expression, worked out as it plays. The easing is how the value comes to that key:
  a straight line when none is written, or `smooth`, `in`, `out`, `over` (past it and back), `snap`, or a function of your own from 0..1 to 0..1.
- **Any field of any component can move:** numbers and vectors go between keys, whole numbers and bools change at the key, and a `float4` called `rotation` is a quaternion and turns the
  short way. A part is any entity below the player with `anim.Part(number)`, however deep.
- **A motion lasts to its last key or mark**, or as written: `motion Fly loop 4 {`. A loop goes from its last key to its first in what is left.
- **`go(player, motion, blend)`** plays a motion unless it plays already, so a state machine is plain code that says every frame which motion fits; `isDone` and `isPlaying` are for
  its conditions. `play` starts it over, `stop` lets go, and `seek`, `setSpeed`, `setWeight` and `setMix` (a walk into a run) do what they say.
- **Four layers, 0 to 3.** A higher one goes over a lower one, only for the fields its motion names: that is the mask. Legs run on 0 while an arm strikes on 1. A motion that ends on a
  layer above 0 lets go by itself. A field that no motion playing names stays where it was left, so let the one on layer 0 name whatever the others move.
- **A change never jumps, also in the middle of another:** the difference there is at that moment dies away over `blend` seconds, the same at every frame rate. 0 is at once.
- **`at time: statement`** is carried out when the time is passed: once a round, and never by a seek. `self` is the entity that plays.
- **`beats`** after the name makes its times beats of the song. Say where the song is before `Play`: `anim.Beat.now = songs.beatAt(Music.position, Songs.offset);`. A loop keeps to the song's
  own beats and anything else starts on the beat it is played on, and both follow the song through stops, tempo changes and seeks.
- **The motions of one player belong in one file.** Those of another file play as well, but on one layer each don't go over one another.
- **Cost:** 1,000 players with 8 parts each, all moving, take 123 M thread-cycles a frame, 162 M while all of them blend and about 80 M when nothing plays (RTX 4060 Laptop).
- `XSlang/Frames/MotionWriter.cs` writes each motion out as frame lists, a system for each component moved. Demo: `learn/character`.

### 7.6 Cameras

A camera is an entity, and what it does is the components it has. `engine.camera` works them all out in one call, `camera.Run()`.

```
cmd.Spawn(camera.FlatCamera, camera.Follow(target: player, dead: float3(80, 40, 0), ahead: 0.3),
    camera.Within(float3(0, 0, 0), float3(9000, 2000, 0)));
cmd.Spawn(camera.EyeCamera, camera.Follow(target: car, offset: float3(0, -2, -6)), camera.LooksAt(car));
cmd.Spawn(Tree, place.Position(float3(400, 900, 0)), camera.InWorld(float2(120, 300)));     // drawn where it stands in the world

void Frame() { MoveThings(); camera.Run(); mesh.CutShapes(); }
```

- **Two kinds.** A `FlatCamera` looks at the 2D world: its place is the middle of the picture and `Flat.zoom` the pixels to a unit, on a target 1080 high. An `EyeCamera` looks into the
  3D world along its own z. Both have `engine.place` components, so they can be carried by others and moved by motions (§7.5), as can `Flat.zoom`.
- **`Follow`** goes after an entity: `dead` is how far that may go before the camera moves, `ahead` how many seconds it looks in front, `time` how soon it is there,
  `offset` where it stands from there: in the camera's own axes for an eye, in the target's when the eye also has a `LooksAt`. **`Frames`** keeps every entity
  with a `Framed(radius)` in the picture. **`Within`** keeps a camera in a box, a flat one with all it shows. **`LooksAt`** turns an eye to an entity, **`Zooms`** eases to a zoom, and
  **`OnPath`** puts anything on a `Path`, a smooth line through up to 32 points.
- **Who is in charge:** the `Camera` with the highest `priority`. When that changes, the picture goes over to it in its `blend` seconds, also in the middle of going over to the last.
- **`camera.shake(strength)`**, 0 to 1, from any system. Shakes add up and die away, and what a camera follows never feels them.
- **In a 2D world** give things `InWorld(size)` and their `DrawRect` is where the camera sees them. `toScreen`, `toWorld`, `rectOf`, `pixelsPerUnit` and `sees` are for anything else, a background's look or
  the mouse.
- **The same at every frame rate:** a camera going after a target that turns and speeds up was within half a unit at 30 and at 240 frames a second, on a way of 900, once the first second was over.
  Turning after a target that keeps turning lags a little less at 30 than at 240.
- **What no view can see isn't drawn.** A rectangle off the target never was. The shapes of `engine.mesh` and its boxes are left out too now, for each view by itself, and a meshlet system of your own does it with
  `mesh.isInView(e.id, ball)` or `view.canSee` in its count: `[Meshlet(81, 128, mesh.isInView(e.id, ball) ? parts : 0)]`. 800 spheres all round the eye went from 1.55 ms a frame to 0.14 ms;
  16,384 all in the picture cost the same as before, as near as can be measured (0.38 to 0.50 ms with it and without it).
- **Shadows aren't left out:** `render.shadows` follows rays through the shapes and has no shadow maps, so a shape behind the eye must still throw its shadow into the picture.
- **Cost:** the cameras of the demo take about 0.1 M thread-cycles a system. `InWorld` takes 250 M for 20,000 things, seen or not, and making up their draws another 160 to 180 M (RTX 4060 Laptop).
- Demo: `learn/camera`, three cameras taking turns over a forest.

### 7.7 Actions: keys the player can choose

A game asks for what the player does, never for keys. An `actions` block names what can be done and the keys it starts on:

```
using engine.actions as actions;

actions Moves in Screen.Playing {
    Left: KeyF, KeyLeft, LeftStickLeft;       // up to three binds
    Right: KeyJ, KeyRight, LeftStickRight;
    Save: Ctrl + KeyS;                        // up to three keys together
    Dance;                                    // none yet: the player can choose one
}

void Move(ref Speed s, Player)
{
    if (actions.pressed(Moves.Save)) …
    s.x = actions.direction(Moves.Left, Moves.Right, Moves.Up, Moves.Down).x * 300;
}
```

- **Keys** are the names of `engine.input` (`KeyA`, `PadSouth`) and those of `engine.actions`: the mouse (`MouseLeft`, `WheelUp`), `Ctrl`, `Shift` and `Alt` of either side, the sticks'
  directions (`LeftStickLeft`) and the triggers.
- **`pressed`, `released`, `held`**, `typed` (again and again while held), `value` (0 to 1, how far a stick or trigger is), and `direction`, the sum of four: opposite keys cancel out, two keys
  don't add up past 1, and a stick goes part of the way. They work in `Frame` and `FixedStep`; a step hears each press once.
- **Each press with its own time:** `actions.Changes.rows[0 … count - 1]` are the presses and releases of this frame or step in order, with `action`, `down`, `secondsAgo`, `songTime`, `songCommand` and `pointer`.
  Two keys on one action are two presses, however close, so a lane can be played with two fingers in turn. The release comes with the last key.
- **`in Screen.Playing, Screen.Paused`**: the block is only heard in those states (§7.2). A key that is already down when a block begins is held but not pressed there; when it ends, its actions are released. Without `in`, always.
- **Longest first:** while Ctrl is held, S is `Ctrl + KeyS` and not `KeyS`. While the player writes in a text field (`TextFocus.typing`), a plain key is no action, but one with Ctrl or Alt is.
- **Choosing keys:** `actions.listen(action, bind)` takes the next key, chord, click or stick; Escape stops, Delete empties it. A key that was held when its bind changed lets go, and what is down then only counts from its next press.
  `change`, `reset`, `resetAll`, `isChanged`, `bindAt` and `clash` are for a screen of your own; `addKeys` writes a bind ("Ctrl + S"), so a hint is right whatever is chosen. Blocks that are never on at once don't clash.
- **The screen is there:** `ui.key_rows` has `KeyList`, `KeyTable` (narrow), `KeyNote` and `ResetAllButton`; call its `HandleInput()` after the UI's. What is changed is kept by itself.
- **Kept settings, `engine.settings`:** entities put into its scene `settings.Kept` are written by `settings.save()` to a file beside the saved games and are there again at the next start, with a `Loaded` event. Give their
  components `[Saved]`. The binds are kept so, each under its block's and action's name: one that is renamed starts on the game's own keys again, one that is moved doesn't.
- **Not yet:** keys are named by their place on a US keyboard. Escape can't be chosen by pressing it. The UI library's own keys (Tab, Escape, the arrows in lists) are fixed.
- **Cost:** working the actions out is too little to measure (under 0.01 M thread-cycles a frame); an open key screen with 13 actions takes about 1.6 M, and keeping settings 1.3 M (RTX 4060 Laptop).
- Demo: `learn/controls`. Used by the launcher (F1 there) and AR Infinity.

### 7.8 Sound

`engine.sound` plays sounds and one song, mixed in groups; `engine.sources` has the sounds that belong to a thing.

```
playSound(SoundHit, 0.8);                                     // now: about a frame later
playSoundAt(beatTime, Tick, 0.5);                             // at a time of the song, to the sample
playSong(song, 0.8, 0, fade: 2);                              // the song before it dies away under it
cmd.Spawn(Car, sources.Source(SoundEngine, near: 5, far: 90), place.Position(at));
cmd.Add(player, sources.Ear);                                 // heard from here
lowerUnder(MusicGroup, VoiceGroup, to: 0.3);                  // the music gives way to voices
filterGroup(MusicGroup, LowPass, 600, seconds: 0.3);          // under water, or behind a pause menu
```

- **Groups:** `EffectsGroup`, which sounds are in unless they say another, `MusicGroup`, `MenuGroup`, and five of the game's own from `FirstOwnGroup`. `setGroupVolume`, `muteGroup`, `filterGroup` and `lowerUnder` set
  one; `Mixer.groups` has what is set. Volumes and filters can slide.
- **A sound is played once, however many readbacks are missed.** Each has a number and stays in a ring until 256 more have come; the music's commands go the same way, 8 of them. The rest (groups, sources, the music's speed and volume) is said anew each frame.
- **`playSoundAt(songTime, …)`** is for what the game plays by itself: a metronome, a count-in, notes on autoplay. It is mixed at the sample where the song gets to that time, whatever its speed, and waits through a pause.
  Ask a twentieth of a second ahead or more: up to 0.1 s late is played at once, later isn't heard. When another song plays, or the music is stopped or sought, what still waits is dropped. A song time is a `float`: within a sample up to
  about five minutes in.
  **Never for what answers the player:** a hit's sound comes from the press, and only when it was a hit.
- **`Source`** sounds while its entity lives, over and over, or to its end with `once`. Delete the entity and it dies away in `fadeOut`. Its fields can change every frame, by a motion (§7.5) too, which is how to fade one. With a `place.Position` it is heard
  from the entity with an `Ear`: full within `near`, `((far - distance) / (far - near))²` beyond it, nothing past `far`, and from its side. `playFrom` plays once from a place. At most 128 are heard at a time; those out of hearing don't count.
- **The song:** `fadeMusic(volume, seconds)`, `stopMusic(fade)`, and a `fade` on `playSong` and `playMusic`. `Music.position` is the new song's from the first frame of a crossfade.
- **All of it comes out of one engine,** so its limiter works on song and effects together. A sound at 1 plays at 0.6 of its file, which leaves room for several at once.
- **Cost:** `engine.sound` under 0.01 M thread-cycles a frame, three sources and an ear 0.16 M (RTX 4060 Laptop).
- Demo: `learn/sounds`.

### 7.9 Only what changed, and switching off

```
void ShowHealth([Changed] in Health h, ref text.Text t) { … }  // those whose Health was written since ShowHealth last ran

[CanSwitch] component Burning { float left; }
switchOff<Burning>(e);   switchOn<Burning>(e);   isOff<Burning>(e)
switchOff(e);            switchOn(e);            isOff(e)              // the entity whole
```

- **`[Changed]`** goes on a component a system over entities reads (`in`, `ref` or plain). With several, one of them is enough. When nothing was written the system isn't dispatched at all.
  - **Written means:** a `ref` or `out` whose value differs at the end; anything assigned through `at<T>(e)`, or handed from it to a function that writes it, also when it is the same; `cmd.Add`; a new entity; a value set in the IDE.
    A pointer kept from `at<T>(e)` counts as a write, as what is done through it isn't followed: only to look, use `get<T>(e)`.
  - **Since it last ran** is told apart by the order of the list, not by frames: a write after the system is seen the next time, and while a branch keeps it from running, writes wait for it. All calls of a system share this.
  - What a system writes itself isn't new to it, but is to every other. What it asks for by `cmd` is new to it too.
  - An entity that gets or loses other components isn't new. So one that only now fits the system is seen at its next write.
- **`[CanSwitch]`** goes on a component or a tag. While it is off, a system or look that takes it passes the entity over, and one with `!Burning` takes it, as if it weren't there. The entity stays where it is, so nothing is played back and it holds from the next system on.
  - `has<Burning>(e)` is still true, its value stays, and `at<Burning>(e)` reaches it. A new one is on.
  - An entity whole that is off is passed over by every system and look, and code that holds it can still reach it. Its children go on. Events about it still come.
  - Switched on again, a component that somebody watches counts as written.
- Neither is kept in a scene file or a saved game: what is loaded is on, and new. A snapshot has both.
- **Use a switch** for what goes on and off often, or on many. **Use a tag or a component** that comes and goes for what is rare or on few: systems then don't even look at the rest.
- **Cost:** a watched component keeps a word an entity (when it was last written), and so does a switch. A program with neither has none of it. Thread-cycles a frame, in millions (`Tools/Bench/Spine/changes.xs`, RTX 4060 Laptop; 112 bytes a component):

  | Entities | 1,000 | 10,000 | 100,000 |
  |---|---|---|---|
  | Work on all of them | 2.4 | 51 | 1,215 |
  | Compare each with a kept copy, 1 % written | 3.9 | 151 | 8,390 |
  | `[Changed]`, none written | 0 | 0 | 0 |
  | `[Changed]`, 1 % written | 1.3 | 16 | 180 |
  | `[Changed]`, all written | 2.5 | 56 | 1,470 |
  | The system that writes them, not watched | 2.2 | 73 | 3,340 |
  | The same, watched, 1 % written | 4.6 | 76 | 2,300 |
  | 1 % turned by a tag: finding them and playback | 71 | 165 | 1,970 |
  | 1 % turned by a switch | 2.8 | 44 | 1,690 |
  | 10 % turned by a tag | 124 | 586 | 7,500 |
  | 10 % turned by a switch | 3.3 | 52 | 2,100 |
  | A system over the half that is on, by tag | 1.1 | 18 | 1,070 |
  | The same, by switch | 2.4 | 32 | 1,030 |

- Children following their parents (§7.3) don't use it: asking each parent whether it moved cost 8.2 against 5.5 at 1,000 parents and 113 against 104 at 10,000, and gained only at 100,000 that stand still. In the UI, laying out is 1 to 11 of a frame's 400 to 1,100.
- Demo: `learn/changes`.

### 7.10 Marks for debugging

`engine.debug` draws lines, shapes and words from any system, over everything else:

```
using engine.debug as debug;
void Aim(in place.Position p, in Gun g) { debug.arrow(p.position, p.position + g.way * 200, float3(1, 0.5, 0)); }
void Hit(Struck s) { debug.circle(s.at, 30, float3(1, 0, 0), seconds: 1); }
void Frame() { …; debug.Draw(); }          // last in the list
```

- **`line`, `arrow`, `box`, `circle`, `plus`, `spot`** (a dot of so many pixels) **and `label`**, which takes words, or words and a number: `debug.label(at, "speed ", s.speed)`.
- **Places are the world's**, seen by `engine.camera`'s flat camera or the main `View` (3D needs `view.FindViews()`, which `mesh.CutShapes()` calls). Without either they are
  pixels of a picture 1080 high. Widths and letters are in those pixels however near the eye is. In 3D nothing hides a mark.
- **A mark lasts one frame**, one made in a step until the next step, and one with `seconds` that long. There is room for what the frame before needed, up to 262,144; `Drawing.dropped`
  says how many had none. Of those with `seconds` the newest 4,096 are kept.
- **`debug.Drawing.on = false`** turns all of it off. A call is then one test. For nothing at all, give the marks a system of their own: `if (debug.Drawing.on) ShowAims();` isn't
  dispatched. A program that doesn't use the module has none of it.
- Thread-cycles a frame for 10,000 lines, in millions: the system that makes them 165, 45 while off, 23 without the calls; placing them 107, colouring them 383.
- Demo: `learn/debug`.

## 8. How it compiles

`Frame` and each `Start` are flattened into a fixed row of **calls** before anything runs. The GPU decides every
condition, and the CPU records the same passes every frame (a `Start`'s only on the frames it runs).

1. **Order is the list's.** The compiler places only generated steps: playback after a call that records, index
   rebuilds, and each event's sort, between its last sender and its first reader.
   - An index is built before a call that reads it, when something since its last build may have changed it, and after the last call for a
     look. Each further build is 18 more steps, so read an index before changing it where either order would do.
2. **Barriers:** `SpineSync` waits only where two steps touch the same data.
3. **Launch counts.** A call needs its thread-group count before it runs:

   | How | When | Cost |
   |---|---|---|
   | Fixed | The count is a literal and nothing gates the call | None |
   | Shared pass | Everything the count and the gate read holds from where they're worked out | None of its own: one pass at frame start does all of them, and playback redoes it after it plays |
   | Own step | The count reads data written earlier in the frame | A one-thread dispatch before the call; consecutive ones share one |

4. **An `if` or `switch` is one step, however big its blocks.** One thread works out the condition, writes it to a word, and writes the
   launch count of every call whose innermost test it is (the count, or 0). It runs even when its outer branch is closed.
   - A skipped call is still recorded, with 0 groups.
5. **Results:** each call that returns something has a word. One step clears them at frame start, so a call that doesn't run reads false.
   The `if` that tests a result is the step after its call.
6. **Steps are keyed by call path,** `Frame/UpdatePlay/JudgePresses`, which the IDE, PERF and errors show. A round adds `[d=2]`; a
   test is `if@line` or `switch@line`.
7. **A `for` is written out round by round,** its counter a constant in each. When it is the first number
   passed to a system, one shader serves all rounds and reads it from the step.

## 9. What things cost

On an RTX 4060 Laptop. One 240 Hz frame is roughly 10M cycles of wall time.

| A call that… | Cycles |
|---|---:|
| runs one thread | 7.7k |
| runs 16,384 threads | 9k |
| runs 0 groups | 4.6k |
| runs 0 groups behind a count step of its own | 12.3k |
| spawns, deletes, adds or removes: its playback, also when it recorded nothing | +8.0k |

A barrier costs nothing measurable, and neither does a pipeline switch. So many small systems are the risk, not their order. If they
add up, in order of effort:
- **Fold a test whose condition holds all frame into the shared pass.** Today every test is a step.
- **Dispatch playback from a count the first recorded command sets:** ~4.6k when there are none.
- **Fuse consecutive small steps** (`SpineFusedCodegen`) in any world. Today only the engine's world does.

## 10. Open

1. [x] ~~Draw geometry~~ (§5.1; `FrameGeometry`, `FrameGrids`, `engine.view`, `engine.mesh`, demo `learn/shapes`).
2. [x] ~~Work that spans frames~~ (`cmd.EmitAfter`, §5.5; `FrameDelayed`).
3. [x] ~~Library memory sizes.~~ Every pool grows with what the world holds (`SpineWorldGrowth`, `SpineWorldTables`,
   `SpineGrow`). Ids, archetypes, commands, values and draw streams grow ahead of need, so a single step that takes
   more than the free quarter still stops the world. `touch` and rich text size their tables from these.
4. [x] ~~Skipped calls without their dispatch~~: priced and dropped. An indirect dispatch of 0 groups takes about
   0.93 µs, a generated execute of 0 sequences (`DeviceLayer.Generate`) about 8.2 µs, 0.8 µs of it the empty dispatch
   that binds its descriptors (RTX 4060 Laptop, 20,000 calls a submission). A skipped call stays as it is.
