// Layout, world placement and hit-testing (Docs/render-graph.md "Layout on the GPU"). graph.xs picks one each frame:
//
//   layOutFast   (layout_fast.xs) rowCount <= 512, parentCount <= 255, rowLevels < 31, no grids: one workgroup
//                lays out, places and hit-tests every tree in groupshared memory.
//   prepLarge, layOutLarge or fitLarge/topLarge/arrangeLarge, hitLarge (below): anything bigger, or with grids. The layout itself is the library's
//                (ui.layout: prepRows, layOutRows), run here over the canvas's rows; any stack can run it over its own.
//
// Writes `laidBoxes`, `laidPositions` (rows.xs), `worlds`, `hits` and `pointerIns`.

inbox Container containers;
inbox Flex flexes;
inbox Anchor anchors;
inbox DropdownList dropdownLists;
inbox Scroll scrolls;
inbox IgnoresLayout ignoresLayout;
list Asked asked[];
/// Every drawn tree's parents level by level, then top rows (Rendering/Kept/LevelParents.cs).
inbox LevelParent levelParents;
inbox uint levelStarts;
/// For every place in childOrder, the levelParents entry its child hangs under plus one, and that entry's level above
/// bit 16 (0: a place no parent uses).
inbox uint childEntries;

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
system prepLarge after layOutFast when (rowCount > 512 || parentCount > 255 || rowLevels >= 31 || hasGrids != 0) each r < rowCount reads positions, boxes, turns, groupPoses, tweenPoses, opacities, clips, takesInput, hidden, owners, containers, flexes, anchors, dropdownLists, scrolls, ignoresLayout, childOrder, levelParents, levelStarts writes asked, rowFlags, laidBoxes, laidPositions, worlds
{
    prepRows(canvasRows(), r, MostTrees);
}

/// The trees laid out and placed, level by level, from one group; this frame's hits and chunks start empty.
system layOutLarge after prepLarge when (rowCount > 512 || parentCount > 255 || rowLevels >= 31 || hasGrids != 0) && rowCount <= LargeSpread each thread < 512 in groups of 512 reads positions, boxes, turns, groupPoses, tweenPoses, opacities, clips, takesInput, hidden, owners, containers, flexes, anchors, dropdownLists, scrolls, ignoresLayout, childOrder, levelParents, levelStarts writes hits, chunkCount, asked, rowFlags, laidBoxes, laidPositions, worlds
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
/// A round a level, deepest first, skipping the levels with nothing to fit. 64 x 256 threads: ui.layout's SpreadThreads.
system fitLarge after layOutLarge repeat up < rowLevels
    when (rowCount > 512 || parentCount > 255 || rowLevels >= 31 || hasGrids != 0) && rowCount > LargeSpread && ((fitLevelsMask & (1u << (rowLevels - 1 - up))) != 0 || rowLevels - up > 31)
    each thread < 64 * 256 in groups of 64 reads positions, boxes, turns, groupPoses, tweenPoses, opacities, clips, takesInput, hidden, owners, containers, flexes, anchors, dropdownLists, scrolls, ignoresLayout, childOrder, levelParents, levelStarts writes asked, rowFlags, laidBoxes, laidPositions, worlds
{
    fitLevel(canvasRows(), thread, rowLevels - 1 - up, fitLevelsMask);
}

system topLarge after fitLarge when (rowCount > 512 || parentCount > 255 || rowLevels >= 31 || hasGrids != 0) && rowCount > LargeSpread each thread < 64 * 256 in groups of 64 reads positions, boxes, turns, groupPoses, tweenPoses, opacities, clips, takesInput, hidden, owners, containers, flexes, anchors, dropdownLists, scrolls, ignoresLayout, childOrder, levelParents, levelStarts writes asked, rowFlags, laidBoxes, laidPositions, worlds, hits, chunkCount
{
    if (thread < MostTrees)
        hits[thread] = uint4(0, NoSlot, 0, hitFrame);
    if (thread == 0)
        chunkCount[0] = 0;
    placeTops(canvasRows(), thread, rowLevels);
}

system arrangeLarge after topLarge repeat level < rowLevels when (rowCount > 512 || parentCount > 255 || rowLevels >= 31 || hasGrids != 0) && rowCount > LargeSpread each thread < 64 * 256 in groups of 64 reads positions, boxes, turns, groupPoses, tweenPoses, opacities, clips, takesInput, hidden, owners, containers, flexes, anchors, dropdownLists, scrolls, ignoresLayout, childOrder, levelParents, levelStarts writes asked, rowFlags, laidBoxes, laidPositions, worlds
{
    arrangeLevel(canvasRows(), thread, level);
}

/// Multi-SM PointerIn + hit-testing across all active rows.
system hitLarge after arrangeLarge when (rowCount > 512 || parentCount > 255 || rowLevels >= 31 || hasGrids != 0) each r < rowCount reads owners, trees, ranks, rowFlags, laidBoxes, worlds writes pointerIns, hits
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
