import xanadu;

const uint COUNT = 400;

// One quad, drawn once for each i below COUNT. Nothing is remembered: where a dot
// is gets worked out from its number and the time.
system speck each i < COUNT
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);

        // age runs 0 → 1 and starts again, each dot from its own point in the loop.
        float age = frac(time * 0.5 + random(float2(i, 1)));
        float2 launch = float2(random(float2(i, 2)) * 260 - 130, -400 - 120 * random(float2(i, 3)));
        float2 place = float2(0, 100) + launch * age + float2(0, 440) * age * age;

        float2 offset = (v.uv - 0.5) * 8;
        v.position = v.rest.position + place + offset;
        v.local = offset;
        v.colour = colours.hsv(0.55 + 0.15 * random(float2(i, 4)), 0.6, 1);
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge look(f) into frame;
    }
}

float4 look(ItemInput i) { return float4(i.colour.rgb, Circle(4).filled(i.local, 1)); }
