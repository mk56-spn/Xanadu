# XSlang grammar: the doc shaders' cut

> Phase 0.3 of `Docs/xslang/migration.md`, scoped by its §0: only what `Assets/DocShaders` (batches A–E) needs.
> Each construct has its lowering next to it (README §1, principle 6): what the runner's plan receives (D1). Rows
> marked **(user)** are proposals waiting for a yes; the rest follows from decisions already taken (D1, D3, `list`,
> `query`). The prototype's spellings (`image screen : float4`, `each Key k`, `resource Frame frame`) are replaced
> by this page where they differ; the prototype goes in phase 2.

---

## 1. A program

A stack is the `.xs` files in its folder (D3). Each file is a sequence of items:

```ebnf
program     = { item } ;
item        = import | declaration | system | use | slang-item ;
import      = "import" path ";" ;                       (* as Slang: library modules stay .slang *)
slang-item  = (* any Slang struct, function, const, extension, interface: passed through whole *) ;
```

Function bodies are Slang. The compiler tokenises them, rewrites only its own statements (§5) and passes the rest to
Slang with `#line`s back to the `.xs` file. `static const` may be written `const`; both mean the same.

## 2. Declarations: what exists

**Keywords are the ECS; everything else is an attribute (user, 2026-12-05).** XSlang's keywords say what the ECS
spine is: components, tags, queries, systems and their order, and the structural statements (§5). How a thing is
kept, sized or drawn (`[Cached]`, `[Shared]`, `[Scale(s)]`, `[History(x)]`, `[OrderDepth]`, `[Opaque]`, `[Default(v)]`,
`[Options]`, …) is the library's and stays an attribute in brackets before the declaration or system, as in Slang.

```ebnf
declaration = list | image | resource | inbox | outbox | block | component | tag | query | uniform | texture | fixture ;

list        = { attribute } "list" type name ( "[" [ expr ] "]" | (* [History(x)]: *) ) ";" ;   (* [Kept] [Shared] [Host] [Cached] [History(x)], one *)
image       = { attribute } "image" type name [ "[" expr "," expr "]" ] ";" ;
              (* [Cached] [Kept] [Shared] [History(x)], one; [View]; [Precise], [Compact] or [Depth]; [Scale(s)]; [Clear(v)] *)
resource    = { attribute } "resource" type name ";" ;                       (* [Shared] *)
inbox       = "inbox" type name [ "[" expr "]" ] ";" ;
outbox      = "outbox" type name [ "[" [ expr ] "]" ] ";" ;
fixture     = "fixture" name "{" { name "=" expr ";" | name "[" expr "]" ";" | system } "}" ;
component   = "component" name "{" { field | method } "}" ;
tag         = "tag" name ";" ;
block       = { attribute } "block" type name [ "[" expr { "," expr } "]" ] ";" ;   (* [Cached] or [Shared] *)
query       = "query" name "=" "entity" "with" name { "," name } "max" expr ";" ;
uniform     = { attribute } "uniform" type name ";" ;                        (* [Default(v)], [Options], [Fit], … *)
texture     = { attribute } "texture" name ";" ;                             (* [Layers] *)
attribute   = "[" name [ "(" text ")" ] "]" ;
```

| XSlang | Old attribute DSL (deleted) | Lowering |
|---|---|---|
| `list scene.Part parts[PARTS];` | `[Size(PARTS)] List<scene.Part> parts;` | a buffer of `PARTS` rows, kept across frames (lists always are today) |
| `image float4 shown;` | `Image<float4> shown;` | an image the item's size, alive for the frame (`ImageLife.Frame`) |
| `[Cached] image float4 far;` | `[Cached] Image<float4> far;` | `ImageLife.Cached`: its writers run once, and again when a value they read changes |
| `[History(shown)] image float4 before;` | `[History(shown)] Image<float4> before;` | the history image of `shown`: what it held last frame |
| `[History(placed)] list Placement3 before;` | `[History(placed)] List<Placement3> before;` | the other half of `placed`, what it held last frame, its size (no brackets); the two swap each frame. Its source is the stack's own, sized list. **Built (2026-12-05)** |
| `resource Marble marble;` | `Stored<Marble> marble;` | a one-row buffer, kept |
| `[Shared] list float4 spots[8];`, `[Shared] resource uint hits;` | `[Shared] [Size(8)] List<float4> spots;` | the frame's: one for every stack that declares it, kept; the runner runs its writers' systems before its readers' |
| `[Shared] image float heat;` | `[Shared] Image<float> heat;` | the frame's, the screen's size, cleared each frame; read at `i.pixel`, and a pixel system over it writes the screen's pixel under the box's |
| `[Scale(0.5)] image float4 bloom;`, `image float4 held[W, H];` | `[Scale(0.5)] Image<float4> bloom;`, `[Size(W, H)] Image<float4> held;` | the box's size scaled (rounded up), or a fixed size; a pixel system over one covers that image, not the box |
| `[Scale(0.5)] [Compact] image float4 mip;`, `[Precise] image float depth;` | `[Compact]`, `[Precise]` | the texel's format: precise is 32-bit float, compact smaller (8 or 16 bits a channel, by type); one or the other, and a view is compact already |
| `[Cached] [Clear(130)] image float far;` | `[Cached] [Clear(130)] Image<float> far;` | what each texel starts as, every channel (0 without it) |
| `[Depth] image float near;` | `[Depth] Image<float> near;` + `walls(colour, depth: near)` in `graph()` | a hardware depth (`d32f`), starting at 1 (or `[Clear(v)]`), the stack's own (not `[Shared]` or `[View]`). A draw into images of the stack that names it is drawn against it: one without a blend says `out` it (tests and keeps what it covers), a blended one `in` it (tests only), so the writers draw before the readers. A draw naming none tests against a depth of the runner's, kept only while the next draw merges into the same images. **Built (2026-12-06)** |
| `image float4 mirrored view;` | `[View] Image<float4> mirrored;` | the canvas drawn again before the stack runs, from the subtree the material names |
| `inbox Shown looks[LOOKS];` | `[Host] [Size(LOOKS)] List<Shown> looks;` | rows the CPU hands in each frame; without `[n]` the host sizes it. Systems read it; one whose header says `out` it is refused |
| `[Words("Play", 20, bold)] inbox Glyph label;`, `[Typeset(status, 28)] inbox Glyph shown;`, `[Screen(960, 540)] inbox Screen table;` | `[Words(…)] List<Glyph> label;`, … | an inbox the host fills by what the library attribute says (glyphs shaped from the strings, or from what an outbox holds; a design space on the item), sized by the host. **Built (2026-12-05)** |
| `outbox uint seen[4];` | `[Reported] [Size(4)] List<uint> seen;` | rows the GPU writes and the host reads back each frame, a few frames late. The IDE's VALUE and COST maps keep their ranges in one (`xanaduRanges`) |
| `list RigJoint joints[];` | `List<RigJoint> joints;` | rows the systems write, as many as the host says each frame (the stack's own: not `[Shared]`, `[Host]` or `[Cached]`). Follows `outbox T name[]`; **built-but-open (2026-12-05)** |
| `[Host] list Placing instances[];` | `[Host] List<Placing> instances;` | rows the host sizes and writes, and the systems write too (the canvas's `resolve`). **Built (2026-12-05)** |
| `texture notes;`, `[Layers] texture glyphPages;` | `[[vk::binding(3, 2)]] Sampler2D notes;` | a picture the host binds (a material's texture, or a hosted stack's own), in set 2 from 3 up in the order declared; `[Layers]` a stack of them, sampled at `float3(uv, layer)`. **Decided (user, 2026-12-05)** |
| `outbox uint covered[];` | `[Reported] List<uint> covered;` | rows the GPU writes, as many as the host says each frame. **Decided (user, 2026-12-05)** |
| `[Shared] outbox float4 clips[32 * 49];` | `[Shared] [Reported] [Size(…)] List<float4> clips;` | the frame's outbox: one for every stack that declares it, read back by the host. Its size is written. **Built (2026-12-05)** |
| `outbox Game game;` | `[Reported] Stored<Game> game;` | one row, kept, read and written by its plain name like a resource, and read back by the host |
| `[Cached] block Meshes pool[PAGES];`, `block Gathered<Entity> living[CAP];` | `[Cached] [Size(PAGES)] Meshes pool;` | storage a library makes: its type gives its lists and methods (`pool.grid`, `pool.pulled`), the declaration its sizes (the type's own, in order) and life. **Decided (user, 2026-12-05)** |
| `[Host] list Particle particles[CAP];`, `[Cached] list float4 points[N];` | `[Host] [Size(CAP)] List<Particle> particles;`, `[Cached] …` | a list the host writes rows into too, as the systems do (an inbox stays the GPU's to read only); a list written once and again only when what its writers read changes. **host decided (user, 2026-12-05)** |
| `[OrderDepth] system …`, `[Opaque] [OrderDepth] system …` (a draw) | the same | early depth: each corner's depth is its z in the slice, kept exactly; an opaque draw merges into frame with no blend, writes the depth, overwrites and never discards, so what it covers is skipped |
| `component Spark { … }` | `[Component] struct Spark { … }` | a `xanadu.world` kind (D4); methods are allowed, as in any Slang struct |
| `tag Dead;` | `[Tag] struct Dead {};` | a world tag bit (no doc shader needs one yet) |
| `query living = entity with Spark max COUNT;` | `[Size(COUNT)] Query<Spark> living;` | the world's query list, refreshed at the end of `Sim` |
| `[Default(3, 4)] uniform float2 size;` | the same | a value the material sets, starting there (Slang's reflected `[Default]`); other attributes (`[Options]`, `[Fit]`, `[Colour]`) sit beside it. Passed to Slang as written |

**Fixtures (decided, user, 2026-12-05).** A hosted stack's stand-in for its host, run only in the shader IDE:

```
fixture forty
{
    markCount = 40;              // a uniform's starting value
    marks[40];                   // the size of a list the host fills or sizes
    system layMarks each i < 40 { … }
}
```

Asked (the IDE's FIXTURE button), its systems are ordinary ones, its values the uniforms' `[Default]`, each inbox or
`[Host] list` it sizes a `[Cached]` list that size, each `outbox T name[]` it sizes that size, and any other
`[Host] list` a cached one. Unasked, the block is gone: the game never compiles it (`Slang/XsFixtures.cs`). A draw's
copies and screen are said the same way (decided, user, 2026-12-05): `ordered.copies = 9;` turns `each k given by host`
into `each k < 9`, and `ordered.screen = float2(640, 360);` places the draw's corners in a screen that size, fitted onto
the item the IDE previews on, its fragment seeing its pixel in that screen.

**Reserved names.** Names starting `xanadu` are the compiler's own: what its tools add to a stack (the IDE's
`print`/`check` ring, the VALUE and COST maps' ranges) are outboxes and `once` systems named so. A body may use a
reserved declaration without ordering on it, and reserved systems run first in the frame (`XSlang/Checks.cs`).

Inside bodies, `list`, `image` and `resource` names are used as they are today: `parts[k]`, `filtered(far, …)`,
`marble.at`. A `resource` reads as its row, not as a handle.


## 3. Systems: what runs

```ebnf
system      = { attribute } "system" name [ "of" name ] [ "after" name { "," name } ]
              [ "once" | domain ] { access } body ;
domain      = "each" ( entity-dom | row-dom | index-dom | pixel-dom ) ;
entity-dom  = "entity" name [ columns ] { filter } [ "from" name ] ;
row-dom     = "row" name columns "in" name ;
index-dom   = name ( "<" expr [ "max" expr ] [ "in" "groups" "of" expr ] | "in" expr "groups" "of" expr | "given" "by" "host" ) ;
pixel-dom   = "pixel" name "in" name ;
columns     = "(" column { "," column } ")" ;
column      = [ "in" | "out" | "inout" ] type name ;
filter      = ( "with" | "without" ) name { "," name } ;
access      = ( "in" | "out" ) name { "," name } ;   (* only what the code can't show: a draw's [Depth] image *)
```

| XSlang | Old attribute DSL (deleted) | Lowering |
|---|---|---|
| `system move once { … }` | `[Pass(1, over: 1)] void move(uint i)` | a compute node, one thread |
| `system bear of Sim each i < births.due max COUNT { … }` | `[System(Sim, over: COUNT)] void bear(uint i)` + `if (i >= births.due) return;` | for now `COUNT` threads with that early-out written by the compiler; an indirect dispatch later (README §5, `index`), with no change to the source |
| `system sizeLevels each t < 512 in groups of 512 { … }`, `system think each g < ROOTS in groups of 1 { … }` | `[Pass(512, groups: 1)]`, `[Pass(1, groups: ROOTS)]` | the workgroup: k threads (a whole number the compiler knows, 1 to 1024; 64 when left out) sharing `groupshared` memory and barriers, written as plain Slang. **Built-but-open (2026-12-05)** |
| `system expand each i in chunkCount groups of 64 …` | `[Pass(groups: chunkCount)]` | `chunkCount` groups of 64 threads, every thread run; a list's first row when the GPU counts them (an indirect dispatch: the count copied into the dispatch's arguments). `i` is the thread's number. **Decided (user, 2026-12-05)** |
| `system ordered each k given by host { … raster … }` | `[Draw(shade: …)]` with no `copies:` | a draw's copies as the host says each time it draws (the canvas's jobs); `k` is the copy. Draws only. **Decided (user, 2026-12-05)** |
| `system fitLarge repeat up < rowLevels when (fitLevelsMask & (1u << up)) != 0 each …` | `if` inside a `for` in `graph()` | on a repeated system, `when` is asked each round and may read the round. **Decided (user, 2026-12-05)** |
| `system smooth after grow repeat r < passes each i < BARS { … }` | `for (uint k = 0; k < passes; k++) smooth(k);` in `graph()` | the system run n times in a row, each after the last, the body seeing its round `r` (a pass parameter); systems over numbers only. Systems that repeat over the same round (name and count) and run one after another are one loop, in their order. **Decided (user, 2026-12-05)** |
| `system rings when coarse == 0 each pixel px in shown { … }`, `present(glow) when coarse != 0;` | `if (coarse != 0) … else …` in `graph()` | the step runs only when the value (uniforms and constants, read on the CPU) isn't 0. **Decided (user, 2026-12-05)** |
| `block Commands next[1];`, `system cool launched by next each i < BARS in groups of 32 …` | `next.run(cool, warm);` in `graph()` | the GPU picks: a system fills the block (`next.set(k, pass, groups)`, `next.use(n)`), and the systems it launches, numbered as written (0 the first), run as one picked step after it, each over the groups its command gives. They take no `repeat` or `when`, and never wait on each other. **Decided (user, 2026-12-05)**; picked draws not built |
| `field.spread(fade, spread) [when v];` at the top level | `field.spread(fade, spread);` in `graph()` | a block's library pass, lent the block and the numbers written; ordered like a system that writes the block (named `field_spread` for an `after`). **Decided (user, 2026-12-05)** |
| `motif.rebuild(make);`, `tiles.lay(place);` | `motif.rebuild(make);` in `graph()` | a block's library schedule (`[Schedule]`) lent a system of the stack for its pass parameter: the system runs inside the schedule, where the schedule calls it, and not on its own; what it reads and writes is the run's, for the order. A system is lent to one run. **Built-but-open (2026-12-05)** |
| `system plan of Sim once { … }` | `[System(Sim, 1, over: 1)] void plan(uint i)` | a world system, one thread |
| `system move of Sim each entity e (inout Spark s) { … }` | `[System(Sim)] void move(Entity e, inout Spark s)` | a world system over the rows with a `Spark`, as `BuildWorld` makes it |
| `system move each row k (inout Dot d) in dots { … }` | `[Each] void move(inout Dot d, uint place)` | a compute node over the list's rows |
| `system light each pixel px in shown { … }` | `[Pixels] void light(ItemInput i, Canvas canvas)` | a pixels node over `shown` |

**The pixel row.** `px.at` is the texel (`uint2`, today's `group.pixel`) and `px.value` is that texel of the image
the system runs over, to read or write (`shown[group.pixel] = c` becomes `px.value = c`). That is all the compiler
knows. Xanadu's stage library adds the rest as a Slang `extension` on the row, so the core stays generic (principle
7): `px.canvas` (the item's `Canvas` at this pixel, today's `canvas` parameter), and `px.centred` and `px.size` as
short forms of its fields, `px.uv` (0..1 across the item's box), and `px.screenPixel` and `px.screenUv` (where the pixel lands on the target, in pixels
and 0..1: what `sampleScreen` takes). Today's `ItemInput i` parameter goes: a body never names `i`.

**Order comes from data (principle 4).** The domain's own image or list is a write, and the images a draw merges into.
The rest a system reads and writes comes from its compiled code: the stack is compiled once in the order its `after`s
give, each pass's SPIR-V says which lists, resources, blocks and images it reads and writes (through the stack's
functions and the library's alike), and when ordering by that changes the order, it is lowered and compiled again,
its passes found in the cache (`Slang/XsAccess.cs`; decided, user, 2026-12-06). What a dispatch reads before the code
runs (the names in an `each i < …` count, the list `launch row t in tiles` runs over) is read off the header. A header
says `in x` or `out x` only for what the code can't show: a draw's `[Depth]` image (§2). From these the compiler orders
the systems: a writer before every reader, and `present` (§4) after the writers of what it shows. Two writers of one thing with nothing ordering them
is an error; `after` orders them by hand, directly or through the systems between (`paint after gather`, `gather
after clear` puts `paint` after `clear` too). `after` also orders two systems that share nothing, and puts a reader
before a writer: `choose after count`, where `count` reads `game` and `choose` writes it, has `count` read the `game`
the frame had before `choose` (what `play` left, or last frame's). `graph()` goes. A draw merged into the frame runs after the presents: it
lands on what `present` shows. The world's groups run first in the frame: a system of the stack's own
runs after them, whatever they write.

**Groups.** A system without `in` runs in the item's own group, which runs each frame before the item draws.
`Sim` and the other world groups are declared by `xanadu.world`, not by the compiler. **(user)**: the doc shaders
name no group of their own, so no `group` declaration is in this cut; it comes with phase 6.

## 4. Draws: what reaches the item

### The shade sugar (batch A; unchanged)

```slang
float4 shade(ItemInput i) { … }
```

A file whose only entry is `shade` stays as it is, `.xs` or not: it is the stage contract's short form, the
fragment function of the item's own draw (construct map). Lowering: the canvas item's fragment stage, as now.
Batch A's 36 steps change by their extension only, plus whatever the prose says.

### Showing an image (batch B, C)

```ebnf
use         = name "(" [ expr { "," expr } ] ")" ";" ;    (* at top level: a library system, given its arguments *)
```

`present(shown);` at the top level, where today it is the last line of `graph()`. A top-level call is a **use**: it
names a system the library declares with parameters (`system present(image float4 picture) …` in `xanadu.stage`)
and gives it its arguments. The compiler knows uses, not `present`. Lowering: the draw `PresentDraws` generates
today. **(user)**: a use is the one construct here that is new to the README; the alternative is a `present shown;`
statement the compiler knows, which is shorter and less honest about whose it is.

### A draw with copies (batch D) **(user: settle with README §4 before batch D)**

```ebnf
draw-body   = { slang-item } raster { fragment } ;
raster      = "raster" ( expr "corners" "of" name "as" ( "list" | "strip" ) | "grid" "(" number "," number ")" "of" name ) ;
fragment    = "each" "fragment" type name "{" { statement } "}" ;
merge       = "merge" expr "into" name [ "with" "blend" name ] ";" ;   (* a statement, in a fragment block only *)
(* into frame, once; or into images of the stack, once each (the system writes them), all with one blend *)
```

A system whose body holds a `raster` is a draw. Its domain gives the copies: `each i < COUNT` (crowd),
`each row k (in Dot d) in dots` (memory), `each entity e (in Spark s) from living` (life onwards). Particles step 6:

```slang
system speck each entity e (in Spark s) from living
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);     // the item's quad, today's ItemVertex v argument
        …                                  // speck's body as it is
        return v;
    }
    raster 4 corners of corner as strip
    each fragment ItemInput i
    {
        merge look(i) into frame with blend add;
    }
}
```

Lowering: a draw node, instanced over the domain (`copies:`), with `corner` as its vertex entry and the fragment
block as its fragment entry, blend from `merge`. `frame` is the item's target, as in today's `speck(frame)`.
`world.get<Spark>(living[copy])` goes: the column is in the header.

A draw can merge into images instead of the frame: `merge colour into albedo; merge m into mask;` in one fragment
fills each (`[Draw]` returning a struct, a field an image, today), and the system writes `albedo` and `mask` by merging into them. A draw
with no copies is `once`.

`raster grid(c, r) of corner` cuts the item's quad into `c` x `r` cells (`[Draw(c, r)]` today): `corner(k)` is
handed corner `k` of the `(c + 1)` x `(r + 1)` grid, numbered row by row from the top left, and places it as the
quad's corner does.

### Mesh draws (batch E) (built as proposed, open: §7.5)

```ebnf
mesh-header = [ "launch" ( "grid" "(" expr "," expr ")" "cell" name [ "count" expr ] | "row" name "in" name ) ]
              "each" "meshlet" name "(" ( expr "corners" "," expr ( "triangles" | "triangle" ) | type ) ")" ;
mesh-body   = { statement } "raster" name { fragment } ;
```

```slang
system star launch grid(8, 6) cell c count starsIn(c) each meshlet m (mesh.Star<6>)
{
    float reach = (m.nth == 0 ? 0.3 : 0.16) * c.shorter;     // each thread's work on its corner and triangle
    m = m.shaped(mesh.Star<6>(reach, 0.45).moved(c.middle));
    raster m                                                  // the meshlet goes to the rasterizer
    each fragment ItemInput f
    {
        merge f.colour into frame;
    }
}
```

`launch row t in tiles` launches a copy for each row of a list or block instead, `t` the copy's row (`tiles[copy]`);
a block that counts its rows on the GPU (`Tiles`) gives an indirect count (the old `copies: tiles`; **built-but-open,
2026-12-05**). `launch` names the launcher (README §1's fourth circuit): a copy for each cell of a grid over the item, `c` the cell
(`Cell`: its number, place, middle and size). `count f(c)` asks, for each cell, how many meshlets to launch, 0
dropping it: a task stage; `m.nth` says which of them this one is. `meshlet` is the workgroup: a thread a corner and
a triangle (`m.thread`, `m.corner`, `m.triangle`), as many as `(n corners, t triangles)` says, or a shape type's
`CORNERS` and `TRIANGLES`. `raster m` hands the meshlet to the rasterizer; after it comes the fragment block, as in a
draw, merging into frame or into images of the stack (`merge c into shown; merge v into motion;`, one each).

Lowering (`Slang/XsMeshDraws.cs`): the statements before `raster m` are the body of `MeshPart star(MeshPart m)`
(the mesh stage's function, `Cell c` set from `copy` first), `raster m` is its `return m;`, the fragment block the
draw's fragment function, and `count` a task function `uint star_count()`. The plan gets a mesh draw node with the
sizes, the task and `w * h` copies.

## 5. Statements the compiler owns

```ebnf
spawn       = "spawn" { name } ;                   (* an expression: Entity e = spawn; or spawn Fountain *)
add         = "add" expr "to" expr ";" ;
remove      = "remove" name "from" expr ";" ;
despawn     = "despawn" expr ";" ;
none-test   = expr "is" "none" ;
merge       = (* §4 *) ;
```

| XSlang | Old attribute DSL (deleted) | Lowering |
|---|---|---|
| `Entity e = spawn;` | `Entity e = world.spawn();` | an append to the world's command list, live at the group's end |
| `add s to e;` | `world.set(e, s);` | an append: the component written at the group's end |
| `despawn e;` | `world.despawn(e);` | an append |
| `e is none` | `e.isNone` | the handle test |

Everything else in a body (`time`, `dt`, `text("…")`, `keyboard.held(…)`, `player.position`, `clock`, `beats`,
`e.random(n)`) is the library's, unchanged (construct map: text literals and host values kept).

## 6. What each batch needs

| Batch | Constructs |
|---|---|
| A | §1, the shade sugar |
| B | `image` (`[Cached]`, `[History]`), `system … each pixel …`, the pixel row, `present` as a use |
| C | `list`, `resource`, `once` |
| D | `component`, `query`, `of Sim`, `each i < … max …`, `each entity`, `each row`, §5, the draw (§4) |
| E | the mesh draw (§4) |

## 7. Open, in the order the batches need them

The user's word (2026-12-05): build these as proposed, and change them later if they read wrong. Each is
**built-but-open** until settled.

1. ~~**`previous`** for history images~~: gone, `[History(x)]` (attributes stay attributes, 2026-12-05).
2. **Uses** (`present(shown);`) versus a known `present` statement (B).
3. **The item's group**: unnamed, implicit (B).
4. **The draw** (D): `raster … of`, `each fragment`, `merge … into frame`, the item's quad as `item.corner(k)`.
5. **The mesh draw** (E): `launch grid(…) cell c count f(c)`, `each meshlet m (…)`, `raster m`, `m.nth`. Not
   built: launching over a list (`each: list` in the old path). A meshlet's own counts each frame are built as
   proposed: `each meshlet m (128 corners, 128 triangles) counts pool.counts()`, a `uint2` worked out per copy (at most
   the sizes), the old `counts:`.
