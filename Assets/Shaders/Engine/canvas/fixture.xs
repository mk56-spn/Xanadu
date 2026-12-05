// The canvas without its renderer: one small resident tree, as
// Rendering/ResidentRows.cs, ResidentLevels.cs and Kept/LevelParents.cs would send it. A panel (a column, clipping)
// holds a header row of three buttons, a bar, a disc and a shorter bar; each row draws its own primitives, in its own
// space round its box's centre. The pointer sits on the middle button. Only the shader IDE compiles this file.
//
//   0 panel ─┬─ 1 header ─┬─ 2, 3, 4 buttons
//            ├─ 5 bar
//            ├─ 6 disc
//            └─ 7 short bar

const uint FixtureRows = 8;
const uint FixturePrims = 9;

/// Each row's parent, its box's size, and its first primitive in the pool (the next row's is where it ends).
const uint rowParent[FixtureRows] = { NoParent, 0, 1, 1, 1, 0, 0, 0 };
const float2 rowSize[FixtureRows] = { float2(420, 300), float2(388, 64), float2(72, 44), float2(72, 44),
                                             float2(72, 44), float2(388, 36), float2(72, 72), float2(260, 28) };
const uint rowFirst[FixtureRows + 1] = { 0, 2, 3, 4, 5, 6, 7, 8, 9 };

/// Walk order is row order, so each parent's children run back to back: the panel's from 0, the header's from 4.
const uint fixtureChildOrder[FixtureRows] = { 1, 5, 6, 7, 2, 3, 4, 0 };

Container stacked(uint flags, uint main, uint cross, float padding, float spacing)
{
    Container c;
    c.flags = IsContainer | flags;
    c.main = main;
    c.cross = cross;
    c.columns = 0;
    c.padding = padding;
    c.spacing = spacing;
    c.rowSpacing = 0;
    c.skew = 0;
    return c;
}

/// A box primitive round `centre`, `half` its size, its corners rounded; a stroke when `stroke` > 0; from `from` to
/// `to` along x.
Drawn boxed(float2 centre, float2 half, float radius, float stroke, float4 from, float4 to)
{
    Drawn p;
    p.a = float4(centre, half.x, 0);
    p.b = float4(0, half.y, radius, stroke);
    p.uv = float4(0);
    p.clip = float4(0);
    p.colours = uint4(packColour(from), packColour(to));
    p.more = uint4(packColour(to), KindRect, NoTexture);
    p.extra = float4(0);
    return p;
}

/// The tree as the host would send it: its counts, the draws' copies and screen, the sizes of the lists the host fills.
fixture smallTree
{
    rowCount = 8;
    rowLevels = 3;
    parentCount = 3;
    treeCount = 1;
    resolveCount = 8;
    chunkBound = 8;
    prepass.copies = 9;
    ordered.copies = 9;
    prepass.screen = float2(640, 360);
    ordered.screen = float2(640, 360);

    pool[FixturePrims]; instances[FixtureRows]; slots[1]; entries[FixtureRows]; runSlots[1]; pieces[1]; trees[1];
    paints[3]; positions[FixtureRows]; boxes[FixtureRows]; drawnBoxes[FixtureRows]; turns[FixtureRows];
    groupPoses[FixtureRows]; tweenPoses[FixtureRows]; opacities[FixtureRows]; clips[FixtureRows];
    takesInput[FixtureRows]; parents[FixtureRows]; depths[FixtureRows]; childStarts[FixtureRows];
    childCounts[FixtureRows]; childOrder[FixtureRows]; hidden[FixtureRows]; itemClips[FixtureRows];
    items[FixtureRows]; rowPaints[FixtureRows]; ranks[FixtureRows]; owners[FixtureRows]; containers[FixtureRows];
    flexes[FixtureRows]; anchors[FixtureRows]; dropdownLists[FixtureRows]; scrolls[FixtureRows];
    ignoresLayout[FixtureRows]; levelParents[3]; levelStarts[5]; childEntries[FixtureRows]; asked[FixtureRows];
    rowFlags[FixtureRows]; worlds[FixtureRows]; laidBoxes[FixtureRows]; laidPositions[FixtureRows];
    pointerIns[FixtureRows]; placed[FixturePrims]; opaque[FixturePrims]; chunks[FixtureRows];

    /// Row i's columns, as the UI would say them and the host would keep them.
    system layRows each i < FixtureRows reads pool writes positions, boxes, drawnBoxes, turns, groupPoses, tweenPoses, opacities, clips, takesInput, parents, depths, childStarts, childCounts, childOrder, hidden, itemClips, ranks, owners, rowPaints, items, containers, flexes, anchors, dropdownLists, scrolls, ignoresLayout, entries
    {
        float2 size = rowSize[i];
        positions[i] = float2(0, 0);
        boxes[i] = centred(size);
        drawnBoxes[i] = centred(size);
        turns[i] = 0;
        GroupPose pose;
        pose.basis = float4(1, 0, 0, 1);
        pose.origin = float4(0);
        groupPoses[i] = pose;
        TweenPose tween;
        tween.offsetScale = float4(0, 0, 1, 1);
        tween.turnFade = float4(0, 1, 0, 0);
        tweenPoses[i] = tween;
        opacities[i] = 1;
        clips[i] = i == 0 ? 1 : 0;
        takesInput[i] = i >= 2 && i <= 4 ? 2 : 0;

        parents[i] = rowParent[i];
        depths[i] = i == 0 ? 0 : rowParent[i] == 0 ? 1 : 2;
        childStarts[i] = i == 0 ? 0 : i == 1 ? 4 : 7;
        childCounts[i] = i == 0 ? 4 : i == 1 ? 3 : 0;
        childOrder[i] = fixtureChildOrder[i];
        hidden[i] = 0;
        itemClips[i] = 0;
        ranks[i] = i;
        owners[i] = 0;
        rowPaints[i] = uint4(0);

        Item item;
        item.basis = float4(1, 0, 0, 1);
        item.origin = float4(0);
        item.tint = float4(1);
        item.clip = float4(0);
        item.pool = uint4(rowFirst[i], rowFirst[i + 1] - rowFirst[i], 0, 0);
        items[i] = item;

        containers[i] = i == 0 ? stacked(0, AlignStart, AlignCenter, 16, 12)
            : i == 1 ? stacked(Horizontal, AlignCenter, AlignCenter, 8, 10)
            : (Container)0;
        flexes[i] = (Flex)0;
        anchors[i] = (Anchor)0;
        dropdownLists[i] = float2(0, 0);
        scrolls[i] = (Scroll)0;
        ignoresLayout[i] = 0;

        // Drawn in paint order, row by row, each straight after the last one's primitives.
        TreeEntry e;
        e.slot = i;
        e.out = rowFirst[i];
        e.slotBase = 0;
        e.piece = 0;
        e.tree = 0;
        e.pad0 = e.pad1 = e.pad2 = 0;
        entries[i] = e;
    }

    /// Primitive k of the pool: the panel's fill and edge, the header's inset, three buttons, a gradient bar, a disc, a bar.
    system layPool each k < FixturePrims writes pool
    {
        static const float4 colours[FixturePrims] = {
            float4(0.15, 0.16, 0.19, 1), float4(0.34, 0.36, 0.42, 1), float4(0.21, 0.22, 0.26, 1),
            float4(0.35, 0.55, 0.9, 1), float4(0.9, 0.6, 0.3, 1), float4(0.45, 0.75, 0.5, 1),
            float4(0.3, 0.5, 0.9, 1), float4(0.9, 0.75, 0.3, 1), float4(0.5, 0.52, 0.58, 1) };
        uint row = k <= 1 ? 0 : k - 1;
        float2 half = rowSize[row] * 0.5;
        float4 c = colours[k];
        Drawn p;
        if (k == 0)
            p = boxed(0, half, 14, 0, c, c);
        else if (k == 1)
            p = boxed(0, half, 14, 2, c, c);
        else if (k == 2)
            p = boxed(0, half, 8, 0, c, c);
        else if (k <= 5)
            p = boxed(0, half, 6, 0, c, c);
        else if (k == 6)
            p = boxed(0, half, half.y, 0, c, float4(0.7, 0.4, 0.9, 1));
        else if (k == 7)
        {
            p = boxed(0, half, 0, 0, c, c);
            p.more.z = KindDisc;
        }
        else
            p = boxed(0, half, 4, 0, c, c);
        pool[k] = p;
    }

    /// The one tree, its piece and levels, the slots and the theme's paints.
    system layTree once writes trees, pieces, levelParents, levelStarts, childEntries, slots, runSlots, paints
    {
        TreeMount tree;
        tree.basis = float4(1, 0, 0, 1);
        // Its middle in the middle of the screen; the pointer on the middle button, in the tree's space.
        tree.origin = float4(320, 180, 0, -102);
        tree.tint = float4(1);
        tree.clip = float4(-1e6, -1e6, 1e6, 1e6);
        tree.bases = uint4(0, 0, FixtureRows, 0);
        tree.more = uint4(0, 0, 1, FixtureRows);
        tree.press = uint4(0);
        trees[0] = tree;

        TreePiece piece;
        piece.outBase = 0;
        piece.depthBase = 0;
        piece.opaqueBase = 0;
        piece.unused = 0;
        pieces[0] = piece;

        // Level 0: the panel with its four; level 1: the header with its three; level 2: none; then the top rows.
        levelParents[0].range = uint4(0, 0, 0, 4);
        levelParents[0].container = packContainer(stacked(0, AlignStart, AlignCenter, 16, 12));
        levelParents[1].range = uint4(1, 0, 4, 3);
        levelParents[1].container = packContainer(stacked(Horizontal, AlignCenter, AlignCenter, 8, 10));
        levelParents[2].range = uint4(0, 0, 0, 0);
        levelParents[2].container = float4(0);
        levelStarts[0] = 0;
        levelStarts[1] = 1;
        levelStarts[2] = 2;
        levelStarts[3] = 2;
        levelStarts[4] = 3;
        for (uint k = 0; k < FixtureRows; k++)
            childEntries[k] = k < 4 ? 1 : k < 7 ? 2 | (1 << 16) : 0;

        slots[0] = 0;
        runSlots[0] = 0;
        for (uint c = 0; c < 3; c++)
            paints[c] = float4(1);
    }
}
