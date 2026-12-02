// What the arena's boxes are made of: an albedo, a shininess and how much each glows, from the world point and the
// way the face looks. No textures: every look is worked out from where it is.

/// The two world axes a face of normal `n` runs along: its own uv.
float2 faceUv(float3 p, float3 n)
{
    float3 a = abs(n);
    return a.y > 0.5 ? p.xz : a.x > 0.5 ? p.zy : p.xy;
}

float grout(float2 at, float width) => 1 - smoothstep(0, width, min(min(at.x, 1 - at.x), min(at.y, 1 - at.y)));

/// Smooth noise 0..1 over the face, `size` units a lump.
float lumps(float2 uv, float size, float salt) => noise.value(float3(uv / size, salt));

/// The meadow's grass at ground point `xz`: drifts of lush, teal, golden and dry grass, so a field is never one green.
float3 meadowTint(float2 xz)
{
    float a = lumps(xz, 260, 21), b = lumps(xz + 900, 190, 22), c = lumps(xz - 400, 90, 23);
    float3 lush = float3(0.14, 0.40, 0.08), teal = float3(0.06, 0.33, 0.20);
    float3 gold = float3(0.46, 0.50, 0.10), straw = float3(0.56, 0.44, 0.20);
    float3 green = lerp(lush, teal, smoothstep(0.35, 0.65, a));
    float3 dry = lerp(gold, straw, smoothstep(0.4, 0.7, c));
    return lerp(green, dry, smoothstep(0.5, 0.62, b));
}

/// Albedo (rgb) and shininess (a) of look `look` at world point `p`, facing `n` (y down: a top faces -y).
float4 surface(uint look, float3 p, float3 n)
{
    float2 uv = faceUv(p, n);
    float grain = random(floor(uv / 8) + look * 17.0);
    bool top = n.y < -0.5;
    switch (look)
    {
        case Stone:
        {
            float2 cell = floor(uv / 96);
            float tone = 0.20 + 0.06 * random(cell);
            float3 c = float3(tone * 0.95, tone * 0.9, tone * 0.85) * (0.9 + 0.1 * grain);
            return float4(lerp(c, float3(0.05), grout(frac(uv / 96), 0.03)), 24);
        }
        case Planks:
        {
            float plank = floor(uv.x / 48);
            float3 c = float3(0.16, 0.10, 0.06) * (0.8 + 0.4 * random(float2(plank, 3)));
            return float4(lerp(c, float3(0.03), grout(float2(frac(uv.x / 48), 0.5), 0.05)), 8);
        }
        case Brick:
        {
            float2 b = uv / float2(64, 32);
            b.x += floor(b.y) * 0.5;
            float3 c = float3(0.30, 0.14, 0.10) * (0.75 + 0.35 * random(floor(b))) * (0.9 + 0.1 * grain);
            return float4(lerp(c, float3(0.12, 0.11, 0.10), grout(frac(b), 0.06)), 12);
        }
        case Pillar:
        {
            float band = step(0.82, frac(p.y / 96));
            float3 c = lerp(float3(0.26, 0.25, 0.24), float3(0.42, 0.34, 0.18), band);
            return float4(c * (0.9 + 0.1 * grain), band > 0.5 ? 90 : 20);
        }
        case Plate:
        {
            float2 cell = frac(uv / 64);
            float rivet = 1 - smoothstep(2.5, 4, length((cell - 0.1) * 64));
            float3 c = float3(0.24, 0.26, 0.29) + rivet * 0.2;
            return float4(lerp(c, float3(0.06), grout(cell, 0.02)), 120);
        }
        case Crate:
        {
            float2 cell = frac(uv / 80);
            float frame = grout(cell, 0.12);
            float3 c = lerp(float3(0.33, 0.21, 0.10), float3(0.18, 0.11, 0.05), frame) * (0.85 + 0.15 * grain);
            return float4(c, 10);
        }
        case Lift:
        {
            float2 cell = frac(uv / 32);
            float tread = step(0.5, frac((uv.x + uv.y) / 24));
            float3 c = lerp(float3(0.16, 0.17, 0.2), float3(0.26, 0.27, 0.3), tread * (top ? 1 : 0.3));
            return float4(lerp(c, float3(0.05), grout(cell, 0.04)), 140);
        }
        case Drift:
        {
            // Wind-packed snow: soft ridges and a glitter of grains.
            float ridge = lumps(uv + float2(uv.y * 0.3, 0), 140, 2) * 0.6 + lumps(uv, 37, 5) * 0.4;
            float sparkle = step(0.996, random(floor(uv / 1.2)));
            float3 c = lerp(float3(0.62, 0.68, 0.78), float3(0.88, 0.9, 0.95), ridge) + sparkle * 0.4;
            return float4(c, sparkle > 0 ? 200 : 14);
        }
        case Ice:
        {
            float crack = 1 - smoothstep(0.0, 0.035, abs(lumps(uv, 90, 8) - 0.5));
            float depth = lumps(uv, 220, 9);
            float3 c = lerp(float3(0.18, 0.36, 0.5), float3(0.45, 0.7, 0.85), depth) + crack * 0.35;
            return float4(c, 160);
        }
        case SnowRock:
        {
            // Dark rock, with snow settled on its tops and creeping down its sides.
            float3 rock = float3(0.13, 0.13, 0.15) * (0.7 + 0.5 * lumps(uv, 40, 3)) * (0.9 + 0.1 * grain);
            float settled = top ? 1 : smoothstep(0.55, 0.7, lumps(uv, 60, 4) + (frac(-p.y / 400) < 0.15 ? 0.4 : 0));
            return float4(lerp(rock, float3(0.82, 0.86, 0.92), settled), lerp(10, 18, settled));
        }
        case Logs:
        {
            float log = floor(p.y / 22);
            float bark = lumps(uv * float2(1, 6), 30, log);
            float3 c = float3(0.17, 0.11, 0.07) * (0.6 + 0.6 * bark);
            c = lerp(c, float3(0.04, 0.025, 0.02), grout(float2(0.5, frac(p.y / 22)), 0.12));
            return float4(top ? lerp(c, float3(0.85, 0.88, 0.93), 0.85) : c, 6);
        }
        case Sand:
        {
            // Ripples the wind left, broken up by dunes.
            float dune = lumps(uv, 300, 1);
            float ripple = sin(uv.x * 0.12 + uv.y * 0.05 + lumps(uv, 80, 6) * 6) * 0.5 + 0.5;
            float3 c = lerp(float3(0.52, 0.38, 0.22), float3(0.72, 0.56, 0.34), dune * 0.7 + ripple * 0.3);
            return float4(c * (0.94 + 0.06 * grain), 6);
        }
        case Sandstone:
        {
            // Layered beds of red and gold, worn soft.
            float bed = frac(-p.y / 34 + lumps(uv, 120, 2) * 0.6);
            float3 c = lerp(float3(0.5, 0.26, 0.14), float3(0.66, 0.46, 0.26), smoothstep(0.2, 0.8, bed));
            return float4(c * (0.85 + 0.15 * lumps(uv, 14, 3)), 8);
        }
        case Clay:
        {
            float2 b = uv / float2(56, 28);
            b.x += floor(b.y) * 0.5;
            float3 c = float3(0.55, 0.36, 0.22) * (0.85 + 0.2 * random(floor(b))) * (0.9 + 0.1 * grain);
            return float4(lerp(c, float3(0.42, 0.32, 0.22), grout(frac(b), 0.05)), 6);
        }
        case Basalt:
        {
            // Columnar basalt; on the walls, lava pours down channels in it (glowOf), and the albedo there is the melt.
            float2 cell = floor(uv / float2(70, 90) + float2(floor(uv.y / 90) * 0.5, 0));
            float3 c = float3(0.09, 0.08, 0.08) * (0.7 + 0.6 * random(cell));
            c = lerp(c, float3(0.02), grout(frac(uv / float2(70, 90)), 0.05));
            float fall = lavafall(p, n);
            return float4(lerp(c, blackbody(0.6 + 0.4 * fall), smoothstep(0.1, 0.4, fall)), lerp(20, 4, fall));
        }
        case Obsidian:
        {
            float vein = 1 - smoothstep(0.0, 0.03, abs(lumps(uv, 70, 3) - 0.5));
            return float4(float3(0.04, 0.03, 0.06) + vein * float3(0.25, 0.06, 0.02), 220);
        }
        case Turf:
        {
            // The ground under the blades: the field's own colour, darker, with a few flowers.
            float3 c = meadowTint(p.xz) * (0.5 + 0.2 * lumps(uv, 24, 4)) * (0.9 + 0.1 * grain);
            float2 cell = floor(p.xz / 10);
            float flower = step(0.993, random(cell)) * (1 - smoothstep(1.5, 3, length(frac(p.xz / 10) - 0.5) * 10));
            float3 petal = colours.oklch(0.8, 0.16, random(cell + 3.1)).rgb;
            return float4(lerp(c, petal, flower), 6);
        }
        case Bark:
        {
            float fissure = smoothstep(0.55, 0.75, lumps(float2(uv.x * 3, uv.y * 0.25), 12, 5));
            float3 c = lerp(float3(0.2, 0.13, 0.08), float3(0.06, 0.04, 0.03), fissure) * (0.9 + 0.1 * grain);
            return float4(c, 6);
        }
        case MossRock:
        {
            float3 rock = float3(0.2, 0.2, 0.19) * (0.7 + 0.5 * lumps(uv, 50, 3)) * (0.9 + 0.1 * grain);
            float moss = top ? 0.9 : smoothstep(0.5, 0.7, lumps(uv, 70, 6) + (frac(-p.y / 300) < 0.2 ? 0.3 : 0));
            return float4(lerp(rock, meadowTint(p.xz + p.y) * 0.8, moss), 12);
        }
        case Hedge:
        {
            float clump = lumps(uv, 18, 7) * 0.6 + lumps(uv, 6, 8) * 0.4;
            float3 c = lerp(float3(0.03, 0.12, 0.03), float3(0.14, 0.36, 0.08), clump);
            return float4(c, 10);
        }
        default:
            return float4(float3(0.12, 0.12, 0.14) * (0.9 + 0.1 * grain), 70);
    }
}

/// How much lava pours down a wall at `p` (facing `n`): a few channels along each wall, the melt streaming down them.
float lavafall(float3 p, float3 n)
{
    if (abs(n.y) > 0.5 || max(abs(p.x), abs(p.z)) < Inside - 2)
        return 0;
    float along = abs(n.x) > 0.5 ? p.z : p.x;
    float channel = smoothstep(0.72, 0.8, noise.value(float2(along / 70, abs(n.x) > 0.5 ? 3.1 : 7.7)));
    float stream = noise.value(float2(along / 10, (p.y - time * 160) / 34)) * 0.6 + noise.value(float2(along / 4, (p.y - time * 220) / 12)) * 0.4;
    return channel * saturate(0.35 + stream);
}

/// How much look `look` glows at `p`: lavafalls down basalt walls, a lift's edge on the beat, obsidian's veins.
float glowOf(uint look, float3 p, float3 n, float3 lo, float3 hi)
{
    float2 uv = faceUv(p, n);
    if (look == Basalt && biomeNow() == Lava)
    {
        // Pouring lavafalls, surging on the beat; the rock round them is lit by the lake below (frame.slang).
        return lavafall(p, n) * (2.5 + 1.5 * beats.pulse(1, 0.4) * beatLights);
    }
    if (look == Lift)
    {
        // A strip round the lift's edge, flashing as it arrives.
        float edge = min(min(p.x - lo.x, hi.x - p.x), min(p.z - lo.z, hi.z - p.z));
        float strip = 1 - smoothstep(4, 7, edge);
        return strip * (0.6 + 2.5 * beats.pulse(1, 0.3));
    }
    if (look == Obsidian)
        return (1 - smoothstep(0.0, 0.03, abs(lumps(uv, 70, 3) - 0.5))) * 0.8;
    return 0;
}
