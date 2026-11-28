// Where every row is: `compose` makes each row's place in its parent from its components, then `place` puts it in its
// tree, a level at a time from the top, as a transform system does on the CPU. Rendering/ForeignPlace.cs does the same
// on the CPU for the rows the stack can't draw: the two must agree.

/// Each row in its parent's space: slid, posed as its group, turned, then its tweens about its box's centre
/// (UiTransform.Local). Its fade is its own opacity times its tweens'.
[System]
void compose(LaidPosition at, LaidBox box, Turn turn, GroupPose group, TweenPose tween, Opacity opacity, out Local local)
{
    local.place = slid(at).then(group.affine()).then(turned(turn)).then(tween.around(box.centre()));
    local.fade = opacity * tween.fade();
}

/// Each row in its tree: its parent's place, then its own; faded by everything above it; cut to what its ancestors
/// leave, and, when it clips, cutting its children to its box too.
[System(downwards)]
void place([Parent] World above, Local local, LaidBox box, Clips clipping, out World world)
{
    world.place = above.place.then(local.place);
    world.fade = above.fade * local.fade;
    world.cut = above.inner;
    world.inner = clipping != 0 ? world.cut.meet(world.place.bounds(box)) : world.cut;
}

// ---- 2D places ---------------------------------------------------------------------------------------------------

/// A 2D place: two axes and an origin (Transform2D).
struct Affine
{
    float4 basis;
    float2 origin;

    __init() { basis = float4(1, 0, 0, 1); origin = float2(0, 0); }

    __init(float4 basis, float2 origin)
    {
        this.basis = basis;
        this.origin = origin;
    }

    float2 apply(float2 p) { return origin + basis.xy * p.x + basis.zw * p.y; }

    float2 turn(float2 v) { return basis.xy * v.x + basis.zw * v.y; }

    /// This, then `inner`: inner's points placed by inner, then by this (Transform2D's this * inner).
    Affine then(Affine inner) { return Affine(float4(turn(inner.basis.xy), turn(inner.basis.zw)), apply(inner.origin)); }

    /// `p` taken back into the space this places; far away when it squashes everything flat.
    float2 undo(float2 p)
    {
        float2 x = basis.xy, y = basis.zw;
        float det = x.x * y.y - x.y * y.x;
        if (abs(det) < 1e-12)
            return float2(1e30, 1e30);
        float2 d = p - origin;
        return float2(d.x * y.y - d.y * y.x, x.x * d.y - x.y * d.x) / det;
    }

    /// The rect (min x, y, max x, y) around a rect once placed.
    float4 bounds(float4 r)
    {
        float2 p0 = apply(r.xy), p1 = apply(float2(r.z, r.y)), p2 = apply(r.zw), p3 = apply(float2(r.x, r.w));
        return float4(min(min(p0, p1), min(p2, p3)), max(max(p0, p1), max(p2, p3)));
    }

    float4 bounds(Rectangle b) { return bounds(float4(b.min, b.max)); }
};

/// Slid to `at`.
Affine slid(float2 at) { return Affine(float4(1, 0, 0, 1), at); }

/// Turned about the origin.
Affine turned(float radians)
{
    float c = cos(radians), s = sin(radians);
    return Affine(float4(c, s, -s, c), float2(0, 0));
}
