import xanadu;

// The fan again, as a shape. mesh.Star<6> knows it has 13 corners and 12 triangles,
// so the draw takes its sizes from it, and each thread takes its own corner and
// triangle. Shapes sit like the SDF ones do, pixels from the middle, and turn, move,
// scale and colour the same way.
[MeshDraw(shade: look)]
mesh.Star<6> star()
{
    return mesh.Star<6>(120, 0.38).rotated(time * 0.5).coloured(colours.gold);
}

// i.local is the corner in the star's own space, before it was turned, so the shade
// can paint on the shape as it was made: brighter towards the middle.
float4 look(ItemInput i)
{
    float glow = 1.0 - 0.45 * saturate(length(i.local) / 120.0);
    return float4(i.colour.rgb * glow, 1.0);
}

void graph() { star(frame); }
