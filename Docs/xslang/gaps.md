# XSlang: gaps that keep coming back

> What the AR Infinity work (`Assets/Shaders/Spine/ar_infinity`) had to write around, checked against the other Spine modules and the
> compiler on 2026-12-23. Nothing here is implemented. Ranked by how much repeated code each would remove, except that §2 holds small
> compiler fixes, which are worth doing for other reasons.
>
> Line numbers are from the uncommitted working tree of that day, which another session was editing. Where one is off, go by the function's
> name.
>
> "Compiled" means a small program of that shape went through `SpineBackend.CompileFrames` without an error. None was run, and no GPU cost
> was measured.

| # | Gap | Kind | Places | Status |
|---|---|---|---:|---|
| 1.1 | Rows sent between host and GPU have no "arrived" | Language | 17 in 13 modules, and 7 host classes | Done (`delivery`, `request … answer`, `GpuBridge.DeliveryChannel`) |
| 1.2 | A pool doesn't know how many of its rows are used | Language | 14 | Done (`pool List` with `add`, `clear`, `setCount`, `count`, `data`, multi-slot) |
| 1.3 | No way to append sent text to a `Text` | Library | 21 | Done (`engine/text.xs`: `TextRange`, `textAdd`, `textAddPacked`) |
| 1.4 | Settings are written out four times each | Library | 5 files, about 180 lines | Done (`ui/setting_rows.xs`: `SwitchSetting`, `SliderSetting`, `TurnedBy`, `add`) |
| 1.5 | No shared binary search | Library | 6, and 7 in the font code | Done (`engine/search.xs`: `firstWhere<F : IFunc<bool, uint>>`) |
| 1.6 | No "changed since last time" | Library | 7, and 3 outside | Done (`engine/state.xs`: `changed`) |
| 1.7 | Small drawing functions are copied | Library | about 20 | Done (`engine/shapes2d.xs`: `random`, `distanceToSegment`, `designScale`, `blendOver`, plus SDF/easing/hash) |
| 2.1 | Sizes named through an alias, expressions, and surface sizes | Compiler | 12 literals | Done (`%`, `>>`, `& \| ^ ~`, `min`/`max`/`clamp`/`abs`, surface `size`/`count`/`mips`) |
| 2.2 | Vector constants can't share a declaration | Compiler | few | Done (`SlangModules.AsGetters` & `SpineUnitHeader.Getters`) |
| 2.3 | A `groupshared` clashes with a function or constant of its name | Compiler | 1 | Done (`SpineGroupShared.Hoist` with unique names & `#line`) |
| 2.4 | A new entity can't go straight into a field | Compiler | 7 | Done (`FrameCommands.AssignStart` & `CallBodyRewrite`) |
| 2.5 | Conditions can't read `time`, `dt`, `frameIndex` or `screenSize` | Compiler | few | Done (`FrameConditions`) |
| 2.6 | Structs have no `==` | Compiler | 2 | Done (`engine/sound.xs`: `Song` `==` / `!=`) |
| 2.7 | No `\u` in strings | Compiler | 1 | Done (`StringLiterals.Decode`: `\u{...}`, `\uXXXX`, `\r`, `\0`) |

## 1. Repeated code

### 1.1 Rows sent between host and GPU have no "arrived"

An inbox holds its rows for one frame and says nothing about whether they are new. So each module that takes rows from the host numbers them by
hand: compare the number, check that every inbox is there, set a flag for this frame, copy the rows out, and send the number back so the host
stops sending.

- **Taking rows** (`head.x + 1 == State.sent`, a `copy` field, a `Copy…` system, an `Acknowledge`): `ide/output.xs:54`, `ide/perf.xs:89`,
  `ide/resources.xs:69`, `ide/explorer.xs:96`, `ide/data.xs:129`, `ide/find.xs:102`, `ide/manual.xs:76`, `ide/inspect.xs:129` and `:133`,
  `ide/world.xs:105` and `:109`, `ide/timeline_marks.xs:117`. `ide/code.xs:52` does it with a number in the row.
- **Asking and being answered** (a counter in an outbox, a state inbox, `…Arrived` for one frame): `BeforeFrame` in `engine/osu.xs` and
  `engine/songs.xs`, two requests each. They are the same function but for names and one field.
- **The host's half**: `IdeLinesLink`, `IdePanelRows`, `IdeWorld`, `IdeWorldTree` and `IdeTimelineLink` each keep a number and an
  acknowledged number per list. `SpineOsu.Update` and `SpineSongs.Update` differ in three lines.

```c
// Before (ide/output.xs), beside two inboxes, an outbox and two fields of OutputState
void TakeHeader()
{
    OutputState.copy = 0;
    if (ideOutputAt.count < 2) return;
    uint4 head = ideOutputAt[0];
    if (head.x + 1 == OutputState.sent || ideOutputLines.count < head.y) return;
    OutputState.sent = head.x + 1;
    OutputState.copy = 1;
    lines.setCount(OutputState.list, head.y);
}
void Acknowledge() { ideOutputAck[0] = uint4(OutputState.sent, …); }

// After
delivery Output { lines.Line lines[512]; uint4 summary[8]; }

void TakeData() { if (Output.arrived) { TakeCount(); CopyLines(); } }
[Threads(Output.lines.count)] void CopyLines(uint i) { lines.setLine(OutputLinesList, i, Output.lines[i]); }
```

```c
// A request and its answer (engine/osu.xs)
request OpenMap { Song map; } answer { uint found; MapInfo info; float4 colours[9]; }

osu.OpenMap.send(map);
if (osu.OpenMap.answered) TakeMap();
```

A `delivery` is a group of inboxes that arrive together. The compiler adds the number, the check and the acknowledgement; the host calls one
`Deliver(name, rows…)`, which resends until it is taken. A `request` is a numbered outbox with a delivery that answers it.

- **Touches:** the declaration parser and `Syntax.cs`, `FrameLowering` (a hidden singleton row, an outbox, and a step before `Frame`),
  conditions (`Output.arrived`), and a numbered send in `GpuBridge`. Snapshots need care: a restored world must ask again, as
  `SpineSongs` does now.
- **Recommendation:** do it, the delivery first and the request on top of it. Every new host service copies this again, on both sides.

### 1.2 A pool doesn't know how many of its rows are used

`pool Buffer` has `rows` (the room) and no length. (`count` is how many slots the pool has.) So each pool has a counter somewhere else, or ends at
the first row of zeroes.

- **AR Infinity:** `map.Map.many` for `objects`, `combo.Combo.many` for `times`, `Taken.curves` and `Taken.hits`
  (`ar_infinity/osu_map.xs:20`). `kiai.sections` and `breaks.breaks` have "unused rows are 0", so `TakeKiai` and `TakeBreaks`
  (`osu_map.xs:67`, `:73`) run over all 1,024 and 256 rows to clear what they don't fill.
- **Elsewhere:** `rootCount` and `widgetCount`, one-row pools beside `roots` and `widgetsByOrder` (`ui/ui2d.xs:153-157`), `eventCount`
  (`ui/code_view.xs:63`), `soundCount` (`engine/sound.xs:28`), `ideWorldOpens[1]` (`ide/world.xs:200`), `Game.chartCount`
  (`launcher/launcher.xs:97`), `LightList.count` (`render/lights.xs:54`), `ShapeList.count` (`render/shapes.xs:118`).
- What happens when one is full differs each time: `ui2d` and `sound` drop the row, `lights` doesn't check.

```c
// Before
pool Buffer roots { type: Entity, rows: MaxRoots };
pool Buffer rootCount { type: uint, rows: 1 };
uint n; InterlockedAdd(rootCount[0], 1, n);
if (n < MaxRoots) roots[n] = e;

// After
pool List roots { type: Entity, rows: MaxRoots };
roots.add(e);                              // from any number of threads; what doesn't fit is dropped and reported
roots.clear();
[Threads(roots.count)] void Place(uint i) { … }
```

- **Touches:** `SpinePoolLowering`, `SpineUnitHeader` (a one-slot pool is a bare pointer there, so it needs the wrapper that pools of many slots
  have), the word that holds the length, and the host's fill, which would set it. `SpineOsu`'s `Info` row would lose six of its nine fields.
- **Field-by-field copies** (lead 8) mostly shrink with this: `TakeCombo` and `TakeKiai` become a copy of `count` rows. What is left of
  `TakeObjects` and `TakeCurves` is real work, pixels from playfield units, and needs no feature.
- **Recommendation:** do it, after 1.1 or with it, as a delivery wants the same `count`.

### 1.3 No way to append sent text to a `Text`

`textAdd` takes literals and numbers. Text from the host is rows of packed characters or code points, and each module has its own loop.

- **Packed, four to a `uint`, 19 loops:** `addPacked` is written four times with the same body (`ui/lines.xs:166`, `ui/table.xs:299`,
  `ide/data.xs:313`, `ide/projects.xs:112`) and a fifth time over `charAt` (`ide/page.xs:301`). Others: `ide/output.xs:78`,
  `ide/perf.xs:147`, `ide/resources.xs:118`, `ide/inspect.xs:250` and `:311`, `ide/data.xs:224`, `ide/find.xs:150` and `:162`,
  `ide/game_panel.xs:173`, `ide/timeline_marks.xs:76`, `ide/code_tabs.xs:81` and `:91`, `ide/code_status.xs:25`, `learn/tree.xs:64`.
- **Code points, 2:** `addMapText` (`ar_infinity/map_list.xs:47`) and `addSongText` (`launcher/launcher.xs:84`), with `MapText` and
  `SongText` the same struct.

```c
// After, in engine.text
public struct TextRange { uint at; uint count; };
public void textAdd(inout Text t, uint* points, TextRange r, uint most = MaxTextChars);   // ends in … when cut
public void textAddPacked(inout Text t, uint4 row);                                        // to the first 0

text.textAdd(name, osu.osuText, row.title, 34);
```

A helper that takes an inbox as `uint*` compiled.

- **The 64-character limit** is documented (frame-lists.md §3) and comes from `Text` being a component of fixed size. The map list cuts its titles
  to 34 for the width of the row, not for the limit. No change needed.
- **Recommendation:** do it. It is a library change of a few functions and removes the most copies for its size.

### 1.4 Settings are written out four times each

Each setting is a field of `Rows`, a line in `build`, a line in `Apply` that copies the value out, and often a line for its key:
`kiai_settings`, `break_settings`, `flashlight_settings`, `sound_settings` and `map_settings`.

**The language already has most of the answer.** A singleton may be built as a prefab, and its fields are read by name (frame-lists.md §5.4).
`ui/slider.xs:8` shows it: `singleton MuteSwitch : slider.SwitchBox { }`. The IDE's buttons are written so (`ide/perf.xs`). A setting can then be the
switch itself:

```c
// Before, in four places
singleton Rows { Entity on; Entity strength; … }
Rows.on = rows.addSwitch(group, "On  (8)", kiai.Kiai.on);
if (input.keyPressed(input.Key1 + 7)) rows.turn(Rows.on);
kiai.Kiai.on = rows.isOn(Rows.on);

// After: On.on and Flash.value are the settings
public singleton On : rows.SwitchSetting { slider.Switch(true, 1); rows.TurnedBy(input.Key1 + 7); }
public singleton Flash : rows.SliderSetting { slider.Slider(0.35, 0, 1); }
void build(Entity parent) { Entity group = …; rows.add(group, "On  (8)", On); rows.add(group, "Flash on the beat", Flash); }
```

This compiled, with `add` attaching the singleton by `cmd.AddChild` and one system turning every switch by its key. It drops the `Rows`
singletons, the copying and `isMade`, as a singleton is there before any `Start`.

- **Touches:** `ui/setting_rows.xs`: an `add` that takes the control, two prefabs, `TurnedBy` and its system.
- **What it costs:** the module that owns the setting then uses `ui.setting_rows`. Where that is unwanted (`ar_infinity/draw`, which other worlds
  use without a menu), a line that copies the value stays.
- **Recommendation:** do it when a settings file is next touched. No language change.

### 1.5 No shared binary search

`while (low < high) { uint mid = …` over a sorted pool: `hitAfter` (`marathon.xs:164`), `Update` (`combo.xs:46`), `firstStartingAfter` and
`firstEndingAfter` (`draw.xs:84`, `:90`), `textCoverage` (`engine/text.xs:286`) and `bornAt` (`engine/particles.xs:331`). `FindSection` (`kiai.xs`) and
`Update` (`breaks.xs`) walk from the first row each frame instead.

**Slang already takes a function as an argument.** This compiled, called from another module:

```c
/// The first i below n for which found(i) is true. It has to be false before that and true after.
public uint firstWhere<F : IFunc<bool, uint>>(uint n, F found) { … }

uint next = firstWhere(map.Map.many, (uint i) => map.objects[i].start > time);
```

- The font code has 7 more (`engine/font/otl.xs:55`, `:63`, `:86`, `:206`, `gpos.xs:80`, `sfnt.xs:126`, `:142`). Those read closely stop at an exact
  match, so they would change shape. Leave them.
- Running maxima (`MeasureEnds` in `map.xs`, the loop in `TakeInfo`) are one short loop each and run once a map. Not worth a function.
- **Recommendation:** add `engine/search.xs` with this one function, after comparing its cycles with the loop in `Tools/Bench`. Mention function
  arguments in frame-lists.md §5.1, which doesn't.

### 1.6 No "changed since last time"

For a component there is `[Changed]` (frame-lists.md §7.9); this is about single values. A field that holds last frame's value, a comparison and an assignment: `lastHold` (`marathon.xs:122`, `ar_infinity.xs:56`), `Player.restarts`
(`marathon.xs:126`), `lastOpacity`, `lastSong` and `lastPreempt` (`map_settings.xs`), `lastVolume` (`sound_settings.xs:36`). Outside:
`ExplorerState.focus` (`ide/explorer.xs:155`), `PerfState.markSlot` (`ide/perf.xs:98`), `ManualState.page` (`ide/manual.xs:80`).

```c
if (holdAt != Player.lastHold) { Player.lastHold = holdAt; … }        // before
if (changed(Player.lastHold, holdAt)) { … }                           // a helper, today: compiled
if (changed(holdAt)) { … }                                            // if the compiler kept the last value
```

- The last form needs a hidden field for each place it is written, and a rule for its first frame, since these start at -1 so that the first value counts
  as a change. It only makes sense in a system that runs once.
- **Recommendation:** add the helper. Five of the seven follow a uniform that a test changes from outside; look again at the compiler's version if new
  modules go on needing it.

### 1.7 Small drawing functions are copied

- **Random numbers from `frac(sin(…) * 43758.5453)`:** `kiai.xs:60`, `ui/gloss.xs:29`, `learn/magi_draw.xs:165`, `new_project/frame.xs:153`, and five
  mockups. `engine/particles.xs` and `map.xs` (`scramble`) have better ones of their own.
- **Distance to a line segment:** `ar_infinity/shapes.xs:17`, `ui/menu.xs:292`, `ide/data.xs:301`, `learn/magi_draw.xs:171`, `mockups/game.xs:28`.
- **One colour over another:** `ui/aero.xs:35` is `ui/ui2d.xs:695` again, though `ui.aero` uses that module and it is public.
- **Sizes in pixels of 1920x1080:** `screenSize.x / 1920` in `kiai.xs:24`, `breaks.xs:42` and `combo.xs:58` and `:131`.
- **Recommendation:** an `engine/shapes2d.xs` with `random`, `distanceToSegment` and a `designScale()`. Move the copies when their files are touched.

## 2. Compiler fixes

### 2.1 Sizes named through an alias (done)

`rows: map.MostObjects`, `outbox uint report[a.Most]`, and an event's or relation's capacity now take another module's constant through its alias, also when two
modules use each other's. An outbox size that can't be worked out is an error; it used to be 1,024 rows without a word.

**The literals can go.** Expressions work too: `rows: Pixels * (Kept + 2 * Stretch)`. The numbers in `draw.xs`, `map.xs`, `kiai.xs` and `breaks.xs` can be written so.

- **Still refused:** `max`, `%` and other functions, and a surface's `size: (W, W)`, which takes only literals.

### 2.2 Vector constants can't share a declaration

`const float3 Aqua = …, Leaf = …;` at the top of a module fails with E30015, also when neither names the other. `SpineUnitHeader.Getters` turns each vector
constant into a property with a pattern that takes everything up to the `;` as the first one's value.

Numbers are not affected: `const uint P = 4, Q = P * 2, R = P + Q;` compiled, and `draw.xs:20` is written so. **Recommendation:** split the declaration before
the pattern runs.

### 2.3 A `groupshared` clashes with a function or constant of its name

`HoistGroupShared` (`SpineSlangCodegen.cs`) moves a system's `groupshared uint open[2]` to the top of the file under its own name, where a function or
constant `open` already is. The error (E30200) then points at `batch.slang`, as the moved line has lost its place. An ordinary local has no such
trouble. **Recommendation:** give the moved one a name of its own, and keep its line.

- Related: errors from Slang quote the generated line (`_spineSingle_S[0].n = …`), so the column is off and the names aren't the author's. The file and
  line are right.
- Names such as `near_`, `half_` and `any_` (`combo.xs`, `draw.xs`, `mockups/arcade.xs`) don't need their underscore: `near`, `half`, `any`, `dot`, `tag` and
  `out` all compiled as locals.

### 2.4 A new entity can't go straight into a field

`List.note = cmd.SpawnChild(…)` is refused by `FrameCommands.Standing`. The error is clear and says what to write. Places that go through a variable only
for this: `ar_infinity/map_list.xs:27`, `ide/explorer.xs:73`, `ide/find.xs:73`, `ide/inspect.xs:106`, `ide/page.xs:151`, `launcher/play.xs:96`,
`learn/physics.xs:71`. The same command inside a helper that returns it can be assigned to a field. **Recommendation:** allow it, by writing
the variable in the lowering.

### 2.5 Conditions can't read `time`, `dt`, `frameIndex` or `screenSize`

`FrameConditions.Declared` lists what a condition may name and leaves the engine's own values out. The generated step can read them: a helper that
does (`bool odd() { return frameIndex % 2 == 0; }`, then `if (odd())`) compiled. **Recommendation:** add them to the list and to §5.3.

### 2.6 Structs have no `==`

`map_list.xs:76` and `:81` compare a song's `keyLo` and `keyHi` by hand. A written `bool operator==(Song a, Song b)` compiled, so `engine.sound` can have one now.
Half of the noise is that `MapRow` and `SongRow` hold two numbers where they could hold a `Song`. **Recommendation:** those two changes, and no
language feature.

### 2.7 No `\u` in strings

`StringLiterals.Decode` knows `\n \t \" \\ \'` and `\xNN`, and the error lists them. `…` itself works, in strings and as `'…'`, so `map_list.xs:50` can say
that and not `0x2026`. **Recommendation:** add `\u{2026}` when that file is next open.

## 3. Leads that didn't hold

- **"Modules can't import each other in a cycle."** They can. Two modules that call each other's functions and use each other's constants, structs and
  singletons compiled, both with a `Start`. Only sizes of pools that go through such a pair fail (2.1). `shapes.xs` is a good split, but nothing forced it.
- **"No easy way to switch a step off."** `if (false) Step();` compiles, and so does a `const bool`. The system still counts as called. It should be in
  §5.2, which doesn't say it.
- **"`rows:` takes no expression."** It does (2.1).
- **"Two pools were left at 10,000 while others grew."** `handles` and `tails` in `map.xs` are used only by the map that is made up there, which has
  `Objects` = 10,000. They are the right size, and should say `rows: Objects`.
- **A feature for the `Dress…` systems.** Six systems in `ui/aero.xs` and two in `learn/physics.xs` add a component to what another module makes. One system
  does for all six: `void Dress(Entity e, ui.Widget, !ui.CustomDraw) { if (has<side.SidePopup>(e) || …) cmd.Add(e, ui.CustomDraw); }` (compiled). By
  frame-lists.md §9 that also saves five calls and their playbacks each frame, against a look at each widget without the tag. A second skin would
  be the time to think again.
- **Packing by hand.** `HitObject.style` in `map.xs` packs five numbers with shifts. A struct with bit fields (`uint pieces : 10;`) compiled as a
  pool's row.

## 4. Additional gaps found (compiler, analysis, and `rafis-skin` audit)

Audited `XSlang/`, `Slang/Spine/`, `XSlang/Analysis/`, and the `rafis-skin` osu branch (`/home/dhs/xanadu-rafis`, commit `dd1d2627`):

| # | Gap | Kind | Status |
|---|---|---|---|
| 4.1 | `switch` case labels in frame lists did not strip module aliases (`case m.Mode.Play:`) | Compiler | Done (`FrameLowering.Case`) |
| 4.2 | `XSlang/Analysis` lacked `delivery`, `request`, `pool List` members, `set<T>`, `count<T>` | Analysis | Done (`Reading`, `Painting`, `Members`, `Expressions`, `EngineNames`) |
| 4.3 | `pool` slot count (`pool T name[N]`) and `mips:` only accepted literal integers | Compiler | Done (`SpinePoolLowering`, `FrameAliases`, `SpineBackend`, `SpineSlangCodegen`) |
| 4.4 | `SpineConstants` lacked bitwise `&`, `\|`, `^`, `~` (e.g. `(N + 15) & ~15`) | Compiler | Done (`SpineConstants`) |
| 4.5 | Non-recording helpers failed to lower `is none` and `frameArena.alloc` | Compiler | Done (`SpineBodyLowerer.LowerAccessors`) |
| 4.6 | Meshlet `corners:` / `triangles:` silently fell back to 64/96 on constants | Compiler | Done (`SpineDrawCodegen.MeshletCap`) |
| 4.7 | String/char literals rejected `\r` and `\0` escapes | Compiler | Done (`StringLiterals.Decode`) |
| 4.8 | Missing keyboard scancodes in `engine/input.xs` (18 places on `rafis-skin`) & copied SDF/easing/hash helpers across 9 skins | Library | Done (`KeyA`–`KeyZ`, `Key0`–`Key9`, `KeyF1`–`KeyF12` in `engine/input.xs`; `disc`, `ring`, `easeOutCubic`, `premulLight`, `hash1` in `engine/shapes2d.xs`) |
| 4.9 | `for` loops and system call arguments in frame lists reject `const` names (`ListParser.For`, `FrameCalls.Passable`, `FrameFlattener`) | Compiler | Open |
| 4.10 | Pure-list vs. system boundary friction (can't mix simple `once` assignments/parameters with list calls; hit in `rafis-skin` `ApplyHardRock`) | Language | Open |
| 4.11 | Multi-pass ping-pong compute parameterization (e.g., `FrostBlur1/2/3` duplicated across two pools) | Language | Open |
| 4.12 | Radio-button / indexed choice-group helper in `ui/setting_rows.xs` (10-skin button boilerplate in `rafis-skin`) | Library | Open |
