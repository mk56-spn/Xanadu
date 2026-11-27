// The resolve system: every drawn row of a tree, in its tree's order, turned into the instance `expand` places its
// primitives with, after the CPU's: its world place (from `place`) under its tree's mount, its item's own place, tint
// and cut, its paint state. Reads worldPlaces, items, rowTags, rowPaints; writes instances.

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
    WorldPlace own = worldPlaces[row];
    Affine world = Affine(own.basis, own.origin.xy);
    float alpha = own.origin.z;
    bool cut = (own.flags.x & WorldCut) != 0, gone = (own.flags.x & WorldGone) != 0;
    float4 box = own.cut;
    Item item = items[row];
    uint tags = rowTags[row];

    Affine mount = Affine(tree.basis, tree.origin.xy);
    Affine at = mount.then(world).then(Affine(item.basis, item.origin.xy));
    float4 tint = tree.tint * float4(1, 1, 1, alpha) * item.tint;

    float4 clip = tree.clip;
    if (cut)
        clip = pixelCut(clip, mount.bounds(box));
    if ((tags & RowItemClips) != 0)
        clip = pixelCut(clip, at.bounds(item.clip));
    if (gone || (tags & RowHidden) != 0 || tint.a <= 0 || clip.z <= clip.x || clip.w <= clip.y)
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
    instances[tree.bases.w + (i - tree.bases.y)] = placing;
}
