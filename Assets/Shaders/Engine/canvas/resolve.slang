// The resolve system: every drawn row of a tree, in its tree's order, turned into the instance `expand` places its
// primitives with, after the CPU's: where `place` put it, under its tree's mount, then its item's own place, tint and
// cut, and its paint state. Runs over the trees' entries (their draw order), not their rows.

[Pass(over: entryCount)]
void resolve(uint i)
{
    TreeEntry e = entries[i];
    if (e.tree >= treeCount)
        return;
    TreeMount tree = trees[e.tree];
    // Not drawn this frame, or an entry its tree no longer holds.
    if (tree.more.z == 0 || i < tree.bases.y || i >= tree.bases.y + tree.bases.z)
        return;

    uint row = tree.bases.x + e.slot;
    TreePiece piece = pieces[tree.more.x + e.piece];
    World world = worlds[row];
    Item item = items[row];

    Affine mount = Affine(tree.basis, tree.origin.xy);
    Affine at = mount.then(world.place).then(Affine(item.basis, item.origin.xy));
    float4 tint = tree.tint * float4(1, 1, 1, world.fade) * item.tint;

    float4 clip = tree.clip;
    if (world.cut.state == Cutting)
        clip = pixelCut(clip, mount.bounds(world.cut.rect));
    if (itemClips[row] != 0)
        clip = pixelCut(clip, at.bounds(item.clip));
    if (world.cut.state == CutAway || hidden[row] != 0 || tint.a <= 0 || clip.z <= clip.x || clip.w <= clip.y)
        clip = float4(-1e9, -1e9, -1e9, -1e9);

    float2 x = at.basis.xy, y = at.basis.zw;
    Placing placing;
    placing.basis = at.basis;
    placing.origin = float4(at.origin, sqrt(abs(x.x * y.y - x.y * y.x)), 0);
    placing.tint = tint;
    placing.clip = clip;
    placing.range = uint4(item.pool.x, item.pool.y, piece.outBase + e.out, tree.more.y + e.slotBase);
    placing.more = uint4(AllowOpaque | ResidentSlots, piece.opaqueBase + e.out, 0, piece.depthBase + e.out);
    placing.paint = rowPaints[row];
    placing.drawn = float4(drawnBoxes[row].min, drawnBoxes[row].max);
    placing.box = float4(laidBoxes[row].min, laidBoxes[row].max);
    instances[tree.bases.w + (i - tree.bases.y)] = placing;
}

/// The renderer's pixel rect: floored and ceiled, then cut to the other.
float4 pixelCut(float4 pixels, float4 box)
{
    float4 snapped = float4(floor(box.xy), ceil(box.zw));
    return float4(max(pixels.xy, snapped.xy), min(pixels.zw, snapped.zw));
}
