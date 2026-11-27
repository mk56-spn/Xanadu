// The place system: every row of a drawn tree placed in its tree's space by its ancestors, as the CPU walk did: their
// places composed down from the top, their fades multiplied, and the cuts the clipping ones give their children met.
// Reads parents, places, fades, cuts and rowTags; writes worldPlaces, which resolve and hits read.

/// A 2D place: two axes and an origin (Transform2D).
struct Affine
{
    float4 basis;
    float2 origin;

    __init(float4 basis, float2 origin)
    {
        this.basis = basis;
        this.origin = origin;
    }

    float2 apply(float2 p) { return origin + basis.xy * p.x + basis.zw * p.y; }

    float2 turn(float2 v) { return basis.xy * v.x + basis.zw * v.y; }

    /// This, then `inner`: inner's points placed by inner, then by this (Transform2D's this * inner).
    Affine then(Affine inner) { return Affine(float4(turn(inner.basis.xy), turn(inner.basis.zw)), apply(inner.origin)); }

    /// The box around a rect (min x, y, max x, y) once placed.
    float4 bounds(float4 r)
    {
        float2 p0 = apply(r.xy), p1 = apply(float2(r.z, r.y)), p2 = apply(r.zw), p3 = apply(float2(r.x, r.w));
        return float4(min(min(p0, p1), min(p2, p3)), max(max(p0, p1), max(p2, p3)));
    }
};

/// Rect2.Intersection: false unless they overlap with room to spare.
bool cutInto(inout float4 a, float4 b)
{
    if (!(a.x < b.z && b.x < a.z && a.y < b.w && b.y < a.w))
        return false;
    a = float4(max(a.xy, b.xy), min(a.zw, b.zw));
    return true;
}

/// The renderer's pixel rect: floored and ceiled, then cut to the other.
float4 pixelCut(float4 pixels, float4 box)
{
    float4 snapped = float4(floor(box.xy), ceil(box.zw));
    return float4(max(pixels.xy, snapped.xy), min(pixels.zw, snapped.zw));
}

static const uint MaxDepth = 64;

/// The row's tree, when it is drawn this frame and the row is one of its own (not waste of an older range).
bool drawnRow(uint row, out TreeMount tree)
{
    tree = trees[0];
    uint t = owners[row];
    if (t >= treeCount)
        return false;
    tree = trees[t];
    return tree.more.z != 0 && row >= tree.bases.x && row < tree.bases.x + tree.more.w;
}

[Pass(over: rowCount)]
void place(uint row)
{
    TreeMount tree;
    if (!drawnRow(row, tree))
        return;

    uint first = tree.bases.x;
    uint chain[MaxDepth];
    uint depth = 0;
    uint p = parents[row];
    while (p != NoParent && depth < MaxDepth)
    {
        chain[depth++] = p;
        p = parents[first + p];
    }

    Affine world = Affine(float4(1, 0, 0, 1), float2(0, 0));
    float alpha = 1;
    uint flags = 0;
    float4 cut = float4(0, 0, 0, 0);
    for (int k = int(depth) - 1; k >= 0; k--)
    {
        uint a = first + chain[k];
        world = world.then(Affine(places[a].basis, places[a].origin.xy));
        alpha *= fades[a];
        if ((rowTags[a] & RowClips) != 0)
        {
            float4 own = world.bounds(cuts[a]);
            if ((flags & WorldCut) == 0)
                cut = own;
            else if (!cutInto(cut, own))
                flags |= WorldGone;
            flags |= WorldCut;
        }
    }

    world = world.then(Affine(places[row].basis, places[row].origin.xy));
    WorldPlace at;
    at.basis = world.basis;
    at.origin = float4(world.origin, alpha * fades[row], 0);
    at.cut = cut;
    at.flags = uint4(flags, 0, 0, 0);
    worldPlaces[row] = at;
}
