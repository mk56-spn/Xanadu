import xanadu;

// launch grid(5, 1) lays five cells across the rectangle and launches a copy in
// each, one meshlet a copy. c is the cell: its number, its middle and its size.
system star launch grid(5, 1) cell c each meshlet m (mesh.Star<6>)
{
    // Every other copy turns the other way, so the row stirs.
    float turn = time * (c.index % 2 == 0 ? 1.0 : -1.0);
    m = m.shaped(mesh.Star<6>(46, 0.4)
        .rotated(turn)
        .moved(c.middle)
        .coloured(colours.hue(float(c.index) / 5.0)));
    raster m

    each fragment ItemInput f
    {
        merge look(f) into frame;
    }
}

float4 look(ItemInput i)
{
    float glow = 1.0 - 0.6 * saturate(length(i.local) / 46.0);
    return float4(lerp(colours.white.rgb, i.colour.rgb, 1.0 - glow * 0.5), 1.0);
}
