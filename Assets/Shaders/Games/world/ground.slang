// The ground as built on: `bakeGround` levels each house's plot (dug on the high side, banked up on the low one), the
// town and the castle's yard, lays the roads along the land with their ramps up to the bridges, and paints `marks`.

/// How far `p` is outside the rectangle lo..hi (0 inside).
float outside(float2 p, float2 lo, float2 hi) => length(max(max(lo - p, p - hi), float2(0)));

/// The closest point to `p` on the segment a..b, as its fraction along it.
float along(float2 p, float2 a, float2 b)
{
    float2 ab = b - a;
    return saturate(dot(p - a, ab) / max(dot(ab, ab), 1e-3));
}

[Pass(256, over: MapTexels * MapTexels)]
void bakeGround(uint i)
{
    uint2 t = uint2(i % MapTexels, i / MapTexels);
    float2 xz = worldOf(t);
    float h = baseHeight[i];
    float4 m = float4(0);
    Plan p = plan;

    // Roads: level across, following the land along, ramped up to a bridge's deck at their ends.
    for (uint k = 0; k < p.roads; k++)
    {
        Road r = roads[k];
        if (r.kind == Span)
            continue;
        float2 lo = min(r.a, r.b) - r.width - 120, hi = max(r.a, r.b) + r.width + 120;
        if (any(xz < lo) || any(xz > hi))
            continue;
        float f = along(xz, r.a, r.b);
        float2 near = lerp(r.a, r.b, f);
        float d = distance(xz, near);
        float edge = r.width * 0.5;
        if (d > edge + 70)
            continue;
        float centre = baseAt(near);
        float span = distance(r.a, r.b);
        if (r.altA > -1e4)
            centre = lerp(r.altA, centre, smoothstep(0, 240, f * span));
        if (r.altB > -1e4)
            centre = lerp(r.altB, centre, smoothstep(0, 240, (1 - f) * span));
        h = lerp(h, centre, 1 - smoothstep(edge, edge + 70, d));
        float lane = 1 - smoothstep(edge - 10, edge + 4, d);
        if (r.kind == Street)
            m.g = max(m.g, lane);
        else
            m.r = max(m.r, lane);
    }

    // The town: one level for the square and the streets round it, cobbled.
    Place town = sites[Town];
    float fromTown = distance(xz, town.at);
    h = lerp(h, town.alt, 1 - smoothstep(760, 1000, fromTown));
    float2 inTown = abs(xz - town.at);
    m.g = max(m.g, (1 - smoothstep(330, 350, max(inTown.x, inTown.y))) + (1 - smoothstep(620, 700, fromTown)) * m.r);

    // The castle's yard and the small landmarks' footings.
    Place castle = sites[Castle];
    m.g = max(m.g, 1 - smoothstep(300, 330, distance(xz, castle.at)));
    uint footed[4] = { Tower, Windmill, Stones, Ruin };
    for (uint k = 0; k < 4; k++)
    {
        Place s = sites[footed[k]];
        float d = distance(xz, s.at);
        h = lerp(h, s.alt, 1 - smoothstep(s.radius, s.radius + 140, d));
        m.b = max(m.b, (1 - smoothstep(s.radius * 0.7, s.radius, d)) * 0.6);
    }

    // Each house's plot: dug or banked to its floor, a trodden yard round it.
    for (uint k = 0; k < p.houses; k++)
    {
        House o = houses[k];
        float beyond = outside(xz, o.at - o.extent - 30, o.at + o.extent + 30);
        if (beyond > 160)
            continue;
        h = lerp(h, o.alt - 4, 1 - smoothstep(0, 130, beyond));
        m.b = max(m.b, 1 - smoothstep(20, 110, beyond));
    }

    // The fields: the crop, for the ground's look and the grass.
    for (uint k = 0; k < p.fields; k++)
    {
        Field f = fields[k];
        if (outside(xz, f.lo, f.hi) < 1)
            m.a = (float(f.crop) + 1) / 8;
    }
    height[i] = h;
    marks[i] = packMarks(m);
}
