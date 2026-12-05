import xanadu;

// The fan again, as a shape. mesh.Star<6> knows it has 13 corners and 12 triangles,
// so the meshlet takes its sizes from it, and m.shaped gives each thread its own
// corner and triangle. Shapes sit like the SDF ones do, pixels from the middle, and
// turn, move, scale and colour the same way.
system star each meshlet m (mesh.Star<6>)
{
    m = m.shaped(mesh.Star<6>(120, 0.38).rotated(time * 0.5).coloured(colours.gold));
    raster m

    each fragment ItemInput f
    {
        merge look(f) into frame;
    }
}

// i.local is the corner in the star's own space, before it was turned, so the
// fragment can paint on the shape as it was made: brighter towards the middle.
float4 look(ItemInput i)
{
    float glow = 1.0 - 0.45 * saturate(length(i.local) / 120.0);
    return float4(i.colour.rgb * glow, 1.0);
}
