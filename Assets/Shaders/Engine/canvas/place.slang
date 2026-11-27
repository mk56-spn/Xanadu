// Two systems, as a transform is on the CPU: `compose` makes each row's local place from its components (position,
// group pose, turn, tweens) and its fade (reads positions, groupPoses, turns, tweenPoses, boxes, opacities; writes
// locals); `place` puts every row of a drawn tree in its tree's space, its ancestors' locals composed down from the
// top, their fades multiplied and the cuts the clipping ones give their children met (reads parents, locals, clips,
// boxes; writes worldPlaces, which resolve and hits read). Rendering/ForeignPlace.cs does the same on the CPU for the
// rows the stack can't draw: the two must compose alike.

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

/// A turn about the origin.
Affine turned(float radians)
{
    float c = cos(radians), s = sin(radians);
    return Affine(float4(c, s, -s, c), float2(0, 0));
}

/// Its tweens' pose: scaled and turned about `pivot`, then slid (TweenPose.Around).
Affine tweened(TweenPose pose, float2 pivot)
{
    float c = cos(pose.turnFade.x), s = sin(pose.turnFade.x);
    float2 x = float2(c, s) * pose.offsetScale.z;
    float2 y = float2(-s, c) * pose.offsetScale.w;
    return Affine(float4(x, y), pivot + pose.offsetScale.xy - (x * pivot.x + y * pivot.y));
}

/// Every row in its parent's space, from its components: slid, posed as its group, turned, then its tweens about its
/// box's centre (UiTransform.Local); its fade is its opacity times its tweens'. Waste rows too: cheaper than asking.
[Pass(over: rowCount)]
void compose(uint row)
{
    TweenPose tween = tweenPoses[row];
    float4 box = boxes[row];
    Place group = groupPoses[row];
    Affine local = Affine(float4(1, 0, 0, 1), positions[row])
        .then(Affine(group.basis, group.origin.xy))
        .then(turned(turns[row]))
        .then(tweened(tween, (box.xy + box.zw) * 0.5));
    Place at;
    at.basis = local.basis;
    at.origin = float4(local.origin, opacities[row] * tween.turnFade.y, 0);
    locals[row] = at;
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
        world = world.then(Affine(locals[a].basis, locals[a].origin.xy));
        alpha *= locals[a].origin.z;
        if (clips[a] != 0)
        {
            float4 own = world.bounds(boxes[a]);
            if ((flags & WorldCut) == 0)
                cut = own;
            else if (!cutInto(cut, own))
                flags |= WorldGone;
            flags |= WorldCut;
        }
    }

    world = world.then(Affine(locals[row].basis, locals[row].origin.xy));
    WorldPlace at;
    at.basis = world.basis;
    at.origin = float4(world.origin, alpha * locals[row].origin.z, 0);
    at.cut = cut;
    at.flags = uint4(flags, 0, 0, 0);
    worldPlaces[row] = at;
}
