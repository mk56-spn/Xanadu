// Smoke from every hearth: a dozen soft puffs a chimney, each rising from the pot, swelling and thinning as it climbs
// and leaning away downwind, the last fading as the first comes round again. Drawn after the light is worked out,
// blended over it and hidden behind whatever stands in front, so it never touches the G-buffer.

static const uint Puffs = 12;
static const float2 Wind = float2(0.8, 0.6);

/// The top of house `h`'s chimney pot, or w = 0 when it has no fire.
float4 chimneyTop(House h)
{
    uint chimney = ridgeAlongX(h) ? (h.door == 1 ? 0u : 1u) : (h.door == 3 ? 2u : 3u);
    if (h.style == Barn || h.style == Church || chimney == h.door)
        return float4(0);
    float2 inward = inwardOf(chimney);
    float2 wall = h.at - inward * (abs(inward.x) > 0.5 ? h.extent.x : h.extent.y);
    float2 at = wall + inward * 11;
    return float4(at.x, -(floorAlt(h) + wallHeight(h) + ridgeRise(h) + 46), at.y, 1);
}

uint smokeShows()
{
    if (copy >= plan.houses)
        return 0;
    float4 top = chimneyTop(houses[copy]);
    return top.w > 0 && inView(top.xyz - float3(0, 200, 0), 320, 7000) ? 1 : 0;
}

[MeshDraw(48, 24, shade: smokeLook, blend: mix, task: smokeShows, copies: MostHouses)]
MeshPart smoke(MeshPart m)
{
    House h = houses[copy];
    float4 top = chimneyTop(h);
    uint k = min(m.thread, 47u), puff = k / 4, c = k % 4;
    float age = frac(time * 0.07 + (float(puff) + random(float2(copy, puff)) * 0.6) / float(Puffs));
    float3 r = random3(float2(copy * 16 + puff, floor(time * 0.07 + float(puff) / float(Puffs))));
    float swirl = sin(age * 9 + r.x * TAU) * 14 * age;
    float2 drift = Wind * (age * age * 300 + age * 40) + float2(-Wind.y, Wind.x) * swirl;
    float3 centre = top.xyz + float3(drift.x, -age * 380 - 6, drift.y);
    float size = 8 + age * 56 + r.y * 10;
    Eye eye = eyeOn(boxSize);
    float3 toEye = normalize(eye.position - centre);
    float3 right = normalize(cross(float3(0, -1, 0), toEye));
    float3 up = cross(toEye, right);
    float2 corner = float2((c & 1) != 0 ? 1 : -1, (c & 2) != 0 ? 1 : -1);
    m.seen(centre + (right * corner.x + up * corner.y) * size, toEye, eye);
    float fade = smoothstep(0, 0.06, age) * pow(1 - age, 1.6);
    m.corner.colour = float4(corner, fade, r.z);
    uint t = min(m.thread, 23u), first = (t / 2) * 4;
    m.triangle = (t & 1) == 0 ? uint3(first, first + 1, first + 3) : uint3(first, first + 3, first + 2);
    return m;
}

float4 smokeLook(ItemInput i)
{
    float2 uv = i.colour.rg;
    float d = length(uv);
    if (d >= 1)
        discard;
    float lumpy = noise.perlin(uv * 2.2 + i.colour.a * 17 + time * 0.1);
    float a = (1 - smoothstep(0.25 + lumpy * 0.3, 1.0, d)) * i.colour.b * 0.8;
    Sky s = sky;
    // Lit from above by the sky, warmer on the sun's side; a little lamp warmth at night from the chimney's fire.
    float3 rgb = float3(0.3, 0.31, 0.34) * (s.ambient.rgb * 1.2 + s.light.rgb * 0.3 * (0.6 + 0.4 * (-uv.y * 0.5 + 0.5)));
    return float4(rgb, a);
}
