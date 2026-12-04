// Layout, every frame: the canvas's own large path (ui.layout), run over the wall's rows exactly as the canvas runs it
// over the UI's. prepRows reads each row's components into its asked size and flags, across every SM; then every
// container is fitted to its children from the deepest level up and every row placed from the root down, either from
// one group (layOutRows, a barrier a level) or across the whole GPU (fitLevel, placeTops, arrangeLevel: a dispatch a
// level). `way` picks. Every leaf breathes, a little bigger and smaller each frame, so every container refits every
// frame: prepWall's thread for the row writes its size just before reading it, which costs a read and a write a row.
// A caption's size comes from its words, measured there too, so as its timer gains a digit its box and every box
// round it grow.

/// 0: one group walks every level. 1: the whole GPU, a dispatch a level. 2: fitted a dispatch a level, placed by
/// pointer jumping (ui.placing).
[Options("One group|Whole GPU|Jumping")] [Default(1)] uniform int way;

/// How much every leaf grows and shrinks, as a share of its size at rest (0: still, captions' timers and typing too).
[Default(0.25)] uniform float breathe;
/// Breaths a second.
[Default(0.5)] uniform float breathRate;

/// Each row's size this frame (prepWall), what the layout reads.
[Size(MostNodes)] List<Rectangle> boxes;
[Size(MostNodes)] List<Asked> asked;
[Size(MostNodes)] List<uint> rowFlags;
[Size(MostNodes)] List<LaidBox> laidBoxes;
[Size(MostNodes)] List<LaidPosition> laidPositions;
[Size(MostNodes)] List<LaidWorld> worlds;

// Pointer jumping's own (ui.placing's JumpRows).
[Size(MostNodes)] List<uint> parentOf;
[Size(MostNodes)] List<float2> spareOf;
[Size(4 * MostNodes)] List<float4> steps;
[Size(2 * MostNodes)] List<uint> ups;
[Size(2 * MostNodes)] List<float4> cuts;
[Size(1)] List<uint> clipping;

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

[Pass(over: MostNodes)]
void prepWall(uint r)
{
    if (r >= census[0])
        return;
    Rectangle rest = restBoxes[r];
    Shows v = shows[r];
    if (v.kind == Caption)
    {
        // Its words size it: measured on the GPU, this frame's.
        float2 words = captionSize(v, clockOf(v));
        rest = { -words * 0.5, words * 0.5 };
    }
    float phase = frac(float(r) * 0.6180339) * 6.2831853;
    float k = 1 + breathe * sin(time * breathRate * 6.2831853 + phase);
    boxes[r] = { rest.min * k, rest.max * k };
    prepRows(wallRows(), r, 1);
}

[Pass(512, groups: 1)]   // ui.layout's LargeWalkers
void layOutWall(uint thread) => layOutRows(wallRows(), thread, ParentLevels, 0xFFFFFFFF);

[Pass(64, groups: 256)]   // ui.layout's SpreadThreads
void fitWall(uint thread, uint level) => fitLevel(wallRows(), thread, level, 0xFFFFFFFF);

[Pass(64, groups: 256)]
void topWall(uint thread) => placeTops(wallRows(), thread, ParentLevels);

[Pass(64, groups: 256)]
void arrangeWall(uint thread, uint level) => arrangeLevel(wallRows(), thread, level);

// ---- Placed by pointer jumping (way 2) -------------------------------------------------------------------------------

/// Jumping rounds: chains of up to 2^9 = 512 rows, past the wall's 489 parent levels.
static const uint Rounds = 9;

[Pass(64, groups: 256)]
void linkWall(uint thread)
{
    if (thread == 0)
        clipsUnknown(wallJumps());
    linkKids(wallRows(), wallJumps(), thread, ParentLevels);
}

// The per-row steps run SpreadThreads threads over however many rows there are, not a thread a row of MostNodes.

[Pass(64, groups: 256)]
void sizeStartWall(uint thread)
{
    for (uint r = thread; r < census[0]; r += SpreadThreads)
        sizeStart(wallRows(), wallJumps(), r);
}

[Pass(64, groups: 256)]
void sizeJumpWall(uint thread, uint round)
{
    for (uint r = thread; r < census[0]; r += SpreadThreads)
        sizeJump(wallJumps(), r, round & 1);
}

[Pass(64, groups: 256)]
void arrangeAllWall(uint thread) => arrangeAll(wallRows(), wallJumps(), thread, ParentLevels, Rounds & 1);

[Pass(64, groups: 256)]
void worldJumpWall(uint thread, uint round)
{
    for (uint r = thread; r < census[0]; r += SpreadThreads)
        worldJump(wallRows(), wallJumps(), r, round & 1, round == 0, round + 1 == Rounds);
}

[Pass(64, groups: 256)]
void cutJumpWall(uint thread, uint round)
{
    if (!anyClips(wallJumps()))
        return;
    for (uint r = thread; r < census[0]; r += SpreadThreads)
        cutJump(wallJumps(), r, round & 1, round == 0);
}

[Pass(64, groups: 256)]
void placeEndWall(uint thread)
{
    if (!anyClips(wallJumps()))
        return;
    for (uint r = thread; r < census[0]; r += SpreadThreads)
        placeEnd(wallRows(), wallJumps(), r, Rounds & 1, Rounds & 1);
}
