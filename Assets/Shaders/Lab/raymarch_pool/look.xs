// Each sphere a copy of a quad: The exact box its outline takes on screen, grown by BLEND (a
// melt bends the surface that far out), at its depth, so nearer spheres draw over farther.
// A box, not a tighter octagon: the corners it wastes are rays that miss the sphere, which
// shade discards after one test, while an octagon's eight inner edges shade the costly
// middle twice along each edge (2 × 2 pixel quads). Measured 2026-11-24: the box is faster.
import xanadu;

system sphere each row k (in Sphere s) in spheres
{
    ItemVertex corner(uint c)
    {
        ItemVertex v = item.corner(c);
        Ball reach = Ball(s.ball).grown(BLEND);
        float2 at = camera().outlined(reach).at(v.uv);
        v.position = v.rest.position + at;
        // The screen point travels to the fragment, which builds its ray from it.
        v.local = at;
        v.depth = camera().depth(reach);
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge sphereLook(f, s) into frame;
    }
}

// The ray through this pixel, marched only through this sphere (grown by BLEND),
// against it and the spheres it melts into. Outside it, the surface is another sphere's
// to draw, in its own quad: a ray that misses it draws nothing, at once.

// Show each sphere's quad faintly, to see what the pixels cost.
uniform bool show_quads;

/// This sphere and the ones it melts into, melted: distance, normal and colour together.
struct Cloud : IField
{
    Sphere drawn;
    Sample sampled(float3 p)
    {
        Melt melt = Melt(BLEND);
        melt.add(Ball(drawn.ball), p, hueOf(drawn.index));
        for (uint k = 0; k < drawn.melts; k++)
            melt.add(Ball(drawn.near[k]), p, hueOf(drawn.ids[k]));
        return melt.sample;
    }
};

float4 sphereLook(ItemInput i, Sphere s)
{
    colour miss = show_quads ? colour(1, 1, 1, 0.06) : colours.transparent;
    Ray ray = camera().ray(i.local);
    Span inside = Ball(s.ball).grown(BLEND).entered(ray);
    if (inside.missed)
        return miss;
    Cloud cloud = { s };
    Hit hit = ray.marched(cloud, inside);
    return hit.found ? hit.lit(camera()) : miss;
}
