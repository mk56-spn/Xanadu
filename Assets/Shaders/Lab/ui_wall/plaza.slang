// Where each tower stands in the world, every frame from its laid size: along a spiral round where you start, a slot
// each, most upright on the floor facing the middle, some hung overhead and tipped down at you like signs, some laid
// flat on the floor like mats. A tower wider than its slot is shrunk to fit. Everything that puts a row in the world
// (materials.slang's quads, hit.slang's aim) goes through its tower's `Placed`.

static const float Slot = 1800;        // spiral length a tower takes
static const float Inner = 2500;       // where the spiral starts, from the middle
static const float RingGap = 2200;     // between one turn of it and the next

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

[Size(MostTowers)] List<Placed> placed;

/// A thread a tower: its frame, from where its slot falls on the spiral and how it was laid out this frame.
[Pass(64, over: MostTowers)]
void placeTowers(uint t)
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
}

/// Point `p` of the tree's own space, `depth` levels out of its tower `t`'s face, in the world.
float3 inWorld(uint t, float2 p, uint depth)
{
    Placed s = placed[t];
    float2 local = (p - s.topLeft.xy) * s.origin.w;
    return s.origin.xyz + s.right.xyz * local.x + s.down.xyz * local.y + s.out.xyz * float(depth) * max(rise, 0.25);
}
