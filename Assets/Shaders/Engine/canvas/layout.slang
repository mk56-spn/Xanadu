// Layout, world placement and hit-testing (Docs/render-graph.md "Layout on the GPU"). graph.slang picks one each frame:
//
//   layOutFast   (layout_fast.slang) rowCount <= 512, parentCount <= 255, rowLevels < 31, no grids: one workgroup
//                lays out, places and hit-tests every tree in groupshared memory.
//   prepLarge, layOutLarge or fitLarge/topLarge/arrangeLarge, hitLarge (below): anything bigger, or with grids. The layout itself is the library's
//                (ui.layout: prepRows, layOutRows), run here over the canvas's rows; any stack can run it over its own.
//
// Writes `laidBoxes`, `laidPositions` (rows.slang), `worlds`, `hits` and `pointerIns`.

[Host] List<Container> containers;
[Host] List<Flex> flexes;
[Host] List<Anchor> anchors;
[Host] List<DropdownList> dropdownLists;
[Host] List<Scroll> scrolls;
[Host] List<IgnoresLayout> ignoresLayout;
List<Asked> asked;
/// Every drawn tree's parents level by level, then top rows (Rendering/Kept/LevelParents.cs).
[Host] List<LevelParent> levelParents;
[Host] List<uint> levelStarts;
/// For every place in childOrder, the levelParents entry its child hangs under plus one, and that entry's level above
/// bit 16 (0: a place no parent uses).
[Host] List<uint> childEntries;

/// The canvas's rows, as ui.layout takes them.
LayoutRows canvasRows()
{
    LayoutRows r;
    r.positions = positions;
    r.boxes = boxes;
    r.turns = turns;
    r.groupPoses = groupPoses;
    r.tweenPoses = tweenPoses;
    r.opacities = opacities;
    r.clips = clips;
    r.takesInput = takesInput;
    r.hidden = hidden;
    r.owners = owners;
    r.containers = containers;
    r.flexes = flexes;
    r.anchors = anchors;
    r.dropdownLists = dropdownLists;
    r.scrolls = scrolls;
    r.ignoresLayout = ignoresLayout;
    r.childOrder = childOrder;
    r.levelParents = levelParents;
    r.levelStarts = levelStarts;
    r.asked = asked;
    r.rowFlags = rowFlags;
    r.laidBoxes = laidBoxes;
    r.laidPositions = laidPositions;
    r.worlds = worlds;
    return r;
}

/// Every row's asked size and packed flags, across all SMs.
[Pass(over: rowCount)]
void prepLarge(uint r) => prepRows(canvasRows(), r, MostTrees);

/// The trees laid out and placed, level by level, from one group; this frame's hits and chunks start empty.
[Pass(512, groups: 1)]
void layOutLarge(uint thread)
{
    if (thread < MostTrees)
        hits[thread] = uint4(0, NoSlot, 0, hitFrame);
    if (thread == 0)
        chunkCount[0] = 0;
    layOutRows(canvasRows(), thread, rowLevels, fitLevelsMask);
}

/// The whole GPU instead, for trees too big for one group: a dispatch a level, fitted from the deepest up
/// (`fitLarge`), the top rows placed (`topLarge`, which also empties this frame's hits and chunks), then arranged from
/// the top down (`arrangeLarge`).
[Pass(64, groups: 256)]   // ui.layout's SpreadThreads
void fitLarge(uint thread, uint level) => fitLevel(canvasRows(), thread, level, fitLevelsMask);

[Pass(64, groups: 256)]
void topLarge(uint thread)
{
    if (thread < MostTrees)
        hits[thread] = uint4(0, NoSlot, 0, hitFrame);
    if (thread == 0)
        chunkCount[0] = 0;
    placeTops(canvasRows(), thread, rowLevels);
}

[Pass(64, groups: 256)]
void arrangeLarge(uint thread, uint level) => arrangeLevel(canvasRows(), thread, level);

/// Multi-SM PointerIn + hit-testing across all active rows.
[Pass(over: rowCount)]
void hitLarge(uint r)
{
    uint f = rowFlags[r];
    uint t = f >> 24;
    if (t >= MostTrees)
        t = owners[r];
    if (t >= treeCount)
        return;

    TreeMount tm = trees[t];
    uint first = tm.bases.x;
    if (tm.more.z == 0 || r < first || r >= first + tm.more.w)
        return;

    float2 p = tm.origin.zw;
    Rectangle box = laidBoxes[r];
    World world = worlds[r].world();
    Pointed at = pointedAt(world, p, box.size());
    float2 localP = at.local;
    PointerIn pointing;
    pointing.atAndPerX = float4((localP - box.min) / max(box.size(), float2(1e-6, 1e-6)), at.perX);
    pointing.perYAndCut = float4(at.perY, float(world.cut.state), (f & FlagHidden) != 0 ? 1 : 0);
    pointing.left = world.cut.rect;
    pointerIns[r] = pointing;

    if ((f & (FlagHidden | FlagTakesInput)) == FlagTakesInput && t < MostTrees && world.cut.keeps(p) && box.holds(localP))
    {
        uint slot = r - first;
        uint bid = ((min(ranks[r], 0xFFFEu) + 1) << 16) | (slot & 0xFFFFu);
        InterlockedMax(hits[t].x, bid);
    }
}
