// Where each tower stands in the world, every frame from its laid size: along a spiral round where you start, a slot
// each, most upright on the floor facing the middle, some hung overhead and tipped down at you like signs, some laid
// flat on the floor like mats. A tower wider than its slot is shrunk to fit. Everything that puts a row in the world
// (materials.xs's quads, hit.xs's aim) goes through its tower's `Placed`.

const float Slot = 1800;        // spiral length a tower takes
const float Inner = 2500;       // where the spiral starts, from the middle
const float RingGap = 2200;     // between one turn of it and the next

/// A tower's frame in the world: its top left corner and how much it is shrunk (w), which ways its x and y go and which
/// way it faces (the way its rows stand out), and where its top left is in the tree's own space.
struct Placed
{
    float4 origin;
    float4 right;
    float4 down;
    float4 out;
    float4 topLeft;
};

const uint MostPages = MostNodes / 32 + MostTowers;

list Placed placed[MostTowers];
list uint visPageCount[Looks];
list uint2 visPages[Looks * MostPages];

/// One thread: clears visible meshlet page counts before placeTowers culls the spiral.
system clearPages after walk once
{
    for (uint m = 0; m < Looks; m++)
        visPageCount[m] = 0;
}

/// A thread a tower: its frame, from where its slot falls on the spiral and how it was laid out this frame,
/// plus conservative frustum culling into per-material meshlet page lists.
system placeTowers after clearPages each t in towerCullPages groups of 64
{
    if (t >= census[1])
        return;
    uint top = towerStart[t];
    Rectangle box = laidBoxes[top];
    float2 size = box.size();
    float scale = min(1, Slot * 0.85 / max(size.x, 1));
    float2 standing = size * scale;

    // The slot's middle along an Archimedean spiral (r = Inner + b θ, its length near enough Inner θ + b θ² / 2).
    float b = RingGap / 6.2831853, along = (float(t) + 0.5) * Slot;
    float turned = (-Inner + sqrt(Inner * Inner + 2 * b * along)) / b;
    float r = Inner + b * turned;
    float3 at = float3(cos(turned) * r, 0, sin(turned) * r);
    float3 inward = float3(-cos(turned), 0, -sin(turned));

    float3 out, down;
    float3 middle;
    uint how = rolled(t, 20, 10);
    if (how < 6)
    {
        // Upright, its foot on the floor (y is down).
        out = inward;
        down = float3(0, 1, 0);
        middle = at - float3(0, standing.y * 0.5, 0);
    }
    else if (how < 8)
    {
        // Hung overhead, tipped to face down at the middle.
        float tip = 0.3 + 0.35 * random(uint3(uint(max(seed, 0)) + 1u, t, 21));
        float c = cos(tip), s = sin(tip);
        out = inward * c + float3(0, 1, 0) * s;
        down = float3(0, 1, 0) * c - inward * s;
        middle = at - float3(0, 700 + float(rolled(t, 22, 900)) + standing.y * 0.5, 0);
    }
    else
    {
        // Flat on the floor, facing up, reading from the middle.
        out = float3(0, -1, 0);
        down = inward;
        middle = at - float3(0, 1, 0);
    }
    float3 right = cross(out, down);
    Placed p;
    p.origin = float4(middle - right * standing.x * 0.5 - down * standing.y * 0.5, scale);
    p.right = float4(right, 0);
    p.down = float4(down, 0);
    p.out = float4(out, 0);
    p.topLeft = float4(worlds[top].world().place.apply(box.min), 0, 0);
    placed[t] = p;

    // Conservative 8-corner frustum test of the tower's 3D bounding box.
    float2 screenSize = view[0].size;
    Eye eye = eyeOn(screenSize);
    float slopeX = (screenSize.x * 0.5 / eye.focal) * 1.15;
    float slopeY = (screenSize.y * 0.5 / eye.focal) * 1.15;
    float3 o = p.origin.xyz;
    float3 rx = right * standing.x;
    float3 dy = down * standing.y;
    float3 oz = out * (float(branches[t].y + 2) * max(rise, 0.25));
    uint outMask = 0x1Fu;
    for (uint ci = 0; ci < 8 && outMask != 0; ci++)
    {
        float3 c = o + ((ci & 1) != 0 ? rx : float3(0)) + ((ci & 2) != 0 ? dy : float3(0)) + ((ci & 4) != 0 ? oz : float3(0));
        float3 v = eye.viewed(c);
        uint m = 0;
        if (v.z <= 1.0) m |= 1;
        if (v.x < -slopeX * v.z) m |= 2;
        if (v.x >  slopeX * v.z) m |= 4;
        if (v.y < -slopeY * v.z) m |= 8;
        if (v.y >  slopeY * v.z) m |= 16;
        outMask &= m;
    }
    if (outMask != 0)
        return;

    for (uint m = 0; m < Looks; m++)
    {
        uint2 rng = towerLooks[t * Looks + m];
        if (rng.y == 0)
            continue;
        uint pages = (rng.y + Each - 1) / Each;
        uint slot;
        InterlockedAdd(visPageCount[m], pages, slot);
        for (uint pg = 0; pg < pages; pg++)
        {
            if (slot + pg < MostPages)
                visPages[m * MostPages + slot + pg] = uint2(rng.x + pg * Each, min(Each, rng.y - pg * Each));
        }
    }
}

/// Point `p` of the tree's own space, `depth` levels out of its tower `t`'s face, in the world.
float3 inWorld(uint t, float2 p, uint depth)
{
    Placed s = placed[t];
    float2 local = (p - s.topLeft.xy) * s.origin.w;
    return s.origin.xyz + s.right.xyz * local.x + s.down.xyz * local.y + s.out.xyz * float(depth) * max(rise, 0.25);
}
