import xanadu;

static const uint POINTS = 12;

// copies: 5 draws the same workgroup five times; copy says which. Each gets the
// whole rectangle, so lay them out across it.
[MeshDraw(13, 12, shade: look, copies: 5)]
MeshPart fan(MeshPart m)
{
    uint k = m.thread;
    float2 size = m.corner.rest.size;
    float2 middle = float2((copy + 0.5) / 5.0, 0.5);

    // Every other copy turns the other way, so the row stirs.
    float turn = time * (copy % 2 == 0 ? 1.0 : -1.0) + float(k) * TAU / POINTS;
    float reach = k % 2 == 1 ? 46.0 : 18.0;
    m.at(k == 0 ? middle : middle + reach * float2(cos(turn), sin(turn)) / size);
    m.corner.colour = k == 0 ? colours.white : float4(colours.hue(float(copy) / 5.0).rgb, 1.0);
    m.triangle = uint3(0, 1 + k, 1 + (k + 1) % POINTS);
    return m;
}

float4 look(ItemInput i) { return i.colour; }

void graph() { fan(frame); }
