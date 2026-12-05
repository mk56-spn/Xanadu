// The resolve system: every CPU instance and every drawn row of a tree (in its tree's order) turned into the
// instances and 64-primitive chunks `expand` places: where `place` put each row, under its tree's mount, then its
// item's own place, tint and cut, and its paint state.

system resolve after hitLarge each i < resolveCount reads entries, trees, pieces, items, itemClips, hidden, rowPaints, drawnBoxes, pool, takesInput, worlds, laidBoxes, hits writes pointings, instances, chunkCount, chunks
{
    uint inst = 0;
    uint wanted = 0;

    if (i < treeCount && i < MostTrees)
        pointings[(hitFrame & 1) * MostTrees + i] = pointingNow(i);

    if (i < cpuInstanceCount)
    {
        inst = i;
        wanted = (instances[i].range.y + 63) / 64;
    }
    else
    {
        uint ei = i - cpuInstanceCount;
        TreeEntry e = entries[ei];
        if (e.tree < treeCount)
        {
            TreeMount tree = trees[e.tree];
            // Not drawn this frame, or an entry its tree no longer holds.
            if (tree.more.z != 0 && ei >= tree.bases.y && ei < tree.bases.y + tree.bases.z)
            {
                uint row = tree.bases.x + e.slot;
                TreePiece piece = pieces[tree.more.x + e.piece];
                World world = worlds[row].world();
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
                placing.more = uint4(AllowOpaque | ResidentSlots, piece.opaqueBase - e.out, 0, piece.depthBase + e.out);
                placing.paint = pointed(rowPaints[row], row, e.tree);
                placing.drawn = float4(drawnBoxes[row].min, drawnBoxes[row].max);
                placing.box = float4(laidBoxes[row].min, laidBoxes[row].max);
                inst = tree.bases.w + (ei - tree.bases.y);
                instances[inst] = placing;
                wanted = (item.pool.y + 63) / 64;
            }
        }
    }

    uint warpTotal = WaveActiveSum(wanted);
    uint warpBase = 0;
    if (warpTotal > 0 && WaveIsFirstLane())
        warpBase = add(chunkCount, 0, warpTotal);
    uint first = WaveReadLaneFirst(warpBase) + WavePrefixSum(wanted);
    for (uint n = 0; n < wanted && first + n < chunkBound; n++)
        chunks[first + n] = uint2(inst, n * 64);
}

/// What tree `t`'s pointer hovers and pressed as of this frame's hit test: a hover or a press shows the frame it
/// happens, with no answer from the CPU.
Pointing pointingNow(uint t)
{
    Pointing p = pointings[((hitFrame & 1) ^ 1) * MostTrees + t];
    uint top = hits[t].x;
    uint under = (top >> 16) != 0 ? trees[t].bases.x + (top & 0xFFFF) + 1 : 0;
    if (under != p.hovered)
    {
        p.left = p.hovered;
        p.hovered = under;
        p.hoverAt = time;
    }
    if (trees[t].press.x != p.presses)
    {
        p.presses = trees[t].press.x;
        p.pressed = under;
        p.pressAt = time;
    }
    return p;
}

/// A row's paint state with its tree's pointing in it. Only rows that light (takesInput 2: buttons) hover.
uint4 pointed(uint4 paint, uint row, uint tree)
{
    if (tree >= MostTrees)
        return paint;
    Pointing p = pointingNow(tree);
    bool hovered = row + 1 == p.hovered, left = row + 1 == p.left;
    if ((hovered || left) && takesInput[row] == 2)
    {
        paint.y = hovered ? paint.y | StateHovered : paint.y & ~StateHovered;
        paint.z = asuint(p.hoverAt);
    }
    if (row + 1 == p.pressed && takesInput[row] == 2)
        paint.w = asuint(p.pressAt);
    return paint;
}

/// The renderer's pixel rect: floored and ceiled, then cut to the other.
float4 pixelCut(float4 pixels, float4 box)
{
    float4 snapped = float4(floor(box.xy), ceil(box.zw));
    return float4(max(pixels.xy, snapped.xy), min(pixels.zw, snapped.zw));
}
