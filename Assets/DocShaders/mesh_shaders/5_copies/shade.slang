import xanadu;

// each: grid(5, 1) lays five cells across the rectangle and draws a copy in each,
// one workgroup a copy. c is the cell: its number, its middle and its size.
[MeshDraw(each: grid(5, 1), shade: look)]
mesh.Star<6> star(Cell c)
{
    // Every other copy turns the other way, so the row stirs.
    float turn = time * (c.index % 2 == 0 ? 1.0 : -1.0);
    return mesh.Star<6>(46, 0.4)
        .rotated(turn)
        .moved(c.middle)
        .coloured(colours.hue(float(c.index) / 5.0));
}

float4 look(ItemInput i)
{
    float glow = 1.0 - 0.6 * saturate(length(i.local) / 46.0);
    return float4(lerp(colours.white.rgb, i.colour.rgb, 1.0 - glow * 0.5), 1.0);
}

void graph() { star(frame); }
