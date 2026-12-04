// UI WALL: a stress test of the UI's own layout on the GPU. Up to a million UI rows in one tree: towers of rows,
// columns and grids nested every which way, some deep and thin (up to 30 levels), some wide and bushy, every one grown
// on the GPU from its own seed in the canvas's own row format and laid out every frame by the
// canvas's large path (ui.layout: prepRows, layOutRows), then drawn as a long wall on a floor you walk along (WASD,
// Shift runs; click the view to take the mouse and look, Escape lets go; right-drag looks too).
//
// tree.slang    makes the tree: towers, every row's components, each parent's children in `childOrder`, the parents
//               level by level in `levelParents`
// layout.slang  runs ui.layout over it
// hit.slang     tests every row against the pointer, as the canvas does
// touch.slang   the controls answer it: sliders drag, toggles flip, buttons count, swatches step
// walk.slang    you
// plaza.slang   where each tower stands in the world
// materials.slang  the rows in 3D: a draw a material, each its own blend
// look.slang    the floor and sky, the readout; graph()
//
// Open it with: ./run.sh shaders --open=Lab/ui_wall
import xanadu;
import ui.input;
import ui.screen;
import ui.rect;
import ui.layout;
import ui.placing;

static const uint MostNodes = 1 << 20;
static const uint MostTowers = 32768;
// The root, then up to 488 containers deep, then their contents: as deep as the level way can go, a fit and an
// arrange pass a level inside the 1,024 passes a frame allows (StackBuild.MaxCalls).
static const uint Levels = 490;
static const uint ParentLevels = Levels - 1;   // the levels that hold parents: the leaves' never does
static const uint MostTowerRows = 400;        // a bushy tower's budget at most
static const uint DeepestLevel = ParentLevels - 1;   // the deepest a container can sit in its tower

/// How many rows to make, up to 1,048,576.
[Default(1000000)] uniform int items;
/// Every seed makes other towers.
[Default(1)] uniform int seed;

// What a row shows: the root, a container stacking across (a row) or down (a column) or a grid, or a leaf.
static const uint Root = 0, RowBox = 1, ColumnBox = 2, GridBox = 3;
static const uint Caption = 4, Button = 5, Swatch = 6, Meter = 7, Toggle = 8;

// The materials rows are drawn in (materials.slang), each a draw of its own: the boxes, then a material a kind of leaf.
static const uint Boxes = 0, Captions = 1, Buttons = 2, Swatches = 3, Meters = 4, Toggles = 5, Looks = 6;

/// The material a kind of row is drawn in.
uint lookOf(uint kind) => kind <= GridBox ? Boxes : kind - 3;
static const float TowerGap = 18;
static const float CaptionHeight = 14;

/// What the look needs of a row: what it shows, its tower and level, how deep it is.
struct Shows
{
    uint kind;
    uint tower;
    uint level;
    uint depth;
};

// ---- The rows, as the canvas keeps its own (ui.layout's LayoutRows) -------------------------------------------------

[Cached] [Size(MostNodes)] List<Position> positions;
[Cached] [Size(MostNodes)] List<Rectangle> restBoxes;   // each row's size at rest; layout.slang breathes it
[Cached] [Size(MostNodes)] List<Turn> turns;
[Cached] [Size(MostNodes)] List<GroupPose> groupPoses;
[Cached] [Size(MostNodes)] List<TweenPose> tweenPoses;
[Cached] [Size(MostNodes)] List<Opacity> opacities;
[Cached] [Size(MostNodes)] List<Clips> clips;
[Cached] [Size(MostNodes)] List<TakesInput> takesInput;
[Cached] [Size(MostNodes)] List<Hidden> hidden;
[Cached] [Size(MostNodes)] List<Owner> owners;
[Cached] [Size(MostNodes)] List<Container> containers;
[Cached] [Size(MostNodes)] List<Flex> flexes;
[Cached] [Size(MostNodes)] List<Anchor> anchors;
[Cached] [Size(MostNodes)] List<DropdownList> dropdownLists;
[Cached] [Size(MostNodes)] List<Scroll> scrolls;
[Cached] [Size(MostNodes)] List<IgnoresLayout> ignoresLayout;
[Cached] [Size(MostNodes + MostTowers)] List<uint> childOrder;   // the root's children (the towers), then MostTowers + row
[Cached] [Size(MostNodes)] List<LevelParent> levelParents;
[Cached] [Size(Levels + 1)] List<uint> levelStarts;

// ---- What the wall keeps of its own --------------------------------------------------------------------------------

[Cached] [Size(MostNodes)] List<Shows> shows;
[Cached] [Size(MostNodes)] List<LevelParent> parentsMade;   // each parent's entry, by row, before filing
[Cached] [Size(MostTowers)] List<uint> towerRows;   // rows each tower grows to
[Cached] [Size(MostTowers)] List<uint> towerStart;
[Cached] [Size(MostNodes)] List<uint2> kidsOf;     // a container's first child's place in childOrder, and how many
[Cached] [Size(Levels)] List<uint> levelCount;     // parents a level
[Cached] [Size(Levels)] List<uint> levelFill;
[Cached] [Size(4)] List<uint> census;              // rows, towers, parents
[Cached] [Size(Looks)] List<uint> lookCount;       // rows a material
[Cached] [Size(Looks * MostNodes)] List<uint> lookRows;   // each material's rows, MostNodes apart

uint rolled(uint thing, uint salt, uint range) => min(uint(random(uint3(uint(max(seed, 0)) + 1u, thing, salt)) * range), range - 1);


static const float TypedPerSecond = 8;

/// A caption's words, in sans: its tower and level, a timer at `clock` seconds, then a phrase being typed and deleted.
Text captionOf(Shows v, float clock)
{
    Text t = text("T");
    t.append(v.tower);
    t.add(46);
    t.append(v.level);
    t.add(32);
    uint tenths = uint(max(clock, 0) * 10) % 10000;
    t.append(tenths / 10);
    t.add(46);
    t.append(tenths % 10);
    // Then a space and a phrase of kerned pairs typed into the room left, eight letters a second, and deleted again
    // as fast; set in sans, so each letter is its own width and each pair kerned.
    Text phrase = text("AVA To WAVY Yo");
    uint room = min(Text.most - t.count - 1, phrase.count), step = uint(max(clock, 0) * TypedPerSecond) % (2 * room);
    uint typed = step <= room ? step : 2 * room - step;
    if (typed > 0)
        t.add(32);
    for (uint i = 0; i < typed; i++)
        t.add(phrase.code(i));
    return t.sans();
}

/// Where caption `v`'s timer started: every caption its own.
/// Stopped with the breathing (layout.slang's `breathe` at 0), so the layout round the captions holds still too.
float clockOf(Shows v) => (breathe > 0 ? time : 0) + float(rolled(v.tower * 64 + v.level, 3, 6000)) * 0.1;

/// A caption's size: its words this frame, set CaptionHeight tall, with a little room round them.
float2 captionSize(Shows v, float clock) => float2(ceil(captionOf(v, clock).width(CaptionHeight)) + 6, CaptionHeight + 4);

/// A leaf's size (a caption's at a clock of 0: prepWall measures it again every frame).
float2 leafSize(Shows v)
{
    switch (v.kind)
    {
    case Caption: return captionSize(v, 0);
    case Button: return float2(96, 40);
    case Swatch: return float2(48, 48);
    case Meter: return float2(120, 22);
    default: return float2(64, 32);
    }
}

// ---- Growing the towers ---------------------------------------------------------------------------------------------
//
// A tower grows breadth first from its own seed into a budget of rows: each row in turn is a container or a leaf, and a
// container's children are the next rows free, so every container's children sit together and the tower's rows are
// its rows level by level. A third of the towers are thin (one to three children, 14 to 488 levels deep, three rows a
// level of budget), the rest bushy (two to six, shallow). The last row waiting always grows while there's budget, so a tower stops only at its budget or its depth.
// The same walk sizes a tower (measure) and writes it (raiseTowers).

/// What row `i` of a tower is called on: who, the tower and row, its level in the tower.
uint keyOf(uint t, uint i) => t * 4096 + i;

/// A container: fitting its content both ways, its children laid `main` along it and `cross` across.
Container stacking(uint flags, uint main, uint cross, float padding, float spacing)
{
    Container c = (Container)0;
    c.flags = IsContainer | AutoWidth | AutoHeight | flags;
    c.main = main;
    c.cross = cross;
    c.padding = padding;
    c.spacing = spacing;
    return c;
}

/// Row `key`'s container, of `kind`: its alignments, padding and gaps rolled.
Container boxOf(uint key, uint kind)
{
    static const float Paddings[4] = { 2, 4, 8, 14 };
    static const float Gaps[4] = { 2, 4, 8, 12 };
    uint main = rolled(key, 11, 3), cross = rolled(key, 12, 4);
    float pad = Paddings[rolled(key, 13, 4)], gap = Gaps[rolled(key, 14, 4)];
    if (kind != GridBox)
        return stacking(kind == RowBox ? Horizontal : 0, main, cross, pad, gap);
    Container c = stacking(Grids, AlignStart, min(cross, AlignEnd), pad, gap);
    c.columns = 2 + rolled(key, 15, 3);
    c.rowSpacing = gap;
    return c;
}

/// What row `key` is when a leaf: a caption about a third of the time, else one of the controls.
uint leafOf(uint key)
{
    uint r = rolled(key, 10, 20);
    return r < 7 ? Caption : Button + (r - 7) % 4;
}

/// Walks tower `t`'s rows; writes them from row `start` when `write`. Returns how many rows it has.
uint raise(uint t, uint start, bool write)
{
    bool thin = rolled(t, 6, 3) == 0;
    uint deepest = thin ? 14 + rolled(t, 7, DeepestLevel - 13) : 3 + rolled(t, 7, 6);   // its containers' levels
    uint budget = thin ? deepest * 3 + rolled(t, 5, MostTowerRows) : 12 + rolled(t, 5, MostTowerRows - 12);
    uint next = 1, levelEnd = 1, level = 0;
    for (uint i = 0; i < next; i++)
    {
        if (i == levelEnd)
        {
            level++;
            levelEnd = next;
        }
        uint key = keyOf(t, i);
        bool room = next < budget && level < deepest;
        bool box = room && (i == 0 || i + 1 == next || rolled(key, 8, 100) < (thin ? 30 : 45));
        uint kids = box ? min(thin ? 1 + rolled(key, 9, 3) : 2 + rolled(key, 9, 5), budget - next) : 0;
        if (write)
        {
            uint row = start + i;
            uint kind = box ? RowBox + rolled(key, 16, 5) % 3 : leafOf(key);
            shows[row] = { kind, t, level, level + 1 };
            containers[row] = box ? boxOf(key, kind) : (Container)0;
            kidsOf[row] = uint2(MostTowers + start + next, kids);
        }
        next += kids;
    }
    return next;
}

/// A thread a tower: how many rows it grows to.
[Pass(64, over: MostTowers)]
void measure(uint t) => towerRows[t] = raise(t, 0, false);

/// One thread: how many towers fit, and where each starts.
[Pass(1, groups: 1)]
void plant(uint i)
{
    uint most = clamp(uint(max(items, 2)), 2u, MostNodes);
    uint total = 1, towers = 0;
    while (towers < MostTowers && total + towerRows[towers] <= most)
    {
        towerStart[towers] = total;
        total += towerRows[towers++];
    }
    census[0] = total;
    census[1] = towers;
    for (uint d = 0; d < Levels; d++)
    {
        levelCount[d] = 0;
        levelFill[d] = 0;
    }
    for (uint m = 0; m < Looks; m++)
        lookCount[m] = 0;
}

/// A thread a tower: its rows, what each shows, each container and where its children are.
[Pass(64, over: MostTowers)]
void raiseTowers(uint t)
{
    if (t < census[1])
        raise(t, towerStart[t], true);
}

/// A thread a row: every component the layout reads, its place among its parent's children, its parent entry.
[Pass(256, over: MostNodes)]
void grow(uint n)
{
    uint count = census[0], towers = census[1];
    if (n >= count)
        return;
    Shows v;
    Container c;
    uint2 kids;
    if (n == 0)
    {
        v = { Root, 0, 0, 0 };
        c = stacking(Horizontal, AlignStart, AlignEnd, 0, TowerGap);
        kids = uint2(0, towers);
        shows[0] = v;
        containers[0] = c;
    }
    else
    {
        v = shows[n];
        c = containers[n];
        kids = kidsOf[n];
        childOrder[v.level == 0 ? v.tower : MostTowers + n] = n;
    }
    // Every row but the root is drawn: the root only holds the towers, each placed in the world on its own.
    if (n > 0)
    {
        uint look = lookOf(v.kind), slot;
        InterlockedAdd(lookCount[look], 1, slot);
        lookRows[look * MostNodes + slot] = n;
    }
    float2 own = kids.y == 0 ? leafSize(v) : float2(0);
    restBoxes[n] = { -own * 0.5, own * 0.5 };
    positions[n] = float2(0);
    turns[n] = 0;
    groupPoses[n] = { float4(1, 0, 0, 1), float4(0) };
    tweenPoses[n] = { float4(0, 0, 1, 1), float4(0, 1, 0, 0) };
    opacities[n] = 1;
    clips[n] = 0;
    takesInput[n] = 0;
    hidden[n] = 0;
    owners[n] = 0;
    flexes[n] = (Flex)0;
    anchors[n] = (Anchor)0;
    dropdownLists[n] = float2(0);
    scrolls[n] = (Scroll)0;
    ignoresLayout[n] = 0;
    if (kids.y > 0)
    {
        InterlockedAdd(levelCount[v.depth], 1);
        // Where it goes among its level's parents is settled once every level is counted (fileParents).
        LevelParent p;
        p.range = uint4(n, 0, kids.x, kids.y);
        p.container = packContainer(c);
        parentsMade[n] = p;
    }
}

/// One thread: where each level's parents start, then the one level more holding the root as the row under no other.
[Pass(1, groups: 1)]
void countLevels(uint i)
{
    uint at = 0;
    for (uint d = 0; d < ParentLevels; d++)
    {
        levelStarts[d] = at;
        at += levelCount[d];
    }
    levelStarts[ParentLevels] = at;
    levelStarts[ParentLevels + 1] = at + 1;
    census[2] = at;
}

/// A thread a parent: itself into its level's run of levelParents, and the root once more as the top row.
[Pass(256, over: MostNodes)]
void fileParents(uint n)
{
    if (n >= census[0] || shows[n].kind > GridBox)
        return;
    uint d = shows[n].depth, slot;
    InterlockedAdd(levelFill[d], 1, slot);
    levelParents[levelStarts[d] + slot] = parentsMade[n];
    if (n == 0)
    {
        LevelParent top = (LevelParent)0;
        levelParents[levelStarts[ParentLevels]] = top;
    }
}
