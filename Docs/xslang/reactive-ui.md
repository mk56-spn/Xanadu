# Reactive UI: thin rich text, poses, reactions

All five phases are built; the proof waits for the user's word (§9). Once it has it, move what stays true into `frame-lists.md`.

## 1. Goal

Someone should be able to build exotic UI in the shader IDE, from how it looks to how it answers events, and what they build
**is** XSlang: the `.xs` file is what is kept. The IDE's UI tab edits a scene live and writes it into that file in place when it is
saved (`frame-lists.md` §5.7), so whatever is added here needs both a live edit and a lowering. This plan builds what the editor stands on:

1. **Thin rich text**, cheap enough to use anywhere, with effects that are ordinary functions.
2. **Pose**: a widget moves, scales, turns and skews without disturbing layout.
3. **Reactions**: a scene or prefab says what it does when something is true or happens.
4. **Words**: rich text as a widget, whose letters reactions can drive.
5. **The proof**: one strange menu with no hand-written animation system.

What the user dislikes in other UI systems is the test for every choice here: animation that needs code at once, a small fixed set of
possibilities, and animation that can't react to code. So **anything a list offers must be a public function a user could
have written**: motions, letter effects, conditions, skins.

**Not in this plan:** the visual editor, 3D panels, right-to-left or CJK shaping, and turning the code views into rich text.

## 2. Where text stands, measured

RTX 4060 Laptop, `Tools/Bench`, 400 lines of "Quick brown foxes jump" at 16 px, cycles a frame summed over threads. The three
worlds are in `Tools/Bench/Spine` (`text_plain.json`, `text_rich.json`, `text_fx.json`).

| | Whole frame | Its look | Cycles a pixel of the look | Pixels |
|---|---|---|---|---|
| Plain (`engine.text`) | 9.65G | 9.44G | 5,500 | 1.7M |
| Rich, no tags | 18.7G | 18.2G | 21,500 | 0.85M |
| Rich, `[wave][fire]` | 249G | 249G | 37,400 | 6.6M |
| **Rich, no tags, stand-in** | **3.2G** | 2.75G | 3,200 | 0.85M |
| **Rich, `[wave][fire]`, stand-in** | **28.7G** | 28.1G | 4,200 | 6.6M |

- **The cost is the pixel, nothing else.** Layout and the update are 3M each, corners 200M to 380M. Don't spend time there.
- **It is `glyphField`** (`engine/rich/shade.xs`): the exact distance to the outline's curves, worked out at every pixel, several
  times for most effects.
- **The stand-in rows** replace `glyphField` with one load and a box's distance. The picture is wrong, so they are a bound and not a
  result, but they say what baking the field once a glyph is worth: 6 times without tags, 9 times with.
- Cycles include waiting for memory, so compare runs of the same world, not a cycle count with an instruction count.

Memory, from the structs:

| | Now | Planned |
|---|---|---|
| Markup on the entity | 2,052 bytes, always | 132 (up to 128 bytes of markup), or 2,052 as `LongMarkup` |
| One glyph (`RichGlyph`) | 104 bytes | 36 |
| Its quads (3 of `RichQuad`) | 24 bytes | 12 |
| Rows a text is given | a power of two over its bytes, tags included | a power of two over its bytes outside tags |
| "Quick brown foxes jump" in all | about 6.2 KB | about 2.2 KB |

## 3. Decisions

These are settled. If one turns out wrong, stop and say so with the evidence; don't quietly work round it.

1. **Plain `Text` stays, as it is.** It is one quad a line, snapped to whole pixels, inline in the widget, and about 60 files use it. Rich text
   does not replace it. Two representations, each for what it is good at; the user picks by which widget they write.
2. **Markup stays inline on the entity, in two sizes.** A shared pool of characters was considered and dropped: nothing tells
   a library that an entity was deleted, so rows would leak, and snapshots and reloads would have to carry the slices.
3. **A letter effect is a function with an `amount`.** Tags, the typewriter's reveals and reactions all go through it. There are no
   effect flags.
4. **Reactions lower to ordinary source text**, as scenes do (`SceneBlocks.Lowered`), and what they lower to can be read. No new IR.
5. **Motion state sits in a few general components**, never one type per scene or field (240 component types a process).
6. **A reaction owns the field it drives.** Code changes such a field by changing what the reaction reads.
7. **Nothing runs unless a list calls it.** Reactions run where the program calls `React()`.
8. **Rich text in a widget is a child widget of its own** (`ui.words`), because an entity draws from one geometry source and a button already
   has its quad. `ui2d` never imports `engine.rich`, or every UI would load the fonts and their passes.

Nothing is shipped: convert callers and delete what is replaced, in the same phase. No old names kept beside new ones.

## 4. Phase A: thin rich text

Four steps, each measurable alone. Do them in order: A1 is most of the win and touches the least.

### A1. Bake each glyph's field once

`GlyphSlot` gets a baked field beside its curves: a grid of the same field `glyphField` returns (0.5 on the edge, `FieldSpread` = 16 texels
either way, `FieldEm` = 40 to the em), covering the outline's box plus `FieldSpread` on each side.

- **Storage:** `pool Buffer glyphFields { type: uint }` in `engine/font/cache.xs`. The word at texel (x, y) packs four 8-bit samples:
  (x, y), (x+1, y), (x, y+1), (x+1, y+1). A bilinear read is then one load. A Latin letter takes about 3,500 words (14 KB).
- **Slot:** `uint fieldAt` and the grid's size, packed.
- **Room** follows `curveTop` and `bandTop` exactly: `GlyphCache.fieldTop` and `wantFields`, checked in `CheckGlyphRoom`, let go by
  the same `epoch`. A slot that found no room keeps `count` 0, as when curves run out.
- **When:** a pass after `DecodeNewGlyphs`, in the same `DecodeGlyphs`, over the texels of new glyphs only. Queue one job a new
  glyph and spread texels over threads. Never bake a glyph in one thread: 3,500 exact distances would stall the frame.
- **Dispatch:** size it by the texels waiting, so a frame with no new glyph costs nothing. Cap the texels baked a frame (start at 262,144) and
  carry the rest over. Until a glyph is baked, `glyphField` must fall back to the exact path, not draw nothing.
- **Reading:** `glyphField(slot, bold, q, reach)` keeps its signature. It uses the baked field when the letter is small on screen, or when the
  caller reads a soft range. The exact path stays for the edge of large ink, where a 40-texel field rounds corners.
  - Pass which it is; don't guess from `reach`. Soft reads: glow, shadow, fire, bevel, inner, dissolve, hologram's body.
  - Start the ink threshold at 24 px on screen. 8 bits over 32 texels is a step of 0.125 texel; look for banding in the edge at 24 to 40 px, and
    raise the threshold only if there is none.
- `bold` on a font without weights shifts the edge by 0.8 texel: apply it to the baked value.

**Done when:** `text_rich` is at or under 4.5G and `text_fx` at or under 40G; `learn/rich` and `learn/rich_effects` look the same by eye at 100% and
zoomed on small text; `text_plain` hasn't moved.

### A2. Split the glyph into what differs and what doesn't

Today every glyph carries its whole style. Put the style in a **span**: one row for each run of glyphs with the same style.

```c
/// One laid glyph: what differs from its neighbours. 36 bytes.
public struct RichGlyph {
    float2 at;          // the pen on the baseline, from the text's corner
    uint slot;          // its outline; NoGlyph draws none
    float revealAt;
    uint colour;        // stays here: a gradient differs a glyph
    float lineTop;
    uint spanFlags;     // span (16) | space, first and last of its span (16)
    uint sourceAdvance; // markup byte (16) | advance, half (16)
    uint lineHeight;    // half
};

/// The style of a run of glyphs. At most 64 bytes.
public struct RichSpan { size, outline, lean, turn, middle, accent, back, glow, shadow, shadowOffset, link, flags, effects, drives };
```

- A glyph's index is its row less `RichState.first`; don't store it. `RichQuad` packs into one word: glyph in 30 bits, layer in 2.
- **Rooms:** glyphs by bytes outside tags, spans by the count of `[` plus 1. Both can be counted by one scan before laying out. `RichMemory`'s
  allocator (epoch, top, live) then serves two pools: generalise it, don't copy it.
- `RichSpan.middle` (what a `[rotate]` span turns about) is worked out from the span's first and last glyph **after** lines are placed. Today
  `closeSpan` works it out before the line is aligned, and only survives because it stores a difference.
- A new span starts at every tag that changes style, not at every tag: `[wait]`, `[speed]`, `[br]`, `[lb]` and `[rb]` don't.
- `Markup` becomes `words[32]`; `LongMarkup` keeps `words[512]`, for `edit.TextArea` and paragraphs. The layout takes a pointer and a
  length, so it doesn't care which. Markup that doesn't fit fails a GPU check that names the text's entity; it is never cut silently.
- `edit.xs` reads `source`, `flags` and line positions from glyphs directly: give it accessors rather than the packing.

**Done when:** the two demos look the same, `learn/rich_effects`' text field still edits (caret, selection, wrap), and corners' cycles haven't risen.

### A3. Effects become functions

An effect is any public function, in any module of the program, whose first two parameters are one of the types below and `float amount`:

```c
/// Rises and falls along the line.
public void wave(inout rich.Letter l, float amount, float amp = 4, float freq = 3)
{
    l.move.y += amount * amp * sin(time * freq * 2 + l.index * 0.55);
}
```

| First parameter | What it changes | Runs |
|---|---|---|
| `inout rich.Letter` | `move`, `stretch`, `turn`, `lean`; reads `index`, `count`, `size`, `advance`, `age` | per corner |
| `inout rich.Ink` | `colour` and `cover` of the ink; reads the field anywhere near by `rich.field(ink, offset)` | per pixel |
| `inout rich.Under` | paints below the ink; has a `grow` the quad is enlarged by | per pixel, on its own quad |

- **Its name is its tag**, so `[wave amp=6]` calls it. One name may have a function of each kind (`fire` is an `Under` and an `Ink`). Two modules
  with the same effect name is a compile error naming both.
- **Parameters** after `amount` are `float`, `uint` or `float4` (a colour, packed to a word), six at most. They are set by name;
  an unnamed value (`[fire=2]`) is the first. Defaults come from the function.
- **`amount`** is 1 for a tag. For a reveal it is 1 when the letter starts to show and 0 once it has settled, so
  `[reveal=pop]` names an effect too. For a reaction it is whatever the motion says (§7).
- **How a name reaches its function.** The GPU can't call by name, so the compiler writes the table (`RichEffects`): a `switch` for each kind
  plus each effect's parameter names, types and defaults. The id is the FNV-1a hash `markup.xs` already uses (`nameHash`).
  - **The engine's effects** are in `engine.rich.dispatch`, all of them, the same in every game.
  - **A game's own** are in a module of the game's (`RichOwnEffects`), so adding one compiles no engine program. Its first step in `Frame`
    describes them to the engine (`engine/rich/own.xs`), and its last poses the letters of the texts that wear one, which the engine then draws from
    that pose. If one is an `Ink` or an `Under`, texts that wear it take a look of the game's (`RichOwnComplex`), as large as the engine's full one.
  - `FunctionItem.Params` is null for a function no system could be, so the parameters are read from the tokens.
- **A tag no one knows names its span**: `[hot]PLAY[/hot]` draws as plain and can be found by name. Today unknown tags do nothing. The names are
  the user's, so a misspelt effect becomes a silent name: list a text's unknown names in INSPECT or a warning when it is a literal.
- **Stay built in** (they change layout or style, not drawing): `b i u s color size sup sub font weight outline shadow glow bg gradient link left
  center right justify indent speed wait reveal lb rb br * cursor spoiler`.
- **Become functions**, in `engine/rich/effects.xs`: wave, shake, tornado, pulse, swing, bounce, spin, rainbow, glitch, shimmer, neon, fire,
  chrome, emboss, inner, hologram, mark, blink, rotate, skew; the reveals pop, drop, fade, type, dissolve, burn, jelly; and from `kinetic.xs` the
  beat's kick, karaoke and extrusion. New: `lift(height)`, for reactions. `RichBeat`, `RichSung` and `RichExtrude` go. `RichTilt` stays: it is a perspective, which no pose is.
- Karaoke shows letters before they are sung, so its text needs one flag that keeps unrevealed letters drawn, and effects get a
  negative `age`.
- A text's effects sit in a third slice like its spans: `{ id, six words }`. A span holds up to four of them by index; a nested tag's span repeats
  its outer tags'. A fifth is a GPU check, not a silent drop.

**Done when:** every tag of `learn/rich_effects` works from a function, `RichWave` to `RichBlink` are gone from `glyphs.xs`, and a test module outside
`engine.rich` adds an effect of its own that a tag calls.

### A4. Pay only for what a text uses

- **Two looks.** Text without `Under` or `Ink` effects, extrusion or a bent path takes a look that reads the glyph, its span's few words and the
  field once. The rest takes the full one. Choose by a tag set when a text is laid (`cmd.Set`, only when it changes).
- A look and a corner function pair up only if the look names every component and tag the corners do (`SpinePairs`); otherwise nothing
  draws, with no error. Read optional components in the body instead.
- **Tighter quads.** Fire's quad is 55% of an em taller for every letter, and the pixel count is what A1 can't help. Size each `Under` quad by its own
  effect's `grow`.
- **`RichLook` discards by `DrawRect.cut` per pixel.** Keep that: a corner function's quads aren't cut for it.

**Done when:** `text_rich` is no dearer than after A1 and `text_fx` is under 25G.

## 5. Phase B: Pose

```c
/// Moves a widget and everything in it when drawn. Layout never sees it.
public component Pose { float2 move; float scale = 1; float turn; float2 skew; float2 pivot = float2(0.5, 0.5); }
```

- **`DrawTurn`**, an engine component of its own (`XSlang/Frames/FrameEngine.cs`): `uint turned; float2 move; float4 axes; float4 outside;`. Only
  programs that name it have it. In `DrawRect` it cost every widget 18%.
  - `SpineVertexSources.QuadVertex` cuts by `cut` first, in the widget's own space, then places the corner by `axes` and `move`. `px.local` is
    interpolated from before the turn, so looks don't change.
  - `outside` is the clip in target space, from what is round the turn. A turned quad can't be cut by its corners, so the pixel stage drops what
    is past it, only for turned rects, and for every look: none clips itself.
  - `QuadShown` tests the turned box, or posed widgets vanish near the edges.
  - `engine/turn.xs` has the helpers: `turnPoint`, `unturnPoint`, `turnBounds`, `isTurned`, `pointOn`.
- **A pose at rest** (scale 1, the rest 0) counts as none, or 1,200 resting buttons cost 9% more.
- **A posed widget may leave its parent's box.** Only what scrolls round it cuts it (`LayoutRow.scrollClip`), or a button that swells under the pointer loses its edges.
- **A popup** of a posed widget opens at the box round it as drawn, unturned.
- **Layout** (`ui2d.xs`, `LayoutTrees`): `LayoutRow.turnedBy` is the row of the innermost posed widget, whose `DrawTurn` is set top-down where `placeChildren` sets `clip`. A posed widget's own
  is its parent's times its pose about its pivot. Its children start a new `clip` in the turned space.
- **Clips under nested poses:** exact for the innermost posed ancestor; above that use the box round the turned clip. Write that down in the
  component's comment.
- **The pointer:** `FindWidgetUnderPointer` takes the pointer back through the widget's affine before testing `rect` and `clip`, and tests `outside` with the
  pointer as it is. A widget scaled to nothing is never under the pointer. Thumb drags, `popupRect` and the fields' caret use
  `Pointer.position` against `Box.rect` too: `grep` for both and convert them through one helper.
- `Box` stays at 64 bytes. Every pixel of every widget reads it.
- **Rich text** applies the same affine last in its corner function. A tilt or path happens before it.
- **Skins need no new mechanism:** `CustomDraw` plus a look is one already, and its component's fields are what reactions drive. Fold `Skinned` into
  `CustomDraw` only if it falls out for free.

**Done when:** a posed panel of buttons, text, a scroll list and an open menu draws, clips, hovers and scrolls correctly while turning; `widgets.json` is within
3%; `learn/widgets` and the IDE look the same.

## 6. Phase C: reactions

New module `engine/react.xs`. Not part of the UI: any entity can react.

### Syntax

```c
scene Menu
{
    ui.Button Play {
        ui.buttonText("PLAY"); ui.Pose; Glass(glow: 0.1);

        when (ui.hovered)  { ui.Pose.scale = 1.08 : spring(0.25); Glass.glow = 1 : ease(0.1); }
        when (Game.locked) { Glass.glow = 0 : ease(0.4); }
        always             { Glass.tilt = pointerFrom(self) * 0.2; }
        on ui.Clicked      { ui.Pose.turn += 6.2832 : spring(0.6); flash Glass.glow = 3 : ease(0.5); cmd.Emit(StartGame()); }
    }
}
```

- The same blocks stand in a `prefab`, which is how a reactive widget is reused.
- **`self`** is the entity. A condition that is only a name is a function given `self`: `when (ui.hovered)` is `when (ui.hovered(self))`. Anything else is an
  ordinary expression. `ui2d` gains `hovered`, `pressed`, `focused` and `selected`.
- **A target** is `Component.field`, or part of one (`.move.y`), of a component the entity has.

| Written | Means |
|---|---|
| `when (c) { f = v : m; }` | While `c`, `f` goes to `v`. After, it goes back to its base |
| `always { f = v; }` | Every frame, as `when (true)` |
| `on E { f = v : m; }` | The base becomes `v`. `E` is an event about this entity (its first field is an `Entity` naming it) or about nobody (it isn't, and every `on E` hears it) |
| `on E { f += v : m; }` | The base moves by `v` |
| `on E { flash f = v : m; }` | `f` jumps to `v`, then goes back to its base |
| any other statement in `on` | Runs as written; `event` is the first of this frame's |

- **The base** is what the field held when the entity was made.
- **Several `when`s on one field:** the last one that holds wins, so order is priority. When none holds, the field returns by the first motion written
  for it. Neither needs memory, so there is nothing to get stuck.
- Without `: motion` a value is simply set.

### Motions

```c
/// One value on its way. As wide as any field: narrower ones leave the rest zero.
public struct Drive { float4 value; float4 speed; float4 target; float dt; };

public void spring(inout Drive d, float seconds, float bounce = 0.2);
public void ease(inout Drive d, float seconds);      // no memory but the value: 95% of the way in `seconds`
```

- A motion is any public function that starts `inout react.Drive`. It works from the value and speed it finds, so interrupting one
  needs nothing.
- **It must be stable for any `dt`:** use the spring's closed form, not a step. The IDE pauses, seeks and drops frames.
- When value and target are within a hair and the speed is small, land exactly on the target.

### State

```c
public struct Lane { float4 base; float4 speed; };                   // the value itself lives in the field
public component Motions4  { uint hash; Lane lanes[4]; }
public component Motions16 { uint hash; Lane lanes[16]; }
public component PrefabMotions4 …; public component PrefabMotions16 …;
```

- One lane a driven field. The lowering counts them and picks the size; over 16 is an error with a line.
- A prefab's lanes are in a component of their own, so a scene can add reactions to an entity whose prefab has some. A scene driving a field its
  prefab drives is an error naming both lines, and so is a reactive prefab based on another. Both can be lifted later.
- `hash` is that of the driven fields: 0, or another, until a run has taken the bases.
- `react.wide(x)` and `react.narrow(inout x, float4)` are overloads for `float` to `float4`. The lowering then never has to know a field's type.
  For `uint`, `int` and `bool` they carry the bits, and a motion on one is an error.

### Lowering

A pass over all files where `SceneBlocks.Lowered` runs now, in a new file (`SceneBlocks.cs` is 208 lines, the cap is 400). Per scene with reactions:

- **One system for all its `when`s and `always`es**, `void _react_Menu(Entity self, in _sceneNode_Menu n)`, a `switch` on `n.number`. It returns when `n.shape` isn't
  this source's, as numbers may have moved. No tag an entity, and no system an entity: each would cost a dispatch and compile time.
- **One system an event type**, `void _on_Menu_Clicked(Entity self, in _sceneNode_Menu n, ui.Clicked[] events)`. An event whose first field is an `Entity` is heard by that
  entity; any other by all. That is what `T[]` means in every system.
- **For a prefab** the prefab's own name is the filter: it already matches all it makes.
- **`public void React()`** in the module: the event systems, then the `when`s. Emitters before readers: order the event systems by what they emit;
  the existing stream check reports a loop. The program calls it between `ui.HandleInput()` and `ui.Layout()`. A module that forgets gets the existing
  "nothing reaches it" error: make its words say `React()`.
- All of this was tried by hand as a small world before writing this: the shape compiles, runs and gets its events.
- **Lines stay on their numbers** (see `Writer.Down`), so errors point at the reaction. A prefab's blocks are blanked where they stood.
- Named arguments work in spawns and prefabs only, so `spring(seconds: 0.2)` must be put in order by the lowering, or refused with a clear error.
- `SceneBlockItem.Shape` mustn't change with reactions: editing one shouldn't make live entities strangers. Lane numbers are then matched by
  field, not place, or a reload that adds a reaction hands a lane to the wrong field: `hash` changes with the set of driven fields, and the bases are taken again.
- `SceneSource` must go on finding members in a node that has reaction blocks. Test it; INSPECT depends on it.
- Editor features read XSlang too: completions, rename, the formatter and `SlangLint`. `grep` for who handles `SceneBlockItem` and `PrefabItem`.

**Measured:** 1,200 buttons at rest, each with a `when` on two fields and an `on`: 15M cycles a frame of 11.2G, under 0.3% with everything a pose adds.

**Done when:** tests cover each row of the table, interruption, priority, return to base, a reload that adds a reaction, a scene used twice and the errors above;
a resting world of 1,000 reactive widgets is measured and its cost written here.

## 7. Phase D: words, and letters that react

`ui/words.xs`, using `ui.ui2d` and `engine.rich`:

```c
ui.Button Play {
    words.Words { words.markup("[hot]PLAY[/hot] now");
        when (ui.hovered(parentOf(self))) { each letter in hot: lift(6) : spring(0.2), stagger(0.03); }
        on Launched { flash each letter: burn : ease(0.4), stagger(0.02); }
    }
}
```

- **`Words`** is a widget prefab: `Box`, the thin rich components, `DrawRect`, `DrawOrder`, `DynamicMesh`. It isn't a `Control`, so clicks reach the
  button behind it. In a widget without a `Stack` it fills its parent, as any child does.
- **Size:** `words.Layout()` runs before `ui.Layout()` and writes the laid size to `Box.minSize`. One line by default. `wrap` is a width in pixels, or the
  widget's own from the last frame, whose height is then a frame late.
- **`ui.Content { float2 size; }`** is how it says so: layout reads it as it does a plain text's size, so words that get shorter take less room.
- **Its parent's click** isn't about the words: `on ui.Clicked` in a button sends an event about nobody, and the words have an `on` for that.
- **Alignment** in the box happens in the corner function, so a widget that grows doesn't lay its text again. Then the width leaves the layout key for
  text that doesn't wrap.
- **Colour** outside tags is the widget's `Style.textColour`, from the theme.
- **Links:** `PointerState` gains the top widget under the pointer, which it already finds. Words is hovered only when it is that widget, so popups and
  clips are respected; `rich.Update` keeps its raw pointer only for rich text outside a UI. `LinkClicked` stays.
- **Clip, `Pose` and `Hidden`** come from the widget. Hidden words cost nothing.

**Letter reactions** (`engine/rich/letters.xs`). `each letter [in name]: effect(args) : motion, stagger(seconds)` drives the effect's `amount`.

- The state is **one drive for the whole text, with a history**: the last 1.28 s of its value, 128 halves at 1/100 s. Letter i reads it
  `i * stagger` seconds back, `i` counting from the first letter of its span. Interruption then ripples along by itself, nothing is stored a letter, and laying the text again loses nothing.
- `component Letters { LetterDrive drives[2]; }`, each with its span's name, effect, arguments, stagger, value, speed and history: about 0.6 KB,
  only on words that have such a reaction.
- A stagger that needs more than the history (`stagger * letters > 1.28`) uses the oldest sample. Say so in the comment.
- `RichSpan.drives` is a bit a drive, set when the text is laid by the names of the tags it is inside, outer ones too. The names go in the layout key.
- An effect must do nothing at an `amount` of 0 and all of it at 1, by `amount` alone and not by the letter's age. At 0 it isn't run.
- A history follows `time`, so a paused or rewound world shows the right moment. It is in snapshots, being a component.

**Done when:** a hovered button's letters ripple and reverse mid-way without a jump; a link in words works under a scroll clip and not through a popup;
`text_plain` and `widgets.json` haven't moved.

## 8. Phase E: the proof

`Assets/Shaders/Spine/learn/reactive.xs`: one menu that would be hard anywhere else. No system in it animates anything.

It must have: skins that aren't rectangles, a posed panel with widgets posed inside it, words that react by letter, something driven by a live value (the
music's beat), a chain (a click emits, another widget reacts to that and emits again), and one motion, one effect and one skin written in the file itself.

**Show it to the user before calling it done.** If the source isn't pleasant to read, the syntax is wrong: say which line and propose a change.

## 9. Order and state

| Phase | Needs | State |
|---|---|---|
| A1 Baked fields | – | Done (`text_rich` 4.18G, `text_fx` 29.77G, `text_plain` 9.70G) |
| A2 Spans | A1 | Done (`RichGlyph` 36B, `RichSpan` 64B, `RichQuad` 4B; `Markup` 132B / `LongMarkup` 2,052B; `text_rich` 5.50G before A4 two-look split) |
| A3 Effects as functions | A2 | Done (`RichEffects.cs` table gen, `engine/rich/effects.xs`, `dispatch.xs`, `sample.xs`; `RichBeat`/`RichSung`/`RichExtrude` removed) |
| A4 Two looks, tight quads | A3 | Done (`RichPlain`/`RichComplex` split; `text_rich` **4.33G**). `text_fx` is **40.7G**, over its 25G: 15.25G was with the flames cut off at the letters' boxes, and nearly all of it is the pixels they cover. An effect says how far it draws past its letter with `grow` |
| B Pose | – | Done (`Pose`, `DrawTurn`, `engine/turn.xs`, `ui.pointerFor`, `PointerState.top`; `widgets.json` 11.22G, 11.15G before) |
| C Reactions | – | Done (`engine/react.xs`; `ReactionBlocks`, `ReactionLanes`, `ReactionWriter`, `ReactionChecks`, `LoweredLines`; `ReactionTests`, `ReactionGpuTests`) |
| D Words and letters | A3, B, C | Done (`ui/words.xs`, `ui.Content`, `engine/rich/letters.xs`) |
| E The proof | D | Built (`learn/reactive.xs`), to be seen by the user. Its beat is a sine of `time`, not music yet |

- **Stop and show the user:** after A1 (shots and numbers), after C (a scene's source and it moving), and at E.
- One commit or more a phase, each leaving every screen working. Commit only as the user asks.
- A phase that misses its number stops there with the breakdown from `results.json`, rather than going on.

## 10. Working rules that bite here

- `agents.md` in full. Most relevant: 400 lines a C# file, enforced; only filtered tests of the area; **no tests on shipped shaders**, so test the compiler
  and runtime with small inline programs (`Slang/Tests/FrameProbe.cs` runs one on the GPU); scratch in `~/.cache/xanadu/scratch/<task>/`, deleted after.
- **Bench:** `dotnet run --project Tools/Bench -- Tools/Bench/Spine/text_rich.json --out=<scratch>`; `results.json` has every pass. Look at `last.png` too: a world that
  draws nothing is very fast. Close other GPU programs, and run one bench at a time.
- **Shots:** `./run.sh game --stack=learn.rich --shot=<png>`. Compare before and after, side by side.
- **Trying a change to a library module without touching it:** give the bench spec a `roots` folder in scratch, before `Assets/Shaders/Spine`, holding a copy at
  the same path. The stand-in in §2 was measured so.
- **Language traps already met:** a system that nothing reaches is an error; a component read plain is a copy, so write through `ref` or `at<T>(e)->`; two
  bare numbers divide as integers; a look may not write or command.
- When what you find disagrees with this plan, believe the code, fix the plan in the same commit, and say so.
