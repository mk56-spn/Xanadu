import xanadu;

const uint POINTS = 12;

system fan each meshlet m (13 corners, 12 triangles)
{
    uint k = m.thread;
    float2 size = m.corner.rest.size;
    float turn = float(k) * TAU / POINTS - TAU / 4.0;
    float reach = k % 2 == 1 ? 120.0 : 46.0;
    m.place(k == 0 ? float2(0.5) : float2(0.5) + reach * float2(cos(turn), sin(turn)) / size);

    // A corner carries a colour and a uv. The fragment gets both blended across the triangle.
    m.corner.colour = k == 0 ? colours.white : float4(colours.hue(float(k) / POINTS).rgb, 1.0);
    m.triangle = uint3(0, 1 + k, 1 + (k + 1) % POINTS);
    raster m

    each fragment ItemInput f
    {
        merge look(f) into frame;
    }
}

float4 look(ItemInput i)
{
    // i.colour is the corners' colours mixed over this pixel by the rasterizer.
    // i.uv is where place() put the corner, so shapes can be painted on the mesh too.
    float glow = 1.0 - 0.45 * saturate(length(i.uv - 0.5) * 2.0);
    return float4(i.colour.rgb * glow, 1.0);
}
