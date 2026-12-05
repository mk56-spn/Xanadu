// Each shown particle a copy of a quad round it, stretched along
// its velocity and reaching past it for the glow. The look is the lab's GLOW: a capsule round
// the particle's spine (a circle when still), a soft core and a halo past it, faded by the
// colour's alpha.
import xanadu;

// Size at birth and at death, in pixels, and how far a moving one stretches (seconds of travel).
uniform float2 size = float2(5, 2);
uniform float stretch = 0.01;
uniform colour born = colour(0.5, 0.8, 1, 1);
uniform colour dies = colour(0.1, 0.3, 1, 0);

/// How far through its life it is, 0..1.
float lived(Particle p) => particles.lived(p.age, p.life);

/// Its radius now, and half the length its velocity stretches it to.
float2 extent(Particle p)
{
    return float2(length(p.velocity) * stretch * 0.5, max(lerp(size.x, size.y, lived(p)) * 0.5, 0.5));
}

system particle each entity n (in Particle p) in shown
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);
        float2 e = extent(p);
        float speed = length(p.velocity);
        float2 along = speed > 1e-3 ? p.velocity / speed : float2(1, 0);
        // Glows reach past the core.
        float glow = e.y * 2.5;
        float2 at = (v.uv * 2 - 1) * float2(e.x + glow, glow);
        v.position = v.rest.position + p.position + along * at.x + float2(-along.y, along.x) * at.y;
        v.local = at;
        colour c = lerp(born, dies, lived(p)).hueShifted(p.hue);
        v.colour = c;
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge particleLook(f, p) into frame;
    }
}

float4 particleLook(ItemInput i, Particle p)
{
    float2 e = extent(p);
    float r = e.y;
    float2 q = float2(i.local.x - clamp(i.local.x, -e.x, e.x), i.local.y);
    float d = length(q) - r;
    float a = saturate(sdf.filled(d + r * 0.5, 1.5) * 0.8 + sdf.haloed(d + r, r * 2.5, 2.5));
    return float4(i.colour.rgb, i.colour.a * a);
}
