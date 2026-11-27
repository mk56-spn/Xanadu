// What the pointer is over, a row per tree, read back by the host (Docs/render-graph.md "UI layout and hits on the
// GPU"): every row the pointer can land on bids its rank for its tree, and the topmost names itself.

[Pass(over: MostTrees)]
void clearHits(uint t)
{
    hits[t] = uint4(0, NoSlot, 0, hitFrame);
}

/// A row under its tree's pointer, inside its box and every cut above it (turned or scaled as it may be), bids.
[System] [With(TakesInput)] [Without(Hidden)]
void findHits(Row row, World world, Rectangle box, Rank rank, Owner tree)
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
