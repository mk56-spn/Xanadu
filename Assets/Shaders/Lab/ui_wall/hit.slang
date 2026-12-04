// Hit-testing, every frame, as the canvas does it (ui.layout's rowHolds, the test hitLarge makes): a thread a row over
// every row. The rows stand in the world (plaza.slang), so each first meets the aim (the pointer, or the middle of the
// view with the mouse taken) in its own plane, `rise` a level out of its tower's face, and is tested there. The nearest
// along the aim wins: hitWall keeps the least distance, hitNearest finds the row at it. look.slang lights it.

struct Aim
{
    float3 from;
    float3 way;
    float2 pixel;           // where on the view it aims, in the view's own pixels (look.slang puts the dot there)
};

[Size(1)] List<Aim> aim;
/// This frame's hit: the least distance along the aim (a float's bits), then the row at it (~0: nothing).
[Size(2)] List<uint> picked;

static const uint Nowhere = 0x7F800000;   // infinity's bits

/// One thread: where the aim starts and which way it goes; nothing hit yet.
[Pass(1, groups: 1)]
void aimAt(uint i)
{
    Screen s = view[0];
    float2 pixel = cursor.captured ? s.size * 0.5 : s.at;
    // A held slider takes the pointer with the mouse taken: the mouse moves the dot along it (touch.slang).
    Grab g = grab;
    if (g.active != 0)
    {
        if (cursor.captured && g.kind == Meter)
            g.pixel = clamp(g.pixel + cursor.moved / s.scale, float2(0), s.size);
        else if (!cursor.captured)
            g.pixel = s.at;
        pixel = cursor.captured && g.kind != Meter ? pixel : g.pixel;
        grab = g;
    }
    Eye eye = eyeOn(s.size);
    aim[0] = { eye.position, lookingThrough(pixel, s.size, eye), pixel };
    picked[0] = Nowhere;
    picked[1] = ~0u;
}

/// Where aim `a` crosses row `r`'s plane, in the tree's own space (inWorld undone), and how far along it (`t`, not
/// positive when it doesn't).
float2 crossing(Aim a, uint r, out float t)
{
    Shows v = shows[r];
    Placed s = placed[v.tower];
    float3 face = inWorld(v.tower, s.topLeft.xy, v.depth);
    float facing = dot(a.way, s.out.xyz);
    t = abs(facing) < 1e-6 ? -1 : dot(face - a.from, s.out.xyz) / facing;
    float3 off = a.from + a.way * t - face;
    return s.topLeft.xy + float2(dot(off, s.right.xyz), dot(off, s.down.xyz)) / s.origin.w;
}

/// How far along the aim it meets row `r` (Nowhere's float when it doesn't).
float distanceTo(uint r)
{
    if (r == 0 || r >= census[0])
        return asfloat(Nowhere);
    float t;
    float2 p = crossing(aim[0], r, t);
    if (!(t > 0))
        return asfloat(Nowhere);
    return rowHolds(wallRows(), r, p) ? t : asfloat(Nowhere);
}

/// A thread a row: the least distance the aim meets any row at (positive floats order as their bits).
[Pass(over: MostNodes)]
void hitWall(uint r)
{
    uint d = asuint(distanceTo(r));
    if (d < Nowhere)
        InterlockedMin(picked[0], d);
}

/// A thread a row: the one met at that distance.
[Pass(over: MostNodes)]
void hitNearest(uint r)
{
    if (picked[0] < Nowhere && asuint(distanceTo(r)) == picked[0])
        picked[1] = r;
}

/// The row hit this frame, or ~0.
uint pickedRow() => picked[1];
