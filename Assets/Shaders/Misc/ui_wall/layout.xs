// Layout, every frame: the canvas's own large path (ui.layout), run over the wall's rows exactly as the canvas runs it
// over the UI's. prepWall reads each row's components into its asked size and flags, across every SM; then every
// container is fitted to its children from the deepest level up and every row placed from the root down, either from
// one group (layOutWall, a barrier a level) or across the whole GPU (fitWall, topWall, arrangeWall: a dispatch a
// level), or placed by pointer jumping (ui.placing), or a group a tower (fitTowers, arrangeTowers: a barrier a level,
// every tower at once). `way` picks. Every leaf breathes, a little bigger and smaller
// each frame, so every container refits every frame: prepWall's thread for the row writes its size just before reading
// it, which costs a read and a write a row. A caption's size comes from its words, measured there too, so as its timer
// gains a digit its box and every box round it grow.

/// 0: one group walks every level. 1: the whole GPU, a dispatch a level. 2: fitted a dispatch a level, placed by
/// pointer jumping (ui.placing). 3: a group a tower, every level of it, and the root on its own.
[Options("One group|Whole GPU|Jumping|Towers")] [Default(3)] uniform int way;

/// How much every leaf grows and shrinks, as a share of its size at rest (0: still, captions' timers and typing too).
[Default(0.25)] uniform float breathe;
/// Breaths a second.
[Default(0.5)] uniform float breathRate;

/// Each row's size this frame (prepWall), what the layout reads.
list Rectangle boxes[MostNodes];
list Asked asked[MostNodes];
list uint rowFlags[MostNodes];
list LaidBox laidBoxes[MostNodes];
list LaidPosition laidPositions[MostNodes];
list LaidWorld worlds[MostNodes];

// Pointer jumping's own (ui.placing's JumpRows).
list uint parentOf[MostNodes];
list float2 spareOf[MostNodes];
list float4 steps[4 * MostNodes];
list uint ups[2 * MostNodes];
list float4 cuts[2 * MostNodes];
list uint clipping[1];

JumpRows wallJumps()
{
    JumpRows j;
    j.parentOf = parentOf;
    j.spareOf = spareOf;
    j.steps = steps;
    j.ups = ups;
    j.cuts = cuts;
    j.clipping = clipping;
    j.stride = MostNodes;
    return j;
}

/// The wall's rows with each tower's parents in its own run (tree.xs's branchParents), as fitBranch takes them.
LayoutRows branchRows()
{
    LayoutRows r = wallRows();
    r.levelParents = branchParents;
    r.levelStarts = branchStarts;
    return r;
}

/// The wall's rows, as ui.layout takes them.
LayoutRows wallRows()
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

/// Every row breathed and measured, then its asked size and flags.
system prepWall each r in rowPages groups of 256
{
    if (r >= census[0])
        return;
    Rectangle rest = restBoxes[r];
    Shows v = shows[r];
    if (v.kind == Kind.Caption)
    {
        // Its words size it: measured on the GPU, this frame's.
        float2 words = captionSize(v, clockOf(v));
        rest = { -words * 0.5, words * 0.5 };
    }
    float phase = frac(float(r) * 0.6180339) * TAU;
    float k = 1 + breathe * sin(time * breathRate * TAU + phase);
    boxes[r] = { rest.min * k, rest.max * k };
    prepRows(wallRows(), r, 1);
}

// ---- One group (way 0) -----------------------------------------------------------------------------------------------

when way == 0
{
    /// 512 threads: ui.layout's LargeWalkers.
    system layOutWall after prepWall each thread < 512 in groups of 512
    {
        layOutRows(wallRows(), thread, ParentLevels, 0xFFFFFFFF);
    }
}

// ---- The whole GPU, a dispatch a level (ways 1 and 2 fit so) --------------------------------------------------------
// 64 x 256 threads: ui.layout's SpreadThreads.

when way == 1 || way == 2
{
    system fitWall after layOutWall repeat up < ParentLevels each thread < 64 * 256 in groups of 64
    {
        fitLevel(wallRows(), thread, ParentLevels - 1 - up, 0xFFFFFFFF);
    }
}

when way == 1
{
    system topWall after fitWall each thread < 64 * 256 in groups of 64
    {
        placeTops(wallRows(), thread, ParentLevels);
    }

    system arrangeWall after topWall repeat level < ParentLevels each thread < 64 * 256 in groups of 64
    {
        arrangeLevel(wallRows(), thread, level);
    }
}

// ---- Placed by pointer jumping (way 2) -------------------------------------------------------------------------------
// The per-row steps run SpreadThreads threads over however many rows there are, not a thread a row of MostNodes.

/// Jumping rounds: chains of up to 2^9 = 512 rows, past the wall's 489 parent levels.
const uint Rounds = 9;

when way == 2
{
    system linkWall after arrangeWall each thread < 64 * 256 in groups of 64
    {
        if (thread == 0)
            clipsUnknown(wallJumps());
        linkKids(wallRows(), wallJumps(), thread, ParentLevels);
    }

    system sizeStartWall after linkWall each thread < 64 * 256 in groups of 64
    {
        for (uint r = thread; r < census[0]; r += SpreadThreads)
            sizeStart(wallRows(), wallJumps(), r);
    }

    system sizeJumpWall after sizeStartWall repeat round < Rounds each thread < 64 * 256 in groups of 64
    {
        for (uint r = thread; r < census[0]; r += SpreadThreads)
            sizeJump(wallJumps(), r, round & 1);
    }

    system arrangeAllWall after sizeJumpWall each thread < 64 * 256 in groups of 64
    {
        arrangeAll(wallRows(), wallJumps(), thread, ParentLevels, Rounds & 1);
    }

    system worldJumpWall after arrangeAllWall repeat hop < Rounds each thread < 64 * 256 in groups of 64
    {
        for (uint r = thread; r < census[0]; r += SpreadThreads)
            worldJump(wallRows(), wallJumps(), r, hop & 1, hop == 0, hop + 1 == Rounds);
    }

    system cutJumpWall after worldJumpWall repeat cut < Rounds each thread < 64 * 256 in groups of 64
    {
        if (!anyClips(wallJumps()))
            return;
        for (uint r = thread; r < census[0]; r += SpreadThreads)
            cutJump(wallJumps(), r, cut & 1, cut == 0);
    }

    system placeEndWall after cutJumpWall each thread < 64 * 256 in groups of 64
    {
        if (!anyClips(wallJumps()))
            return;
        for (uint r = thread; r < census[0]; r += SpreadThreads)
            placeEnd(wallRows(), wallJumps(), r, Rounds & 1, Rounds & 1);
    }
}

// ---- A warp a tower, 4 towers a workgroup (way 3) ------------------------------------------------------------------
// Every tower fitted by a warp of its own (4 warps = 128 threads per workgroup for full SM occupancy, sorted by parent
// count descending so deepest towers launch first with no cross-warp barriers), the root fitted, placed and arranged by
// a 256-thread workgroup, then every tower arranged by its warp.

when way == 3
{
    system fitTowers after placeEndWall each thread in towerPages groups of 128
    {
        uint tower = thread / 32;
        if (tower >= census[1])
            return;
        uint2 b = sortedBranches[tower];
        fitBranchWarp(branchRows(), b.x, b.y);
    }

    system fitRoot after fitTowers each thread < 256 in groups of 256
    {
        fitWideParent(wallRows(), levelStarts[0], thread);
    }

    system placeRoot after fitRoot each thread < 64
    {
        placeTops(wallRows(), thread, ParentLevels);
    }

    system arrangeRoot after placeRoot each thread < 256 in groups of 256
    {
        arrangeWideParent(wallRows(), levelStarts[0], thread);
    }

    system arrangeTowers after arrangeRoot each thread in towerPages groups of 128
    {
        uint tower = thread / 32;
        if (tower >= census[1])
            return;
        uint2 b = sortedBranches[tower];
        arrangeBranchWarp(branchRows(), b.x, b.y);
    }
}
