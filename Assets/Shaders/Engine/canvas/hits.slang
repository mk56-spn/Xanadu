// The hit system: what the pointer is over, a row per tree, read back by the host (Docs/render-graph.md "UI layout and
// hits on the GPU"). Every row taking input under its tree's pointer, inside its box and every cut its ancestors give
// it (turned or scaled as it may be), bids its rank; the topmost names itself. Reads worldPlaces, hitBoxes, rowTags,
// ranks; writes hits.

[Pass(over: MostTrees)]
void clearHits(uint t)
{
    hits[t] = uint4(0, NoSlot, 0, hitFrame);
}

/// A row of a drawn tree taking input; false for waste, a hidden one or one the pointer passes through.
bool inputRow(uint row, out TreeMount tree)
{
    return drawnRow(row, tree) && owners[row] < MostTrees && (rowTags[row] & RowTakesInput) != 0 && (rowTags[row] & RowHidden) == 0;
}

/// The pointer, in the tree's space, inside the row's box and every cut its ancestors give it.
bool underPointer(uint row, TreeMount tree)
{
    WorldPlace at = worldPlaces[row];
    float2 pointer = tree.origin.zw;
    if ((at.flags.x & WorldGone) != 0)
        return false;
    if ((at.flags.x & WorldCut) != 0 && !(pointer.x >= at.cut.x && pointer.y >= at.cut.y && pointer.x < at.cut.z && pointer.y < at.cut.w))
        return false;

    // Back into its own space: the inverse of its place.
    float2 x = at.basis.xy, y = at.basis.zw;
    float det = x.x * y.y - x.y * y.x;
    if (abs(det) < 1e-12)
        return false;
    float2 d = pointer - at.origin.xy;
    float2 local = float2(d.x * y.y - d.y * y.x, x.x * d.y - x.y * d.x) / det;
    float4 box = hitBoxes[row];
    return local.x >= box.x && local.y >= box.y && local.x < box.z && local.y < box.w;
}

[Pass(over: rowCount)]
void findHits(uint row)
{
    TreeMount tree;
    if (inputRow(row, tree) && underPointer(row, tree))
        InterlockedMax(hits[owners[row]].x, ranks[row] + 1);
}

[Pass(over: rowCount)]
void nameHits(uint row)
{
    TreeMount tree;
    if (inputRow(row, tree) && hits[owners[row]].x == ranks[row] + 1)
        hits[owners[row]].y = row - tree.bases.x;
}
