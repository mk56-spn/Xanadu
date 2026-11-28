import xanadu;

static const uint POINTS = 12;

// Thirteen corners: the middle, then twelve round it. Thirteen threads each place
// one, and twelve triangles fan out from the middle.
[MeshDraw(13, 12, shade: look)]
MeshPart fan(MeshPart m)
{
    uint k = m.thread;
    float2 size = m.corner.rest.size;

    // Corner 0 is the middle; corner k is on the rim. Every other rim point is
    // pulled in, so the rim is a star rather than a circle.
    float turn = float(k) * TAU / POINTS - TAU / 4.0;
    float reach = k % 2 == 1 ? 120.0 : 46.0;
    m.place(k == 0 ? float2(0.5) : float2(0.5) + reach * float2(cos(turn), sin(turn)) / size);

    // Triangle k is the middle and the rim corners either side of it, wrapping round.
    m.triangle = uint3(0, 1 + k, 1 + (k + 1) % POINTS);
    return m;
}

float4 look(ItemInput i) { return colours.gold; }

void graph() { fan(frame); }
