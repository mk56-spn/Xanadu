// What the ground looks like: dry meadow in drifts of olive, green and straw; dirt roads with wheel ruts; cobbles in
// the town; trodden yards; the crops of the fields in rows; mud and gravel along the river; bare rock on the steep and
// snow on the peaks. Muted on purpose: the colour comes from the light.

/// Smooth noise 0..1 over the ground, `size` units a lump.
float lumps(float2 uv, float size, float salt) => noise.value(float3(uv / size, salt));

/// The meadow's grass colour at `xz`: drifts of olive, green and dry straw, never one flat green.
float3 meadowTint(float2 xz)
{
    float a = lumps(xz, 520, 21), b = lumps(xz + 900, 340, 22), c = lumps(xz - 400, 110, 23);
    float3 olive = float3(0.25, 0.29, 0.11), green = float3(0.17, 0.27, 0.08);
    float3 straw = float3(0.46, 0.40, 0.21), hay = float3(0.38, 0.35, 0.16);
    float3 live = lerp(olive, green, smoothstep(0.35, 0.7, a));
    float3 dry = lerp(hay, straw, smoothstep(0.4, 0.7, c));
    return lerp(live, dry, smoothstep(0.42, 0.68, b));
}

/// The crop on field `crop` at `xz`, rows running along x or z: colour and how deep the furrow is.
float3 cropTint(uint crop, float2 xz, float across, out float furrow)
{
    float row = across > 0.5 ? xz.x : xz.y;
    float wave = sin(row / 9 * TAU) * 0.5 + 0.5;
    furrow = wave;
    float mottle = lumps(xz, 60, 31) * 0.3 + 0.85;
    switch (crop)
    {
        case Wheat: return lerp(float3(0.50, 0.40, 0.18), float3(0.66, 0.53, 0.26), wave) * mottle;
        case Ploughed: return lerp(float3(0.16, 0.11, 0.08), float3(0.30, 0.22, 0.15), wave) * mottle;
        case Greens: return lerp(float3(0.20, 0.17, 0.10), float3(0.17, 0.30, 0.09), smoothstep(0.3, 0.7, wave)) * mottle;
        default: return lerp(float3(0.40, 0.34, 0.19), float3(0.56, 0.48, 0.28), wave) * mottle;
    }
}

/// Cobbles: rounded stones in dark joints, a little sunk where cart wheels run.
float3 cobbles(float2 xz, out float joint)
{
    Site stone = pattern.cells(xz, 7.5, 0.75, 0);
    joint = 1 - smoothstep(0.3, 1.3, stone.edge);
    float3 tone = lerp(float3(0.31, 0.30, 0.28), float3(0.40, 0.37, 0.33), random(stone.id)) * (0.9 + 0.2 * noise.perlin(xz / 2));
    return lerp(tone, float3(0.17, 0.16, 0.14), joint * 0.8);
}

/// Terrain ground: the G-buffer at the pixels showing it.
[Pixels]
void soilMat(ItemInput i, Canvas canvas)
{
    TilePixel tp = tiles.pixel<SoilMat>(canvas);
    if (!tp.inside)
        return;
    VisPoint p = seen().at(tp.pixel, eyeOn(canvas.size), tp.centred).on<SoilMat>(clusters);
    if (!p.found)
        return;
    float3 w = p.position;
    float2 xz = w.xz;
    float alt = -w.y;
    float3 n = normalize(p.normal);
    float4 m = marksAt(xz);
    float flat = saturate(-n.y);
    float steep = 1 - smoothstep(0.42, 0.62, flat);
    // Fine detail fades out with distance, where it would only shimmer.
    float fine = 1 - smoothstep(1200, 3600, distance(w, eyeOn(float2(1)).position));
    float bankUp = (1 - smoothstep(0.6, 0.84, flat)) * (1 - steep);

    // Grass and wildflower specks.
    float3 c = meadowTint(xz) * (0.85 + 0.3 * noise.perlin(xz / 7));
    if (fine > 0 && m.a < 0.05 && m.r < 0.05)
    {
        Site bloom = pattern.cells(xz, 4, 0.9, 3);
        float specks = fine * step(0.975, random(bloom.id)) * smoothstep(0.6, 1.4, bloom.edge);
        c = lerp(c, colours.oklch(0.82, 0.12, random(bloom.id + 4)).rgb * 0.7, specks * 0.6);
    }
    float shine = 6;
    float bump = 0.35;

    // The fields.
    if (m.a > 0.05)
    {
        uint crop = uint(round(m.a * 8 - 1));
        float across = 0;
        for (uint k = 0; k < plan.fields; k++)
            if (all(xz >= fields[k].lo) && all(xz <= fields[k].hi))
                across = float(fields[k].across);
        float furrow;
        c = cropTint(crop, xz, across, furrow);
        bump = 0.5;
    }
    // Trodden yards, then the roads: dirt with two ruts and stones in it.
    float3 dirt = lerp(float3(0.30, 0.24, 0.17), float3(0.40, 0.33, 0.23), lumps(xz, 24, 41)) * (0.9 + 0.2 * noise.perlin(xz / 3));
    c = lerp(c, lerp(c, dirt, 0.8), smoothstep(0.1, 0.9, m.b));
    float pebble = 0;
    if (m.r > 0.05 && fine > 0)
    {
        Site grit = pattern.cells(xz, 2.2, 0.9, 5);
        pebble = step(0.86, random(grit.id)) * smoothstep(0.3, 1.0, grit.edge);
    }
    c = lerp(c, lerp(dirt * (1 - 0.35 * lumps(xz, 6, 42)), float3(0.45, 0.42, 0.37), pebble * 0.5), smoothstep(0.05, 0.6, m.r));
    if (m.g > 0.05)
    {
        float joint;
        float3 stone = cobbles(xz, joint);
        c = lerp(c, stone, smoothstep(0.1, 0.6, m.g));
        bump = lerp(bump, 0.6, m.g);
        shine = lerp(shine, 26, m.g);
    }

    // Mud and gravel where the river licks the bank; rock on the steep; snow up high.
    float bankSide = fromRiver(xz);
    float wet = 1 - smoothstep(-10, 60, bankSide);
    c = lerp(c, lerp(float3(0.22, 0.20, 0.16), float3(0.40, 0.38, 0.33), smoothstep(0.45, 0.75, noise.perlin(xz / 5) * 0.5 + 0.5)) * (1 - wet * 0.3), smoothstep(110, 30, bankSide));
    shine = lerp(shine, 60, wet);
    // Rock read across the face it is on, so cliffs show their strata instead of stretched noise.
    float2 face = abs(n.x) > abs(n.z) ? float2(xz.y, alt) : float2(xz.x, alt);
    float2 rockUv = flat > 0.75 ? xz : face;
    float rocky = saturate(steep + smoothstep(2300, 2700, alt) * 0.7);
    if (rocky > 0.01)
    {
        float strata = lerp(0.5, noise.fbm(float2(rockUv.x / 90, alt / 14 + noise.perlin(rockUv / 50) * 1.5), 3), 0.35 + 0.65 * fine);
        float3 rock = lerp(float3(0.17, 0.165, 0.15), float3(0.34, 0.32, 0.28), strata) * (0.75 + 0.4 * lerp(0.5, noise.fbm(rockUv / 26, 3), fine));
        c = lerp(c, rock, rocky);
    }
    // Banks too steep for the turf to close over: earth showing through the grass in tufts.
    if (bankUp > 0.01)
    {
        float3 earth = lerp(float3(0.24, 0.19, 0.13), float3(0.33, 0.27, 0.18), lumps(rockUv, 14, 43));
        c = lerp(c, earth, bankUp * smoothstep(0.35, 0.65, noise.fbm(rockUv / 18, 3) + bankUp * 0.3) * (1 - m.g) * (1 - rocky));
    }
    float snow = alt > 2150 ? smoothstep(2500, 2850, alt + noise.fbm(xz / 400, 3) * 300) * smoothstep(0.55, 0.8, flat) : 0;
    c = lerp(c, float3(0.82, 0.84, 0.88), snow);
    shine = lerp(shine, 40, snow);

    // Fine relief for the light: lumps of turf, cobble crowns, rock grain.
    float2 e = float2(1.5, 0);
    float h0 = noise.perlin(rockUv / 9), hx = noise.perlin((rockUv + e.xy) / 9), hz = noise.perlin((rockUv + e.yx) / 9);
    n = normalize(n + float3(hx - h0, 0, hz - h0) * (bump * 0.8 + rocky * 1.2));

    gAlbedo[tp.pixel] = float4(c, shine);
    gNormal[tp.pixel] = float4(n, 0);
    gWorld[tp.pixel] = float4(w, 1);
}
