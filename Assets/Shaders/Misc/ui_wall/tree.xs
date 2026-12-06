// UI WALL: a stress test of the UI's own layout on the GPU. Up to a million UI rows in one tree: towers of rows,
// columns and grids nested every which way, some deep and thin (up to 488 levels), some wide and bushy, every one grown
// on the GPU from its own seed in the canvas's own row format and laid out every frame by the canvas's large path
// (ui.layout: prepRows, layOutRows), then drawn as a long wall on a floor you walk along (WASD, Shift runs; click the
// view to take the mouse and look, Escape lets go; right-drag looks too).
//
// tree.xs       makes the tree: towers, every row's components, each parent's children in `childOrder`, the parents
//               level by level in `levelParents`, and each tower's level by level in `branchParents`
// layout.xs     runs ui.layout over it
// hit.xs        tests every row against the pointer, as the canvas does
// touch.xs      the controls answer it: sliders drag, toggles flip, buttons count, swatches step
// walk.xs       you
// plaza.xs      where each tower stands in the world
// materials.xs  the rows in 3D: a draw a material, each its own blend
// look.xs       the floor and sky, the readout
//
// Open it with: ./run.sh shaders --open=Misc/ui_wall
import xanadu;
import ui.input;
import ui.screen;
import ui.rect;
import ui.layout;
import ui.placing;

const uint MostNodes = 1 << 20;
const uint MostTowers = 32768;
// The root, then up to 488 containers deep, then their contents: as deep as the level way can go, a fit and an
// arrange pass a level inside the 1,024 passes a frame allows (StackBuild.MaxCalls).
const uint Levels = 490;
const uint ParentLevels = Levels - 1;   // the levels that hold parents: the leaves' never does
const uint MostTowerRows = 400;        // a bushy tower's budget at most
const uint DeepestLevel = ParentLevels - 1;   // the deepest a container can sit in its tower

/// How many rows to make, up to 1,048,576.
[Default(1000000)] uniform int items;
/// Every seed makes other towers.
[Default(1)] uniform int seed;

// What a row shows: the root, a container stacking across (a row) or down (a column) or a grid, or a leaf.
enum Kind : uint
{
    Root,
    RowBox,
    ColumnBox,
    GridBox,
    Caption,
    Button,
    Swatch,
    Meter,
    Toggle,
};

// The materials rows are drawn in (materials.xs), each a draw of its own: the boxes, then a material a kind of leaf.
enum Look : uint
{
    Boxes,
    Captions,
    Buttons,
    Swatches,
    Meters,
    Toggles,
};
const uint Looks = 6;

/// The material a kind of row is drawn in.
Look lookOf(Kind kind) => uint(kind) <= uint(Kind.GridBox) ? Look.Boxes : Look(uint(kind) - 3);
const float TowerGap = 18;
const float CaptionHeight = 14;

/// What the look needs of a row: what it shows, its tower and level, how deep it is.
struct Shows
{
    Kind kind;
    uint tower;
    uint level;
    uint depth;
};

// ---- The rows, as the canvas keeps its own (ui.layout's LayoutRows) -------------------------------------------------

[Cached] list Position positions[MostNodes];
[Cached] list Rectangle restBoxes[MostNodes];   // each row's size at rest; layout.xs breathes it
[Cached] list Turn turns[MostNodes];
[Cached] list GroupPose groupPoses[MostNodes];
[Cached] list TweenPose tweenPoses[MostNodes];
[Cached] list Opacity opacities[MostNodes];
[Cached] list Clips clips[MostNodes];
[Cached] list TakesInput takesInput[MostNodes];
[Cached] list Hidden hidden[MostNodes];
[Cached] list Owner owners[MostNodes];
[Cached] list Container containers[MostNodes];
[Cached] list Flex flexes[MostNodes];
[Cached] list Anchor anchors[MostNodes];
[Cached] list DropdownList dropdownLists[MostNodes];
[Cached] list Scroll scrolls[MostNodes];
[Cached] list IgnoresLayout ignoresLayout[MostNodes];
[Cached] list uint childOrder[MostNodes + MostTowers];   // the root's children (the towers), then MostTowers + row
[Cached] list LevelParent levelParents[MostNodes];
[Cached] list uint levelStarts[Levels + 1];

// ---- What the wall keeps of its own --------------------------------------------------------------------------------

[Cached] list Shows shows[MostNodes];
[Cached] list LevelParent parentsMade[MostNodes];   // each parent's entry, by row, before filing
[Cached] list uint towerRows[MostTowers];   // rows each tower grows to
[Cached] list uint towerStart[MostTowers];
[Cached] list uint2 kidsOf[MostNodes];     // a container's first child's place in childOrder, and how many
[Cached] list uint levelCount[Levels];     // parents a level
[Cached] list uint levelFill[Levels];
[Cached] list uint census[4];              // rows, towers, parents
[Cached] list uint lookCount[Looks];       // rows a material
[Cached] list uint lookRows[Looks * MostNodes];   // each material's rows, contiguous per tower, MostNodes apart
[Cached] list uint2 towerLooks[MostTowers * Looks]; // each tower's (start, count) in lookRows per material
// Each tower as a branch of its own (ui.layout's fitBranch, arrangeBranch): its parents level by level in a run of
// branchParents from its first row, where each level of them starts in branchStarts (from its first row plus its
// number, so every tower has room for its end), its run's start there and its level count in branches.
[Cached] list LevelParent branchParents[MostNodes];
[Cached] list uint branchStarts[MostNodes + MostTowers];
[Cached] list uint2 branches[MostTowers];
[Cached] list uint2 branchRanges[MostTowers];      // each tower's [start, end) run in branchParents
[Cached] list uint2 sortedBranches[MostTowers];    // branchRanges sorted by parent count descending (LPT + warp coherence)
[Cached] list uint branchBuckets[1024];
[Cached] list uint towerCount[1];          // census[1], first row: a group a tower
[Cached] list uint towerPages[1];          // (census[1] + 3) / 4: 4 towers (4 warps = 128 threads) a group
[Cached] list uint towerCullPages[1];      // (census[1] + 63) / 64: 64 towers a group
[Cached] list uint rowPages[1];            // (census[0] + 255) / 256: 256 rows a group

uint rolled(uint thing, uint salt, uint range) => min(uint(random(uint3(uint(max(seed, 0)) + 1u, thing, salt)) * range), range - 1);

const float TypedPerSecond = 8;

/// A caption's words, in sans: its tower and level, a timer at `clock` seconds, then a phrase being typed and deleted.
Text captionOf(Shows v, float clock)
{
    Text t = text("T");
    t.append(v.tower);
    t.add(46);
    t.append(v.level);
    t.add(32);
    uint tenths = uint(max(clock, 0) * 10) % 10000;
    uint seconds = tenths / 10;
    t.append(seconds);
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
/// Stopped with the breathing (layout.xs's `breathe` at 0), so the layout round the captions holds still too.
float clockOf(Shows v) => (breathe > 0 ? time : 0) + float(rolled(v.tower * 64 + v.level, 3, 6000)) * 0.1;

/// A caption's size: its words this frame, set CaptionHeight tall, with a little room round them.
float2 captionSize(Shows v, float clock) => float2(ceil(captionOf(v, clock).width(CaptionHeight)) + 6, CaptionHeight + 4);

/// A leaf's size (a caption's at a clock of 0: prepWall measures it again every frame).
float2 leafSize(Shows v)
{
    switch (v.kind)
    {
    case Kind.Caption: return captionSize(v, 0);
    case Kind.Button: return float2(96, 40);
    case Kind.Swatch: return float2(48, 48);
    case Kind.Meter: return float2(120, 22);
    default: return float2(64, 32);
    }
}

// ---- Growing the towers ---------------------------------------------------------------------------------------------
//
// A tower grows breadth first from its own seed into a budget of rows: each row in turn is a container or a leaf, and a
// container's children are the next rows free, so every container's children sit together and the tower's rows are
// its rows level by level. A third of the towers are thin (one to three children, 14 to 488 levels deep, three rows a
// level of budget), the rest bushy (two to six, shallow). The last row waiting always grows while there's budget, so a
// tower stops only at its budget or its depth. The same walk sizes a tower (measure) and writes it (raiseTowers).

/// What row `i` of tower `t` is called on.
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
Container boxOf(uint key, Kind kind)
{
    const float Paddings[4] = { 2, 4, 8, 14 };
    const float Gaps[4] = { 2, 4, 8, 12 };
    uint main = rolled(key, 11, 3), cross = rolled(key, 12, 4);
    float pad = Paddings[rolled(key, 13, 4)], gap = Gaps[rolled(key, 14, 4)];
    if (kind != Kind.GridBox)
        return stacking(kind == Kind.RowBox ? Horizontal : 0, main, cross, pad, gap);
    Container c = stacking(Grids, AlignStart, min(cross, AlignEnd), pad, gap);
    c.columns = 2 + rolled(key, 15, 3);
    c.rowSpacing = gap;
    return c;
}

/// What row `key` is when a leaf: a caption about a third of the time, else one of the controls.
Kind leafOf(uint key)
{
    uint r = rolled(key, 10, 20);
    return r < 7 ? Kind.Caption : Kind(uint(Kind.Button) + (r - 7) % 4);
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
            Kind kind = box ? Kind(uint(Kind.RowBox) + rolled(key, 16, 5) % 3) : leafOf(key);
            shows[row] = { kind, t, level, level + 1 };
            containers[row] = box ? boxOf(key, kind) : (Container)0;
            kidsOf[row] = uint2(MostTowers + start + next, kids);
        }
        next += kids;
    }
    return next;
}

/// A thread a tower: how many rows it grows to.
system measure each t < MostTowers
{
    towerRows[t] = raise(t, 0, false);
}

/// One thread: how many towers fit, and where each starts.
system plant after measure once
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
    towerCount[0] = towers;
    towerPages[0] = (towers + 3) / 4;
    towerCullPages[0] = (towers + 63) / 64;
    rowPages[0] = (total + 255) / 256;
    for (uint d = 0; d < Levels; d++)
    {
        levelCount[d] = 0;
        levelFill[d] = 0;
    }
    for (uint m = 0; m < Looks; m++)
        lookCount[m] = 0;
}

/// A thread a tower: its rows, what each shows, each container and where its children are.
system raiseTowers after plant each t < MostTowers
{
    if (t < census[1])
        raise(t, towerStart[t], true);
}

/// A thread a row: every component the layout reads, its place among its parent's children, its parent entry.
system grow after raiseTowers each n < MostNodes in groups of 256
{
    uint count = census[0], towers = census[1];
    if (n >= count)
        return;
    Shows v;
    Container c;
    uint2 kids;
    if (n == 0)
    {
        v = { Kind.Root, 0, 0, 0 };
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
system countLevels after grow once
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
system fileParents after countLevels each n < MostNodes in groups of 256
{
    if (n >= census[0] || uint(shows[n].kind) > uint(Kind.GridBox))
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

/// A thread a tower: its parents, in its rows' order (level by level, as it grew breadth first), into its own run,
/// and its drawn rows grouped contiguously per material in `lookRows` (for per-tower frustum culling).
system fileBranches after fileParents each t < MostTowers
{
    if (t >= census[1])
        return;
    uint start = towerStart[t], rows = towerRows[t], from = start + t, at = start, levels = 0;
    uint lc[Looks];
    for (uint m = 0; m < Looks; m++)
        lc[m] = 0;
    for (uint i = 0; i < rows; i++)
    {
        Shows v = shows[start + i];
        lc[uint(lookOf(v.kind))]++;
        if (uint(v.kind) > uint(Kind.GridBox))
            continue;
        while (levels <= v.level)
            branchStarts[from + levels++] = at;
        branchParents[at++] = parentsMade[start + i];
    }
    branchStarts[from + levels] = at;
    branches[t] = uint2(from, levels);
    branchRanges[t] = uint2(start, at);

    uint base[Looks];
    for (uint m = 0; m < Looks; m++)
    {
        uint slot = 0;
        if (lc[m] > 0)
            InterlockedAdd(lookCount[m], lc[m], slot);
        base[m] = slot;
        towerLooks[t * Looks + m] = uint2(slot, lc[m]);
    }
    for (uint i = 0; i < rows; i++)
    {
        uint m = uint(lookOf(shows[start + i].kind));
        uint dst = base[m];
        base[m] = dst + 1;
        lookRows[m * MostNodes + dst] = start + i;
    }
}

/// One thread (cached): sorts towers by parent count descending so deepest/busiest towers launch first and adjacent warps match work.
system sortBranches after fileBranches once
{
    uint towers = census[1];
    for (uint b = 0; b < 1024; b++)
        branchBuckets[b] = 0;
    for (uint t = 0; t < towers; t++)
    {
        uint2 r = branchRanges[t];
        uint bucket = min(r.y - r.x, 1023u);
        branchBuckets[bucket]++;
    }
    uint pos = 0;
    for (uint b = 1024; b-- > 0;)
    {
        uint c = branchBuckets[b];
        branchBuckets[b] = pos;
        pos += c;
    }
    for (uint t = 0; t < towers; t++)
    {
        uint2 r = branchRanges[t];
        uint bucket = min(r.y - r.x, 1023u);
        uint slot = branchBuckets[bucket];
        branchBuckets[bucket] = slot + 1;
        sortedBranches[slot] = branches[t];
    }
}
