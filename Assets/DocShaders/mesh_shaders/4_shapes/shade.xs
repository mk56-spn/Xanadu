import xanadu;

// The fan again, as a shape. mesh.Star<6> knows it has 13 corners and 12 triangles,
// so the meshlet takes its sizes from it, and m.shape gives each thread its own
// corner and triangle. Shapes sit like the SDF ones do, pixels from the middle, and
// turn, move, scale and colour the same way.
system star each meshlet m (mesh.Star<6>)
{
    m.shape(mesh.Star<6>(120, 0.38).rotated(time * 0.5).coloured(colours.gold));
    raster m

    // f.local is the corner in the star's own space, before it was turned, so the
    // fragment can paint on the shape as it was made: brighter towards the middle.
    each fragment f
    {
        float glow = 1.0 - 0.45 * saturate(length(f.local) / 120.0);
        merge colour(f.colour.rgb * glow, 1.0) into frame;
    }
}
