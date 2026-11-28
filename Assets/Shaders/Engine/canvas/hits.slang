// What the pointer is over, a row per tree, read back by the host (Docs/render-graph.md "UI layout and hits on the
// GPU"): every row the pointer can land on bids its rank for its tree, and the topmost names itself. Then where the
// pointer is in every row (pointAt), so no control works out on the CPU whether it holds the pointer.

[Pass(over: MostTrees)]
void clearHits(uint t)
{
    hits[t] = uint4(0, NoSlot, 0, hitFrame);
}

/// A row under its tree's pointer, inside its box and every cut above it (turned or scaled as it may be), bids.
[System] [With(TakesInput)] [Without(Hidden)]
void findHits(Row row, World world, LaidBox box, Rank rank, Owner tree)
{
    if (tree < MostTrees && world.under(row.pointer(), box))
        InterlockedMax(hits[tree].x, rank + 1);
}

/// The row whose bid won names itself, in its tree's own numbering.
[System] [With(TakesInput)] [Without(Hidden)]
void nameHits(Row row, Rank rank, Owner tree)
{
    if (tree < MostTrees && hits[tree].x == rank + 1)
        hits[tree].y = row.index - row.first;
}

// ---- Where the pointer is in each row ----------------------------------------------------------------------------

/// PointerIn (UI/Ecs/Ui/PointerIn.cs): the pointer as a fraction of a row's laid box ((0, 0) its top left, (1, 1) its
/// bottom right), how that fraction moves per unit the pointer moves along x and along y, then whether it draws and
/// what its ancestors leave of the tree's space. Read back with the layout, so a control asks it of its own entity.
struct PointerIn
{
    float4 atAndPerX;
    float4 perYAndCut;  // per y, then the cut's state (Uncut, Cutting, CutAway) and 1 when it draws nothing
    float4 left;        // what the cut leaves: min x, y, max x, y
};

[Reported] List<PointerIn> pointerIns;

/// Every row: the pointer taken back into its own space through its place in the tree, as a fraction of its box.
[System]
void pointAt(Row row, World world, LaidBox box, Hidden gone, out PointerIn pointing)
{
    float2 p = row.pointer(), size = max(box.size(), float2(1e-6, 1e-6));
    float2 at = (world.place.undo(p) - box.min) / size;
    float2 perX = (world.place.undo(p + float2(1, 0)) - box.min) / size - at;
    float2 perY = (world.place.undo(p + float2(0, 1)) - box.min) / size - at;
    pointing.atAndPerX = float4(at, perX);
    pointing.perYAndCut = float4(perY, float(world.cut.state), gone != 0 ? 1 : 0);
    pointing.left = world.cut.rect;
}
