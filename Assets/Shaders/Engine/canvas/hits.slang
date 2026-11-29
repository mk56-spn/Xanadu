// What the pointer is over, a row per tree, and where the pointer sits in each row (Docs/render-graph.md "UI layout
// and hits on the GPU"): combined into one pass so every row's world transform is inverted once instead of four times,
// and the winning hit packs ((rank + 1) << 16) | slot into hits[tree].x so no naming pass is needed.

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

/// Every row: takes the pointer into its own space once, writes PointerIn, and bids for its tree's topmost hit.
[System]
void hitAndPoint(Row row, World world, LaidBox box, Hidden gone, TakesInput input, Rank rank, Owner tree, out PointerIn pointing)
{
    float2 p = row.pointer();
    float2 size = max(box.size(), float2(1e-6, 1e-6));
    float2 x = world.place.basis.xy, y = world.place.basis.zw;
    float det = x.x * y.y - x.y * y.x;
    float2 localP, perX, perY;
    if (abs(det) < 1e-12)
    {
        localP = float2(1e30, 1e30);
        perX = float2(0, 0);
        perY = float2(0, 0);
    }
    else
    {
        float invDet = 1.0 / det;
        float2 d = p - world.place.origin;
        localP = float2(d.x * y.y - d.y * y.x, x.x * d.y - x.y * d.x) * invDet;
        perX = float2(y.y, -x.y) * (invDet / size);
        perY = float2(-y.x, x.x) * (invDet / size);
    }

    float2 at = (localP - box.min) / size;
    pointing.atAndPerX = float4(at, perX);
    pointing.perYAndCut = float4(perY, float(world.cut.state), gone != 0 ? 1 : 0);
    pointing.left = world.cut.rect;

    if (gone == 0 && input != 0 && tree < MostTrees && world.cut.keeps(p) && box.holds(localP))
    {
        uint slot = row.index - row.first;
        uint bid = ((min(rank, 0xFFFEu) + 1) << 16) | (slot & 0xFFFFu);
        InterlockedMax(hits[tree].x, bid);
    }
}
