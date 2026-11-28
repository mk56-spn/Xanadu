import xanadu;

static const uint POINTS = 12;

[MeshDraw(13, 12, shade: look)]
MeshPart fan(MeshPart m)
{
    uint k = m.thread;
    float2 size = m.corner.rest.size;
    float turn = float(k) * TAU / POINTS - TAU / 4.0;
    float reach = k % 2 == 1 ? 120.0 : 46.0;
    m.place(k == 0 ? float2(0.5) : float2(0.5) + reach * float2(cos(turn), sin(turn)) / size);

    // A corner carries a colour and a uv. The shade gets both blended across the triangle.
    m.corner.colour = k == 0 ? colours.white : float4(colours.hue(float(k) / POINTS).rgb, 1.0);
    m.triangle = uint3(0, 1 + k, 1 + (k + 1) % POINTS);
    return m;
}

float4 look(ItemInput i)
{
    // i.colour is the corners' colours mixed over this pixel: the shade is a [Draw]'s.
    // i.uv is where at() put the corner, so shapes can be painted on the mesh too.
    float glow = 1.0 - 0.45 * saturate(length(i.uv - 0.5) * 2.0);
    return float4(i.colour.rgb * glow, 1.0);
}

void graph() { fan(frame); }
