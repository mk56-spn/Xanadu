# Frame lists: the Spine's new syntax

> Status: §9 steps 0–6 done, step 7 begun: `ui` with fields, focus and menus, and the IDE's tabs and status bar (2026-12-20). Target: a small VSRG launcher that runs StepMania maps (§3), written fresh
> in the new syntax. One syntax, built whole on a branch: no stages, no converter, no file or compiler that holds both.

## 1. Why

Reading a Spine game today, you can't see what runs when, or what a thing is:

- **Order is scattered.** 332 `after` lines across `Assets/Shaders/Spine`, each naming one neighbour.
- **State has no names.** `swarm_start.state[7] == 2u` is "the run is clearing the field".
- **Conditions are copied.** `engine.collide` writes the same `when` on 15 systems.
- **Headers are sentences.** `system … after … each entity e (…) with …`.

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
   wins (§8). Barriers between dispatches measured free (§9 step 0).

## 3. The target: a VSRG launcher

A small vertical-scrolling rhythm game that lists StepMania songs and plays one of their charts. It is written fresh at
§9 step 6, once the compiler and the engine core run, and the syntax is judged by it. Nothing of it exists yet;
`game/gameplay_v6` on `main` (a 4-key scroller locked to its song) is a reference for cost, not for shape.

### 3.1 What it does

- **Lists the songs** in a songs folder that Storage owns, in StepMania's `<pack>/<song>/` layout, so packs copy in as
  they are. Each shows its title, its artist, and each chart's difficulty and meter.
- **Plays one 4-lane chart** (`dance-single`) to its song. Notes scroll to the receptors at a constant speed (a uniform).
  Presses are judged on StepMania's default windows, with a combo and a percentage.
- **Ends on a results screen:** each judgement's count and the percentage. From there, back to the list. A key
  restarts the song during play.
- **Has an autoplay** that presses at each note's time. It must score every note Marvelous, which checks the judging and
  the timing without a player, so it runs under `--shot`.

**In scope from the files:** `.sm` and `.ssc`; `#OFFSET`, `#BPMS`, `#STOPS`, `#DELAYS`, `#WARPS` and `.ssc` per-chart
timing; taps, holds, rolls and mines.

**Out of scope for now:** other styles, lifts, fakes, `#SPEEDS` and `#SCROLLS`, attacks and mods, keysounds,
backgrounds, banners, and song previews.

### 3.2 Who does what

- **Serialisation** parses `.sm` and `.ssc`, bytes in and rows out:
  - one row per song
  - each chart's notes as (row, lane, kind, end row), counted in 48ths of a beat as StepMania counts them, so they're
    exact
  - its timing segments: the offset, then Bpm, Delay, Stop and Warp sorted by row, a Bpm at row 0 first. Negative
    tempos and stops become Warps, so the GPU sees only positive ones (StepMania's loader rules, from memory, not yet
    checked against its source).
- **Storage** lists the folder, reads the files and plays the song's audio. The game asks through outboxes and gets
  answers in inboxes.
- **The GPU does everything else:** beats to seconds from the segments, scrolling, judging, scoring, every screen.

### 3.3 What it needs from the engine

These are written fresh at §9 step 5:

- **Presses as events, each with its time on the music clock.** Judging to the millisecond can't wait for the frame a
  press lands in. The host already stamps SDL events (`HostCore/Input/HostKeyboard.cs`); the engine moves those stamps
  onto the song's clock.
- **Music:** play a file, and give the position being heard each frame. The audio engine already tracks it.
- **File requests** through inboxes and outboxes, and spawning entities from rows that arrive.
- **Text** for titles and numbers, **sound** for menu cues, and **drawing looks**.

### 3.4 What it exercises

- a `switch` on the screen, whose block changes its own condition when a song ends mid-frame
- per-entity events: each lane's `Press[]`
- events read in the frame they're sent: `Judged`, for the score, the combo and the effects
- thousands of entities spawned when a chart loads and deleted as they're judged
- atomics from many threads: the judgement counts
- a system's result in an `if`
- looks reading singletons

It has no natural use for a `for` that passes its counter to a system; the GPU tests cover that (§9 step 3).

## 4. How it lands

- **One target, built whole.** Everything in §5–§8 is built before anything ships; nothing is deferred to a later
  stage.
- **On a branch.** The branch deletes the old Spine syntax and the content written in it. `main` keeps running the old
  world and the shader IDE until the branch replaces it in one swap.
- **Nothing is converted.** The launcher, the libraries and the IDE are written fresh. The old modules are a reference
  for what a library must do, not a shape to keep. The shader docs (`Assets/DocShaders`, 56 files with systems) are
  rewritten by hand.
- **The launcher leads.** Wherever running or reading it shows the syntax is wrong, the syntax changes and this plan
  follows.

## 5. Syntax

### 5.1 Systems

| Was | New |
|---|---|
| `once` | `void UpdateSongTime(Play play, Music music)` (only singletons, or nothing) |
| `each entity e (inout T t, in U u) with A without B` | `void Move(Entity e, ref T t, in U u, A, !B)` |
| `with Note` + its components | `void MissPassed(Note n, Play play)`: entities made from `Note` or a prefab built on it; `n.time` |
| `each fragment px of entity e (in T t) with A` | `colour TapLook(Tap t, Pixel px)`, its colour returned |
| `each i < n` | `[Threads(n)] void Clear(uint i)` |
| `groups n of k` | `[Groups(n, k)] void Scan(uint group, uint thread)` |
| `each event h of Hit` | `void CountJudgements(Judged j, Play play)`: one thread per event |
| `at<T>(target)` on an event's target | `void JudgePresses(Lane l, Press[] presses, …)`: each entity's events this frame |
| `each relation b of Buff of entity e` | `void TickBuffs(ref Buff b, Entity owner)` |
| `where Team == 2u` | `[Where(Team == 2)]` |
| `each meshlet`, `each corner`, `each point`, `each pixel` | open, §10 |

- **A system is a function a list calls.** The compiler fills its parameters in. A list may pass only a loop counter or
  a literal: `FollowParent(depth)`.
- **A list is a function that calls at least one system or list** (§5.2). Exactly: its body holds only list
  statements, at least one of them calls one of the program's functions, and it takes only singletons. `Frame` and
  `Start` are lists whatever they hold, and an error says what doesn't fit.
- **A helper is any other function.** Systems call helpers with arguments, as now. A function used as two of these is an
  error.
  - **Helpers may share a name** when their parameters differ, all public or none: `textAdd` takes words or a number. Lists,
    systems and looks are named alone.
  - So a function that only calls others is a list, even one written as a system. A helper's body must do more than
    call.
  - Passing a call what no list can makes it code: `void Begin(Music m) { playSong(m, song, 1.0, 0.0); }` is a system
    around a helper.
- **A system-shaped function that nothing reaches from `Frame` or a `Start` is an error**, so a forgotten system never
  goes silently unrun.
- **`Press[] presses`** holds this frame's `Press`es whose first field, an `Entity`, names the entity, in the order they
  were sent: `presses[i]` and `presses.count`. The system runs only on entities that have at least one (of any, when it
  takes several arrays).
- **A look** is a function with a `Pixel` among its parameters. It isn't listed: it draws after the frame, by `Target`
  and `DrawOrder`.
  - It blends by mix unless it says `[Blend(Premultiplied)]` (or `Add`, `Multiply`, `Max`, `Replace`).
  - `[Opaque]` and `[OrderDepth]` stay as they are. An opaque look covers what is behind it, so it takes no `[Blend]`.
  - It only draws: no commands, no `ref` components, and singletons are read, as the frame's last call left them.
  - `in Backdrop b` reads what is drawn behind it.
- **Parameters, exactly:**
  - A component written plain or `in` is read; `ref` or `out` writes it. Writing one that is only read, or handing it to
    a helper's `inout`, is an error, as it is for an event: the body has a copy, so the write would be lost.
  - Bare components, tags and prefabs are filters, and `!` filters out.
  - A named prefab means made from it, its fields read through the name.
  - There is at most one `Entity`; beside a relation's row it is the row's owner.
  - Numbers after `[Threads]`'s one or `[Groups]`'s two are the ones the calling list passes, in order.
- **Prefabs:** `prefab Note : Sprite { NoteTime; Lane(0); }`. Members are components and tags, bare or with
  constructor arguments; never fields. Its own member replaces its base's.
  - A prefab is a tag of its own name on what it makes, its bases' too. So `Note` matches what any prefab built on it
    made, for as long as the entity lives, and DATA shows it.
  - `n.time` finds the one component of the prefab with that field; two with it is an error. It is only read: to
    write, take the component (`ref NoteTime t`).
- **Names across modules:** `alias.Name` reaches only what that module marks `public`, and no variable may take an alias's name. A `using` without an alias opens
  its public names.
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
  it is read where it is, not copied, so a pixel pays only for the rows it reads.
- **Square brackets are settings.** Nothing in them says when a system runs. `[Threads(n)]` and `[Groups(n, k)]` take
  any expression a condition could (§5.3), which the GPU works out each frame.

### 5.2 Lists

```c
void Frame(Game game)
{
    switch (game.screen) {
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

### 5.3 Conditions and results

- **A condition reads what a system could:** singletons, uniforms, inboxes, `Count<T>()`, and at most one system call.
- **A call that passes something is a helper's, one that passes nothing is a system's:** `if (keyPressed(k, KeyEscape))`
  and `if (SongEnded())`. A condition takes any number of helpers, as long as they give no commands.
- **That call runs whenever the condition is reached**, and the rest of the condition reads data. `if (!SongEnded())`
  is fine; `if (A() && B())` is an error, because B would run whatever A said.
- A system that runs once may return a `bool` or an enum, for `if` and `switch`.
- A system that runs over many may return only `bool`: true if any of them returned true.
- A system that doesn't run, or runs on nothing, returns false.

### 5.4 Singletons

**One kind of singleton.** Whether it holds fields or components, a singleton is one entity. The engine makes it before
`Start` and never destroys it. Code reaches it by type. It is in snapshots, carried across edits, and shown in DATA.

```c
singleton Play { float time; uint combo; uint marvelous; uint missed; }   // fields: its own row
singleton Playfield : Sprite { Fullscreen; DrawOrder(0); }                // components, as a prefab
```

- **One built as a prefab is an entity like any other.** `field.order` is the field of whichever of its components has
  it, read and written under the same rules as a singleton's own. `field` alone is the entity: `cmd.AddChild(field, e)`.
  Its bare name filters as a prefab's does: `void Find(Entity e, Playfield)`. It can't be deleted.
- Initial values are its first values, there before any `Start`. `play = Play {};` starts it again, from a system that
  runs once.
- **A system that runs over many writes a singleton's whole-number fields only by `+=`, `-=`, `++`, `--`,
  `f = max(f, v)` or `f = min(f, v)`**, which become atomics (`play.marvelous++` from every note judged).
  - `f++`'s value can be used, so each thread can take a unique number. `++f` is the value after; `f += v`, `f -= v`
    and `f = max(f, v)` give the value before (an atomic hands back only that).
  - A system that updates a field this way may not otherwise read it.
  - Any other write from many is an error.
- **Fields may be fixed-size arrays.** A `[Scratch]` singleton is a library's working memory: kept across frames, but
  not snapshotted, carried or shown.

### 5.5 Events and commands

- `cmd.Emit(Judged(note, Judgement.Great))` and every other `cmd.` lands when its call ends, before the next call
  starts. The verbs:

  | Command | What it does |
  |---|---|
  | `cmd.Emit(Hit(e, 3));` | Emits an event |
  | `Entity e = cmd.Spawn(Note, Lane(2));` | Makes an entity of a prefab's parts (the prefab is optional, written first) and the parts given. A component given replaces the prefab's |
  | `cmd.Delete(e);` | |
  | `cmd.Add(e, Health(3), Frozen);` | Adds components, tags and relations, or replaces their values |
  | `cmd.Remove(e, Health, Frozen, Buff(key));` | A relation goes by its key |
  | `cmd.AddChild(parent, child[, index]);` | Last, or at an index |
  | `cmd.RemoveChild(parent, child);` | |

- **The entity is always first.** A command is a statement of its own. Only a new entity has a value, kept in a variable.
- **A component may be given as a variable that holds one:** `Text t; textAddChar(t, 65); cmd.Spawn(TextLine, t);`.
- **A helper's commands are its callers'**, however deep: they land, stream and keep their order as if written in the
  system. A look gives none, itself or through a helper.
- **One stream per event per frame: every sender runs before the first reader.** A reader listed before a sender is an
  error naming both call paths. So `for (…) { A(); ReadE(); }` with A sending E is an error, and so is calling a sender
  again after a reader.
- **Built-in streams** (`Spawned`, `Deleted`, `Added<T>`, …) count every call whose commands can raise them as a
  sender, library calls included. The same rule and error apply.
- A stream's order is the senders' call order, then the thread, then that thread's sends, as now.

### 5.6 Strings

- **`"COMBO "` in a function's body is a `Characters`:** `count`, and `points`, a code point each, 64 at most. Pass it to a
  helper (`textAdd(t, "COMBO ");`) or keep it in a variable. The escapes are `\n \t \" \\ \'` and `\xNN`.
- `textAdd` has one version for strings and one for numbers (§5.1). `textAddChar` appends one character by its code point.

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

## 8. How it compiles

`Frame` and each `Start` are flattened into a fixed row of **calls** before anything runs. The GPU decides every
condition, and the CPU records the same passes every frame (a `Start`'s only on the frames it runs).

1. **Order is the list's.** The compiler places only generated steps: playback after a call that records, index
   rebuilds, and each event's sort, between its last sender and its first reader.
2. **Barriers stay as they are.** `SpineSync` already waits only where two steps touch the same data.
3. **Launch counts.** A call needs its thread-group count before it runs. There are three ways to get it:

   | How | When | Cost |
   |---|---|---|
   | Fixed | The count is a literal and nothing gates the call | None |
   | Shared pass | Everything the count and the gate read holds from where they're worked out | None of its own: one pass at frame start does all of them, and playback redoes it after it plays |
   | Own step | The count reads data written earlier in the frame | A one-thread dispatch before the call (~7.7k cycles); consecutive ones share one |

   A call that runs 0 groups still costs its indirect dispatch, ~4.6k cycles (§9 step 0).

4. **An `if` or `switch` costs at most one step, however big its blocks.**
   - **When nothing in the frame writes what the condition reads,** the condition joins the shared pass and costs
     nothing.
   - **Otherwise it is one step:** one thread works out the condition, writes it to a word, and writes the launch count
     of every call in its blocks (the count, or 0). Nothing after that step writes the word, so the blocks' calls stay
     in the shared pass, which now reads the word. A nested one's step is gated by its outer word.
   - **Under no condition does a call get a step of its own.** Today's `when` gives every `once` system its own args
     step, on a uniform as well as on frame-written data: 9 extra dispatches for an `if` around 9 calls, against 1 here.
   - **A skipped block still costs its calls' empty dispatches**: ~7.7k cycles for the step plus ~4.6k a call. The
     launcher's `switch` skips two screens' calls every frame; at 10 calls a screen that is ~100k cycles, ~1% of a
     240 Hz frame. Worth it for one fixed recording; §10.4 is the lever if it grows.
5. **Results:** each call has a word. All of them are cleared at frame start, so a call that doesn't run reads false.
   The `if` that tests a result is the step after its call.
6. **Calls, not systems.** Steps are keyed by call path, `Frame/UpdatePlay/JudgePresses`, which the IDE, PERF and errors show.
   A system called twice is one shader with two steps, each with its own args row.
7. **Loops:** around one call, the existing `repeat` rounds; around several, written out round by round. The counter
   reaches the system as the round.

## 9. The work, in order (on the branch)

0. **Price a barrier. Done (2026-12-19).** RTX 4060 Laptop, driver 620.85, at 1.7–2.5 GHz. `Tools/Bench` Spine mode
   ran probe worlds of 64 chained systems with `XANADU_GPU_TIMES=1 XANADU_GPU_PER_PASS=0`, so only the world's
   `spine` scope was timed. Each cost is (world − a world with none) / 64, as the mean of 15 one-second reports. The
   probes were generated in scratch and are not kept.

   | A call that… | Cycles |
   |---|---:|
   | runs one thread, direct (each on its own pool, so no barrier) | 7.8k–7.9k |
   | the same, with a barrier before each (all on one pool) | 7.6k |
   | the same pipeline again (`repeat r < 64`) | 7.9k |
   | runs 16,384 threads, without / with a barrier before each | 9.3k / 8.9k |
   | runs 0 groups, its args from the shared pass (a query gated by a uniform) | 4.6k |
   | runs 0 groups behind its own args step (today's `when` on a `once`, uniform or frame data) | 12.0k–13.5k |
   | runs 0 groups behind an empty query (no `when`) | 4.6k |

   - **A barrier costs nothing measurable**, after narrow or wide work. The cost is the dispatch itself: ~8k cycles,
     ~3.3 µs. Rule 6 and §8 count dispatches.
   - **An empty indirect dispatch is not free:** about 60% of a real one.
   - **An own args step is one more dispatch** (12.3k ≈ 4.6k + 7.7k).
   - **Pipeline switches cost nothing measurable** (`repeat` vs 64 distinct systems).
   - Spine.md §10.9 blames the idle world's 0.59 ms on barriers. By these numbers it is dispatches.
1. **Parser and model. Done (2026-12-19):** `XSlang/Frames/`, tested by `XSlang/Tests/FrameProgramTests.cs` and
   `FrameProblemTests.cs`.
   - `FrameParser` reads the new syntax and refuses the old, naming what replaced it. Shared declarations (components,
     tags, events, relations, uniforms, pools, inboxes, outboxes, `module`, `using`) go through the old
     `DeclarationParser`.
   - `FrameProgram` sorts functions into lists, systems, looks and helpers, and gives each system its `SystemShape`.
   - It checks every list call: arguments, conditions and results.
   - `SystemParser` keeps the old stack language until spine.md §8.6's cutover deletes it.
2. **Flattening and checks. Done (2026-12-19):** tested by `XSlang/Tests/FrameRowTests.cs`.
   - **`FrameFlattener`** turns `Frame` and each `Start` (libraries' first, in `using` order) into a `FlatRow` of calls
     and tests.
     - A list is written out where it is called.
     - A `for` is written out round by round, its counter's value passed on.
     - Each step keeps the `Gate` (test and branch) it runs under.
     - A condition's system call is the step before its test.
   - **Paths** are `Frame/UpdatePlay/JudgePresses`. A round adds `[d=2]`, and a test is `if@line` or `switch@line`.
   - **A `for` counts between number literals**, not constants. Named limits wait for a use.
   - **Checks:**
     - a list that reaches itself
     - each event's senders before its first reader (`FrameStreams`; a call sends what its helpers send)
     - singleton writes from many (`SingletonWrites`)
     - the names a condition reads (`FrameConditions`)
     - another module's lists named through its alias
   - **Built-in streams** are raised by `Spawn` (`Spawned`, every `Added`), `Delete`, `Add<T>` and `Remove<T>`. A
     spawn raises `Added` only for what it makes (step 4).
3. **Launch counts, conditions, results, loops and `Start`. Done (2026-12-19):** `XSlang/Frames/FrameLowering.cs`
   lowers a flattened program to today's `SpineIr`; `SpineBackend.CompileFrames` builds it. Tested by
   `Slang/Tests/FrameListGpuTests.cs` on the GPU: a block whose call changes its own condition, a system called twice,
   a result from no threads, nested `if`s in a `for` passing its counter, `f++`'s value from 1,000 threads, a `switch`
   on an enum result, and `Start` not re-run by a reload that keeps the world. An event sent and read in a loop is
   `FrameRowTests`' (step 2). A test counts a frame's dispatches from the plan, so a change that adds one fails.
   - **Each call is a Doll 1 system of its own** (`Scan__7`), chained `after` the step before it, so the row's order is
     the plan's. Its passed numbers are constants on its body's first line, and errors keep the body's lines.
     - Each call compiles its own shader, so a system called twice is two shaders, not one (§8 item 6). Sharing one
       is a compile-time saving for later; it changes no dispatch.
     - A `for` is always written out, even around one call: no `repeat` (§8 item 7).
   - **Words:** `pool Buffer _spineFrameWords`, the tests' words, then the results'. A row whose calls return
     something starts with one step that clears its result words (bool to 0, an enum to no case's value), so its
     `default` is what a call that didn't run reads.
   - **A test is one 1-thread step, always dispatched.** If its outer branch is open it writes its word (1/0, or the
     open case's number for a `switch`, so a gate names nothing of another module's), then works out again the args of
     every batched call whose innermost test it is (`SpineGateCodegen`). A call under a deeper test is that test's: its step always lies between.
     - Every test is a step. Folding a test whose condition holds all frame into the shared pass (§8 item 4) is not
       built.
   - **A gated call keeps batched args**, a `once` call too: its args give 0 groups when its gate (`SpineDoll1System.Gate`,
     a Slang bool over the words) is false. A gated call is never direct. So no call has an args step of its own.
   - **Singletons with fields** are a struct in `pool Buffer _spineSingle_T` (one row); a parameter reads and writes
     that row. From many threads, each update is a helper per field and operation over `InterlockedAdd/Max/Min`.
   - **`Start` steps** carry `Doll1Step.Start`, the module they begin: `SpineSteps` skips them once the world has had it.
     A frame cut short keeps the choice for the frame that finishes it. They never fuse with other steps.
   - A library in another folder (another unit), its calls under the game's tests: `Slang/Tests/FrameLibraryGpuTests.cs`.
4. **Runtime** for singletons, prefabs, commands, per-entity events and `[Scratch]`. Done (2026-12-19).
   - [x] **Commands** (`FrameCommand`, `FrameCommands`): checked, then lowered to the statements today's back end already
     records and plays back after each recording step, so its playback, event sorts and dead-target errors are kept.
   - [x] **Prefabs** (`FramePrefabs`): spawning from one, and running over what one made.
   - [x] **Singletons' first values**: one `Start` step a module that has any, before every `Start`.
   - [x] **Singletons built as a prefab** (`FrameSingletons`): an entity, its handle in a buffer of one row, made by the
     first-values step.
   - [x] **An entity's events** (`FrameEvents`): the event's sort step also lists its rows by entity, so grouping costs
     no dispatch. Each entity the system runs over finds its own by binary search, so one over very many entities pays
     a thread for each that has none.
   - [x] **Singletons through an edit** (`FrameFirstValues`): the world keeps a word for each first value it has had, in
     a singleton of its own (`_spineMade_module`), so the first-values step sets only what is missing. It runs on the
     first frame of any world made, carried in or put back.
     - A `pool Buffer` of one row whose fields changed is copied field by field (`SpineBufferMatch`); one of many rows is
       kept whole or starts empty, as before.
     - World files hold the fields and the modules.
   - [x] **`[Scratch]`**: in no snapshot, carry or graph, and zeroed, then given its first values, when a snapshot is put
     back. The engine's own per-frame buffers (the words, events by entity) are the same.
   - [x] **Commands in a helper** (`FrameHelpers`): lowered in the helper's own function; whose emit it is, and its
     number, are a thread's statics, so a helper's events fall between its caller's.
   - [x] **An empty playback priced: 8.0k cycles**, a whole dispatch (RTX 4060 Laptop at 2.48 GHz, step 0's method: 64
     chained calls cost 15.7k each with a `spawn` that never fires and 7.7k without, 12 one-second reports each, with
     `XANADU_TERMINAL="vsync off;maxfps 0"` or the GPU idles at 210 MHz).
     - Every call that spawns, deletes, adds or removes pays it each frame, also when skipped or when it recorded
       nothing: a skipped one is ~12.6k, not §8 item 4's 4.6k. It is ~0.08% of a 240 Hz frame a call, so it stays.
     - The lever if it grows: dispatch playback from args the first recorded command sets, ~4.6k when there are none.
   - Tested by `XSlang/Tests/FrameCommandTests.cs` and, on the GPU, `Slang/Tests/FrameCommandGpuTests.cs` and
     `FrameWorldGpuTests.cs`, `FrameReloadGpuTests.cs` and `FrameHelperGpuTests.cs`; singletons and event arrays by `XSlang/Tests/FrameSingletonTests.cs`.
5. **Engine core, written fresh:** input with timed presses, the clock, music with its heard position, sound, file
   requests, spawning from rows, text, and drawing looks (§3.3). In parallel: the `.sm`/`.ssc` parser
   (`Serialisation/`) and the songs folder (`Storage/`), with tests on small inline simfiles.
   - [x] **Looks** (`FrameLooks`): the body is a function of its own, and a fragment system blends what it returns into the
     entity's target, so today's draw prep, order and backdrop are kept.
   - [x] **`Count<T>()`** in conditions and in `[Threads(…)]` and `[Groups(…)]`, which read singletons too
     (`FrameConditionText`). It sums the archetypes that have T, one thread reading a count each, as the last playback
     left them.
   - [x] **The engine's own components** by name (`FrameEngine`).
   - Tested by `XSlang/Tests/FrameLookTests.cs` and, on the GPU, `Slang/Tests/FrameLookGpuTests.cs`.
   - [x] **`BeforeFrame()`** in `engine.…` modules, at the head of the `Frame` row, dependencies first.
   - [x] **Input** (`Assets/Shaders/Frames/engine/input.xs`): `Keys`, `Pointer` and `Pad`, and a `KeyPress` for every key or
     button that went down, oldest first, with how long ago it was. One dispatch.
     - The times are SDL's own (`Inputs.Presses` in MoonWorks), so two presses of one key inside a slow frame are two
       events. They are on tapes and in world files, and go to one world frame only.
     - Pads and the pointer stamp their buttons too, but only the keyboard is expected to matter for judging.
   - [x] **Sound and music** (`engine/sound.xs`): `Music.position`, `musicPositionAt(m, press.secondsAgo)` for a press's time on the song, and
     one command at a time to the host's player. One dispatch; what a frame asks goes out with the next.
     - The player is today's `HostCore/SpineSounds.cs`, which finds songs by key: the library's, or one a chart was
       opened from (`SongKeys.Open`).
   - The clock needed nothing: `time`, `dt` and `frameIndex` are there in every system.
   - These three were run by hand on sent rows (presses, key repeat, pads, a song's time, a list and a chart). Not yet played
     with a real keyboard, track or packs folder.
   - New-syntax engine files live in `Assets/Shaders/Frames` until the swap: the IDE reads everything under
     `Assets/Shaders/Spine` as old-syntax modules.
   - [x] **Songs** (`engine/songs.xs`, `HostCore/SpineSongs.cs`): `listSongs` and `openChart` ask, the host reads the files
     off the frame, and every row of an answer is there for one frame, the one `Songs.listArrived` or `chartArrived` is 1 in.
     One dispatch. The launcher's own file requests; nothing more general is built until something else needs files.
     - A replay reads the files again, so an answer may land in another frame than it did.
   - [x] **Spawning from rows** needed nothing: `[Threads(noteRows.count)]` with a `cmd.Spawn`, and an inbox grows to what is
     sent.
   - [x] **The game exe opens a frame-list world**: `./run.sh game --stack=Frames/<module path>`, with every module it uses
     (`SpineModules.CompileFrames`). A four-lane scroller of 400 notes ran in it by shot. The IDE still reads only the old
     syntax, and plans aren't cached, so each launch compiles.
   - [x] **Text** (`engine/text.xs`): a `Text` is up to 64 characters on an entity, drawn in its `DrawRect` from the host's
     font strip. `text.Layout()` keeps each character's place in the component, and a pixel finds the characters near it by
     halving. So a line is one rect, with no mesh and no memory to size. Seen by shot at nine sizes, in both faces and all
     three alignments; its cost isn't measured.
     - It has the strip's characters only: ASCII and 32 more, '?' for any other. A Japanese title needs the outlines of
       `Assets/Shaders/Spine/engine/rich` and `engine/font`, which stay in the old syntax until step 7.
   - [x] **String literals** (`FrameStrings`, §5.6): `textAdd(t, "COMBO ")`.
   - **Aliases reach into code** (`FrameAliases`): `text.textAddChar(t, 65)`, `text.Text t`, `Added<keys.Age>`. Before this only
     lists' calls could use one.
   - [x] **Index rebuilds inside the frame** (§8.1, `SpineIndexSites`): an index is built before a call that reads it, when
     something since its last build may have changed it, and after the last call for a look. So `[Where(Lane == 2)]` and
     `indexEntity<Lane>(…)` see what every call before them did, and an index nothing changes mid-frame is built once, as before.
     - Each further build is 18 more steps, most of 0 groups when nothing changed: ~80k cycles by step 0's price for one,
       not measured. Read an index before changing it where either order would do.
     - A lookup may be written inside a command's arguments: `cmd.Delete(indexEntity<Lane>(2u, 0u));`.
   - [x] **Two modules may declare `Press`** (`FrameNames`, `FrameScopes`): the back end has one space of names, so a name
     two modules declare is written apart in their texts before lowering, as packages' names are, and shown as the
     author's. A name only one module has is untouched.
   - [x] **A write to what is only read is refused** (`ReadOnlyWrites`): `void Raise(Low, DrawOrder o) { o.order = 9u; }` compiled
     and did nothing.
   - **The parser and folder are in** (from branch `claude/stepmania`, `acee2f01`). `SimfileStore.List()` gives the songs and their
     dance-single charts; `SimfileStore.Open(key, chart)` the audio file, `SimTiming` and `SimNote`s
     (`Row, Lane, Kind, EndRow`, kinds Tap, Hold, Roll, Mine).
   - The folder is `user://packs` (`user://songs` holds today's song library). StepMania's `Offset` keeps its sign:
     beat 0 is heard at −Offset seconds. A Warp's length is in rows.
   - Lifts, fakes and holds with no end are dropped and reported.
   - 28 tests on inline files; six real simfiles read cleanly, but with simple timing only. Warps, delays and holds
     on real packs are untried.
6. **The launcher runs. Stop here:** you play it and read it, and the syntax changes wherever it says so before
   anything else is written.
   - [x] **It runs:** `./run.sh game --stack=Frames/launcher/launcher` (`launcher/launcher.xs` the screens,
     `launcher/play.xs` the play). Packs go in `user://packs`. Up, Down and Enter choose; Tab turns autoplay on; D F J K
     play; R restarts; Escape goes back. `demo` (a uniform) plays the Nth chart by itself.
   - [x] **Autoplay scores all Marvelous:** 105 notes, 2 holds and a mine; and 54 notes over tempo changes, a stop, a
     delay and a warp (the 2 notes inside the warp are skipped, as they should be). Both charts are generated; no real
     pack has been played.
   - [x] **Scripted keys** (input tapes) gave the scores worked out by hand: one of each grade and a miss, a dropped hold, a roll,
     a mine under a held key, a restart, leaving and coming back.
   - [x] **Its frame:** 2.03G GPU cycles mid-song against `gameplay_v6`'s 4.05G (`Tools/Bench`, `"stack"`; 90 frames each, 1080p,
     this branch's `gameplay_v6`, which had no notes on screen yet).
     - Nearly all of it is pixels: text 890M, notes 420M, the background 300M. Everything that isn't a look is under 50M,
       and 40M of that is sorting what is drawn.
     - Text and notes cost ~8k cycles a pixel against the background's 160: every pixel copied its components whole. Step 7
       fixed it. Mid-song the launcher is now 1.08G, another moment of the song than the 2.03G: text 514M (3.9k a pixel),
       the background 258M, notes 47M (1.2k a pixel).
   - Windows are StepMania's defaults (22.5, 45, 90, 135, 180 ms; mines 90), from memory, as are its percentage points. Combo counts
     notes, where StepMania counts rows.
   - **What writing it changed:**
     - A list may be called under a test of another folder's. The gate named the caller's enum, which the callee's folder
       can't see: a `switch` now writes its open case's number.
     - Helpers read an inbox's `count`.
     - A component variable may be declared after a comma (`Text big = …, small = …;`) and then spawned.
     - `?:` works in a command's component: `Judged(lost ? HoldDropped : HoldOk)` was read as a named field.
   - **What reads badly**, for you to judge:
     - A singleton's handles and state are passed to every system that needs them; `UpdateHoldsAndMisses` is the longest body.
     - A component returned by a function can't go straight into `cmd.Spawn`: it needs a variable first.
     - Text made in code takes four lines a label: clear, size, colour, add.
     - A `pool Buffer` with one slot is still `chart.slot(0u)[i]`.
7. **Libraries, written fresh as the next world needs them:** `ui`, then the IDE's panels, render, `touch`. Each old
   module is kept only if still wanted.
   - [x] **`ui.theme`** (`Assets/Shaders/Frames/ui/theme.xs`): the host's colours as a singleton; a widget names one by index.
   - [x] **`ui.ui2d`** (`Frames/ui/ui2d.xs`), the first part: boxes, rows and columns that size to what they hold or grow, words,
     fills and buttons, with presses as events on the widget (`ui.Clicked[] clicks`). `ui.HandleInput()` and `ui.Layout()` are the two lists.
     - Layout is one workgroup walking each tree down, up and down again, so a tree may be any depth and nothing is kept
       between frames: 12–14M cycles a frame for `ide/frame` with no tabs sent.
     - One look draws a widget's fill and its words. Equal `DrawOrder`s draw by entity, then by look, so two looks
       would put every fill of a tie under another's words.
     - `learn/widgets.xs` is the worked example: tabs, a counter and a note.
   - [x] **Scrolling** (`ui.Scroll`, `ui.List`): what is in the widget moves along its Stack's way, by the wheel (the innermost one
     under the pointer) or its bar (dragged, or its track pressed). `Scroll.offset` may be set; Layout keeps it in range.
     `learn/list.xs` is the example. Run on input tapes: wheel, track, drag, both ends, across, and a press on a cut row's
     hidden part.
     - The bar is drawn by the widget's own look along its far edge, so only pixels there read the thumb. Read by every pixel it
       cost 370 cycles each. The widget look is now 1,078 a pixel on `ide/frame` (976 before).
     - Layout is 48M with a list of 60 rows against 13M without: one thread places all of a parent's children. A list of
       thousands should hold only the rows in view until that is split up.
     - Shift and the wheel don't scroll sideways, and there are no keys for it yet.
   - [x] **A `Text` made by itself is drawn by its own entity's look**, with `text.textCoverage`; `text.TextLine` is still drawn by the library.
   - [x] **The IDE's tabs and status bar** run on them. `Frames/ide/` holds what was written ahead in `Spine/ide/`. Not joined to
     the host: the IDE still draws its CPU strip and bar (Docs/engine.md §2).
   - [x] **Looks cost less** (`SpineWorldAbi`, `FrameLooks`): a draw's corners find where its entity's components are, once, and an
     array component is read in place. The widget look went from 9.5–9.9G to 2.1G a frame on `ide/frame` (its full-screen panel and
     bar, no tabs sent) and from 888M to 401M on `learn/widgets` (RTX 4060 Laptop, 1080p), before
     scrolling was added.
   - [x] **Fixed on the way:**
     - A component named or given some of its fields in a spawn keeps its declared defaults; the rest were zeroed.
     - An alias works in a prefab member's arguments.
     - A singleton's field may have a type from another module (`text.Text original;`).
     - An entity whose look reads a component only its material or theme has is drawn. It was skipped, in both syntaxes.
   - [x] **Keyboard focus** (`ui.Focus`): a press or Tab gives a `Focusable` widget the focus. Tab follows tree order and scrolls the
     widget into view; Enter and Space click it. `focus.typing` is 1 while a field has it, so a game can skip its own keys.
     No new dispatch: it is in the system that handles the pointer. The outline is one more look.
   - [x] **Text fields** (`Frames/ui/field.xs`): one line, selection by pointer and keys, words, cut, copy, paste, Escape to undo
     the whole edit, and the text scrolls to keep the caret visible. One dispatch for all fields. `learn/fields.xs` is the example.
     - 64 characters at most, and only the font strip's characters: any other becomes '?'. No undo within an edit.
   - [x] **Number fields** (`Frames/ui/number.xs`): drag to change, click to type. Two dispatches, only in a world that uses the module.
   - [x] **Typed characters and the clipboard** (`Frames/engine/typing.xs`, `HostCore/SpineTyping.cs`): the host sends characters after the
     keyboard layout and input method, and only while a field has the focus, so an input method never takes a game's keys.
     A paste arrives as typed characters, so it is on the tape and a replay doesn't read the clipboard.
     - Input tapes are version 6 and world files `XWB7`; older ones are refused.
     - Run on input tapes, and copy and paste with a clipboard of its own. Not yet typed into with a real keyboard.
   - [x] **Popups** (`ui.Popup`, `ui.PopupState`): a popup is a child of the widget it belongs to, or of none. It is laid out as a tree
     of its own, below the widget, beside it or at a point, and flipped or moved to stay on the target. It draws over
     everything; a press outside it or Escape closes it and does nothing else. Popups nest, 8 deep. No dispatch added.
     - An open popup gets the keys: a focused widget outside it doesn't (`ui.focusHasKeys`), and Tab stays inside it.
   - [x] **Menus** (`Frames/ui/menu.xs`): menu bars, dropdowns, context menus and submenus, by pointer and keys. An item is one entity; its
     shortcut is in the same Text. `menu.Chosen` and `MenuState.value` say what was chosen. One dispatch, only in worlds that use it.
     `learn/menus.xs` is the example. Run on input tapes.
     - With a menu and a submenu open, Layout is 35M against 13M, and the items cost 5.9k cycles a pixel (rough: the GPU was shared).
     - A menu taller than the target is cut, not scrolled. A label and its shortcut share 64 characters.
   - [x] **The fields' right-click menu** (`Frames/ui/field_menu.xs`): Cut, Copy, Paste and Select all, one menu shared by every field. One dispatch.
     Cut and Copy aren't dimmed when nothing is selected; they do nothing then.
   - Worlds without fields or menus cost what they did: `learn/widgets` 450M cycles a frame (459M before), `learn/list` 1,295M (1,267M),
     one run each. `learn/fields` is 272M, nearly all of it pixels: 67M the fields, 27M two placeholders (4.9k a pixel).
   - Still to write: the other IDE panels, render, `touch`.
   - **What reads badly**, for you to judge:
     - Only a system that runs once may set a singleton, so a per-tab system that reads the tab's click can't set the selected tab. `ui.PointerState.clicked` gives the widget to a once system instead.
     - `popups`, `menus` and `focus` are passed through nearly every helper of the menus and fields.
     - A singleton built as a prefab has no `.id`: `Entity button = clearButton;` first, or `has<ClearButton>(pointer.clicked)`.
     - A widget's own words are set by `text.textAdd(*at<text.Text>(reset), "Reset")`.
     - An alias can't share a name with any variable, so `using ui.field as field;` forbids a parameter called `field`. The examples
       say `fields` and `numbers`.
     - The status text holds 64 characters, a `Text`'s size. The host sends up to 128 and the rest is cut.
8. **The shader docs**, by hand.
9. **Tools:** completions, lint, outline, rename, the graph, PERF and the step cut, all on call paths.
   - The editor marks a list's calls as steps: in a list, `Foo();` is a dispatch; in a system, it's an inline call.
   - **Late reads warn:** a call reading data that only a later call writes this frame sees last frame's value.
     `[LastFrame]` on the system says that is meant.
10. **Swap:** the branch replaces `main`'s Spine. Then delete `after`, `when`, `repeat` and `each`, and update
    spine.md and agents.md (§2 rule 5).

## 10. Open

1. **Draw geometry** (`each meshlet`, `each corner`, `each point`) and `each pixel`. Proposed: attributes, as
   `[Threads]` is: `[Meshlet(64, 96)]`, `[Corners(3)]`. Their bodies would not change.
2. **Work that spans frames** ("wait 2 s, then show the results"). For now, a timer checked in a list.
3. **Library memory sizes.** Rule 4 makes sizes the engine's job, so `touch`'s tables must be sized from what the world
   holds. Plain text needed none; decide when `touch` or rich text is written.
4. **Skipped calls without their dispatch.** The device layer runs GPU-written compute sequences
   (`DeviceLayer.Generate`, VK_EXT_device_generated_commands; used by `Rendering/Passes/ComputeNodes.cs`). A block's
   calls could become one generated execute, sized by its condition's step, so a skipped block records nothing.
   Sequences in one execute are unordered, so it needs one execute per call, or calls with nothing between them. Price
   it before building.

## 11. Risks

- **Cost of more, smaller systems.** A frame list favours many small systems, many of them one thread, and each
  costs ~8k cycles to dispatch however little it does (§9 step 0).
  - Fusing (`SpineFusedCodegen`) already runs consecutive small steps as one dispatch on one workgroup. That suits them,
    but only the engine's world uses it, and it doesn't suit wide steps.
  - Measured at step 6. If the launcher costs more than `gameplay_v6`, fusing has to pick small runs inside any world.
- **Skipped branches still cost.** A skipped call is still recorded, with 0 groups: ~4.6k cycles (§8 item 4, §10.4).
- **Timing is the game.** A press judged a frame late is a wrong judgement.
  - Timed presses and the heard music position are engine core, not polish.
  - The autoplay checks the path end to end; a player checks the feel.
- **A long branch.**
  - `main` gets no new Spine features meanwhile, and Spine work done on `main` is rewritten on the branch, not merged:
    keep it to fixes.
  - The DATA work edits `SpinePlan`, `SpineLayouts` and `SpinePlanCache`, which the branch also changes. Commit it
    before the branch starts.
- **No shader IDE on the branch** until `ui` and the IDE's panels are rewritten. Until then the launcher is tested with
  the game exe and `--shot`.
