// Draws with copies. `place` puts a ring of dots in `dots` and counts the ones lit this beat into
// `lit`, on the GPU; `dot` is drawn once per lit dot, the count read straight from `lit` (an
// indirect draw: it never comes back to the CPU). `spoke` is drawn `spokeCount` times, a count
// the CPU knows. Each copy sees its number as n.
import xanadu;

const uint MOST = 64;

struct Dot
{
    float2 at;      // pixels from the item's centre
    float hue;
    float size;
};

list Dot dots[MOST];
resource uint lit;

/// How many of the ring's dots there are.
uniform int ring = 40;
/// Spokes from the centre, a count the CPU hands the draw.
uniform int spokeCount = 12;

/// One thread: the dots lit this beat, packed at the front, and how many.
system place once writes dots, lit
{
    uint count = 0;
    for (uint k = 0; k < min(uint(ring), MOST); k++)
    {
        // Each beat lights a different half of them.
        if (random(float2(k, floor(beat))) < 0.5)
            continue;
        float a = k * TAU / max(ring, 1) + time * 0.2;
        Dot d;
        d.at = float2(cos(a), sin(a)) * 150;
        d.hue = float(k) / max(ring, 1);
        d.size = 18 + 10 * beats.pulse();
        dots[count++] = d;
    }
    lit = count;
}

system spoke each n < spokeCount
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);
        float a = n * TAU / max(spokeCount, 1) - time * 0.1;
        float2 along = float2(cos(a), sin(a)), side = float2(-along.y, along.x);
        v.position = v.rest.position + along * (40 + v.uv.x * 180) + side * (v.uv.y - 0.5) * 6;
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge float4(1, 1, 1, 0.35) into frame;
    }
}

system dot each n < lit reads dots, lit
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);
        Dot d = dots[n];
        v.position = v.rest.position + d.at + (v.uv - 0.5) * d.size * 2;
        v.local = (v.uv - 0.5) * d.size * 2;
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        Dot d = dots[n];
        merge float4(colours.hsv(d.hue, 0.7, 1).rgb, Circle(d.size).filled(f.local, 1)) into frame;
    }
}
