// What the arena's surfaces are made of: multi-octave procedural noise (FBM, ridged, Worley, micro-grain, weathering),
// specular roughness variation, emissive glow, and tangent-space procedural bump normals from a matching height field.

/// Triplanar-friendly 2D coordinates along a face of normal `n`.
float2 faceUv(float3 p, float3 n)
{
    float3 a = abs(n);
    return a.y > a.x && a.y > a.z ? p.xz : a.x > a.z ? p.zy : p.xy;
}

float grout(float2 at, float width) => 1 - smoothstep(0, width, min(min(at.x, 1 - at.x), min(at.y, 1 - at.y)));

/// Smooth noise 0..1 over the face, `size` units a lump.
float lumps(float2 uv, float size, float salt) => noise.value(float3(uv / size, salt));

/// Multi-octave FBM noise 0..1 at world UV `uv`, base feature size `size`.
float detailFbm(float2 uv, float size, float salt) =>
    noise.fbm(uv / size + float2(salt * 13.7, salt * 29.3), 4, 0.52);

/// Fine high-frequency mineral/surface grit 0..1 (two octaves, crisp up close without blocky pixels).
float microNoise(float2 uv, float salt) =>
    noise.perlin(uv / 5.5 + float2(salt * 7.1, salt * 19.3)) * 0.65
    + noise.perlin(uv / 2.1 + float2(salt * 23.7, salt * 11.9)) * 0.35;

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

/// How much lava pours down a wall at `p` (facing `n`): channels along each recessed basalt wall, melt streaming down.
float lavafall(float3 p, float3 n)
{
    if (abs(n.y) > 0.5 || max(abs(p.x), abs(p.z)) < Inside + 12)
        return 0;
    float along = abs(n.x) > 0.5 ? p.z : p.x;
    float channel = smoothstep(0.70, 0.79, noise.value(float2(along / 70, abs(n.x) > 0.5 ? 3.1 : 7.7)));
    float stream = noise.fbm(float2(along / 12, (p.y - time * 160) / 36), 3) * 0.65
                 + noise.perlin(float2(along / 4.5, (p.y - time * 230) / 14)) * 0.35;
    return channel * saturate(0.35 + stream);
}

/// Procedural surface relief height (0..1) for tangent-space bump mapping.
float surfaceHeight(uint look, float3 p, float3 n)
{
    float2 uv = faceUv(p, n);
    float fine = microNoise(uv, float(look) + 3.0);
    switch (look)
    {
        case Stone:
        {
            float g = grout(frac(uv / 96), 0.045);
            float rough = detailFbm(uv, 42, 1.1) * 0.65 + fine * 0.35;
            float crack = smoothstep(0.84, 0.94, noise.ridged(uv / 58, 3));
            return rough * (1 - g * 0.75) - crack * 0.35;
        }
        case Planks:
        {
            float g = grout(float2(frac(uv.x / 48), 0.5), 0.06);
            float wood = noise.fbm(float2(uv.x / 9, uv.y / 68), 3);
            return (wood * 0.7 + fine * 0.3) * (1 - g * 0.85);
        }
        case Brick:
        {
            float2 b = uv / float2(64, 32);
            b.x += floor(b.y) * 0.5;
            float g = grout(frac(b), 0.085);
            float rough = detailFbm(uv, 24, 2.3) * 0.6 + fine * 0.4;
            return (0.25 + 0.75 * rough) * (1 - g * 0.85);
        }
        case Pillar:
        {
            float band = smoothstep(0.80, 0.85, frac(p.y / 96));
            float flute = sin(uv.x * 0.28) * 0.14;
            return detailFbm(uv, 36, 4.1) * 0.5 + fine * 0.3 + band * 0.25 + flute;
        }
        case Plate:
        {
            float2 cell = frac(uv / 64);
            float g = grout(cell, 0.03);
            float rivet = 1 - smoothstep(2.0, 4.2, length((cell - 0.1) * 64));
            float brush = noise.perlin(float2(uv.x / 4, uv.y / 28)) * 0.25;
            return (0.5 + brush + rivet * 0.5) * (1 - g * 0.8);
        }
        case Crate:
        {
            float2 cell = frac(uv / 80);
            float frame = grout(cell, 0.13);
            float wood = noise.fbm(float2(uv.x / 10, uv.y / 44), 3);
            return wood * 0.5 + frame * 0.35 + fine * 0.2;
        }
        case Lift:
        {
            float2 cell = frac(uv / 32);
            float g = grout(cell, 0.05);
            float tread = step(0.5, frac((uv.x + uv.y) / 24)) * (n.y < -0.5 ? 0.35 : 0.1);
            return (0.4 + tread + fine * 0.15) * (1 - g * 0.75);
        }
        case Drift:
            return detailFbm(uv + float2(uv.y * 0.3, 0), 95, 5.2) * 0.7 + fine * 0.3;
        case Ice:
        {
            float crack = 1 - smoothstep(0.0, 0.045, abs(detailFbm(uv, 72, 6.4) - 0.5));
            return detailFbm(uv, 50, 6.1) * 0.45 - crack * 0.5 + fine * 0.15;
        }
        case SnowRock:
            return noise.ridged(uv / 44, 3) * 0.65 + fine * 0.35;
        case Logs:
        {
            float g = grout(float2(0.5, frac(p.y / 22)), 0.14);
            float bark = noise.fbm(float2(uv.x / 18, uv.y / 5), 3);
            return (bark * 0.7 + fine * 0.3) * (1 - g * 0.8);
        }
        case Sand:
        {
            float ripple = sin(uv.x * 0.13 + uv.y * 0.05 + detailFbm(uv, 75, 8.2) * 6) * 0.5 + 0.5;
            return ripple * 0.55 + fine * 0.45;
        }
        case Sandstone:
        {
            float bed = sin((-p.y / 34 + detailFbm(uv, 110, 9.1) * 0.6) * TAU) * 0.5 + 0.5;
            return bed * 0.45 + detailFbm(uv, 26, 9.4) * 0.35 + fine * 0.25;
        }
        case Clay:
        {
            float2 b = uv / float2(56, 28);
            b.x += floor(b.y) * 0.5;
            float g = grout(frac(b), 0.07);
            return (detailFbm(uv, 28, 10.2) * 0.65 + fine * 0.35) * (1 - g * 0.75);
        }
        case Basalt:
        {
            float2 b = uv / float2(70, 90);
            b.x += floor(b.y) * 0.5;
            float g = grout(frac(b), 0.06);
            float rock = noise.ridged(uv / 38, 3) * 0.6 + fine * 0.4;
            return rock * (1 - g * 0.8);
        }
        case Obsidian:
        {
            float vein = 1 - smoothstep(0.0, 0.035, abs(detailFbm(uv, 64, 12.1) - 0.5));
            float chip = noise.ridged(uv / 30, 3) * 0.45;
            return chip + fine * 0.15 - vein * 0.45;
        }
        case Turf:
            return detailFbm(uv, 28, 13.1) * 0.5 + fine * 0.5;
        case Bark:
        {
            float fissure = noise.ridged(float2(uv.x / 7.5, uv.y / 42), 3);
            return fissure * 0.75 + fine * 0.25;
        }
        case MossRock:
            return noise.ridged(uv / 42, 3) * 0.65 + fine * 0.35;
        case Hedge:
            return detailFbm(uv, 14, 15.1) * 0.65 + fine * 0.35;
        case Asphalt:
        {
            float puddle = smoothstep(0.54, 0.70, detailFbm(uv, 160, 21.3));
            float crack = smoothstep(0.84, 0.94, noise.ridged(uv / 58, 3));
            return (fine * 0.65 + detailFbm(uv, 22, 21.1) * 0.35) * (1 - puddle * 0.85) - crack * 0.45;
        }
        case Concrete:
        {
            float2 panel = frac(uv / float2(128, 64));
            float g = grout(panel, 0.028);
            float tie = 1 - smoothstep(1.8, 3.2, length((panel - float2(0.18, 0.5)) * float2(128, 64)));
            float crack = smoothstep(0.85, 0.94, noise.ridged(uv / 48, 3));
            return (detailFbm(uv, 34, 22.1) * 0.6 + fine * 0.4) * (1 - g * 0.8) - tie * 0.35 - crack * 0.3;
        }
        case Tenement:
        {
            float2 win = frac(uv / float2(52, 42));
            float mullion = grout(win, 0.14);
            return mullion * 0.75 + detailFbm(uv, 26, 23.1) * 0.25 + fine * 0.12;
        }
        case RustedIron:
        {
            float2 cell = frac(uv / 56);
            float g = grout(cell, 0.045);
            float rivet = 1 - smoothstep(2.0, 4.0, length((cell - 0.12) * 56));
            float rust = detailFbm(uv, 26, 24.3);
            return (0.4 + rust * 0.45 + rivet * 0.45 + fine * 0.25) * (1 - g * 0.8);
        }
        case SewerBrick:
        {
            float2 b = uv / float2(56, 28);
            b.x += floor(b.y) * 0.5;
            float g = grout(frac(b), 0.09);
            float rough = detailFbm(uv, 22, 26.2) * 0.6 + fine * 0.4;
            return (0.25 + 0.75 * rough) * (1 - g * 0.88);
        }
        default:
            return fine * 0.5;
    }
}

/// Bump strength per material (how strongly `surfaceHeight` perturbs the G-buffer normal).
float bumpStrength(uint look)
{
    switch (look)
    {
        case Brick: case Basalt: case Bark: case SnowRock: case MossRock: case SewerBrick: return 1.9;
        case Stone: case Sandstone: case Clay: case Logs: case Crate: case Concrete: case RustedIron: return 1.5;
        case Planks: case Pillar: case Hedge: case Asphalt: case Tenement: return 1.25;
        case Plate: case Lift: case Obsidian: case Ice: return 0.95;
        case Sand: case Drift: case Turf: return 0.75;
        default: return 0.8;
    }
}

/// Perturbs geometric normal `n` with the procedural heightfield gradient in tangent space.
float3 surfaceNormal(uint look, float3 p, float3 n)
{
    float3 up = abs(n.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0);
    float3 t = normalize(cross(up, n));
    float3 b = cross(n, t);
    float eps = 0.85;
    float h0 = surfaceHeight(look, p, n);
    float hx = surfaceHeight(look, p + t * eps, n);
    float hy = surfaceHeight(look, p + b * eps, n);
    float strength = bumpStrength(look);
    return normalize(n - (t * (hx - h0) + b * (hy - h0)) * (strength / eps));
}

/// Albedo (rgb) and shininess (a) of look `look` at world point `p`, facing `n` (y down: a top faces -y).
float4 surface(uint look, float3 p, float3 n)
{
    float2 uv = faceUv(p, n);
    float fbm = detailFbm(uv, 46, float(look) + 1.7);
    float fine = microNoise(uv, float(look) + 3.0);
    float macro = noise.fbm(p.xz / 180 + p.y / 220, 3);
    // Subtle weathering / floor grime near y = 0 on vertical walls.
    float grime = abs(n.y) < 0.5 ? (1 - smoothstep(0, 44, -p.y)) * 0.22 * (0.5 + fbm) : 0;
    bool top = n.y < -0.5;
    float4 result;
    switch (look)
    {
        case Stone:
        {
            float2 cell = floor(uv / 96);
            float tone = 0.19 + 0.07 * random(cell);
            float crack = smoothstep(0.83, 0.94, noise.ridged(uv / 58, 3));
            float3 c = float3(tone * 0.96, tone * 0.91, tone * 0.85) * (0.76 + 0.34 * fbm) * (0.86 + 0.24 * fine);
            c *= 1 - crack * 0.45;
            c = lerp(c, float3(0.045, 0.042, 0.04), grout(frac(uv / 96), 0.038));
            result = float4(c, lerp(14, 42, fbm));
            break;
        }
        case Planks:
        {
            float plank = floor(uv.x / 48);
            float wood = noise.fbm(float2(uv.x / 9 + plank * 3.1, uv.y / 68), 4);
            float ring = sin((uv.x / 7 + wood * 5.0) * PI) * 0.5 + 0.5;
            float3 c = lerp(float3(0.11, 0.065, 0.038), float3(0.22, 0.14, 0.085), wood * 0.7 + ring * 0.3);
            c *= (0.78 + 0.38 * random(float2(plank, 3))) * (0.88 + 0.22 * fine);
            result = float4(lerp(c, float3(0.025, 0.018, 0.014), grout(float2(frac(uv.x / 48), 0.5), 0.055)), lerp(6, 20, wood));
            break;
        }
        case Brick:
        {
            float2 b = uv / float2(64, 32);
            b.x += floor(b.y) * 0.5;
            float2 id = floor(b);
            float3 brickBase = lerp(float3(0.26, 0.11, 0.08), float3(0.38, 0.18, 0.12), random(id));
            float3 c = brickBase * (0.74 + 0.38 * detailFbm(uv, 24, 2.3)) * (0.85 + 0.28 * fine);
            float mortar = grout(frac(b), 0.075);
            float3 mortarCol = float3(0.11, 0.10, 0.095) * (0.8 + 0.4 * fine);
            result = float4(lerp(c, mortarCol, mortar), lerp(16, 5, mortar));
            break;
        }
        case Pillar:
        {
            float band = step(0.82, frac(p.y / 96));
            float3 stone = float3(0.24, 0.23, 0.22) * (0.74 + 0.38 * fbm) * (0.88 + 0.22 * fine);
            float3 brass = float3(0.46, 0.36, 0.18) * (0.82 + 0.32 * fine);
            result = float4(lerp(stone, brass, band), band > 0.5 ? lerp(70, 140, fine) : lerp(14, 34, fbm));
            break;
        }
        case Plate:
        {
            float2 cell = frac(uv / 64);
            float rivet = 1 - smoothstep(2.2, 4.0, length((cell - 0.1) * 64));
            float brush = noise.perlin(float2(uv.x / 4, uv.y / 28));
            float wear = smoothstep(0.55, 0.8, fbm);
            float3 c = float3(0.21, 0.23, 0.26) * (0.8 + 0.3 * brush) + wear * 0.06 + rivet * 0.22;
            c *= (0.9 + 0.18 * fine);
            result = float4(lerp(c, float3(0.05), grout(cell, 0.025)), lerp(70, 180, brush * 0.6 + wear * 0.4));
            break;
        }
        case Crate:
        {
            float2 cell = frac(uv / 80);
            float frame = grout(cell, 0.12);
            float wood = noise.fbm(float2(uv.x / 10, uv.y / 44), 3);
            float3 c = lerp(float3(0.34, 0.22, 0.10), float3(0.17, 0.10, 0.045), frame) * (0.76 + 0.36 * wood) * (0.88 + 0.22 * fine);
            result = float4(c, lerp(8, 22, wood));
            break;
        }
        case Lift:
        {
            float2 cell = frac(uv / 32);
            float tread = step(0.5, frac((uv.x + uv.y) / 24));
            float brush = noise.perlin(float2(uv.x / 3, uv.y / 18));
            float3 c = lerp(float3(0.14, 0.15, 0.18), float3(0.27, 0.28, 0.32), tread * (top ? 1 : 0.3)) * (0.85 + 0.25 * brush);
            result = float4(lerp(c, float3(0.04), grout(cell, 0.045)), lerp(90, 180, brush));
            break;
        }
        case Drift:
        {
            float ridge = detailFbm(uv + float2(uv.y * 0.3, 0), 120, 2) * 0.65 + detailFbm(uv, 32, 5) * 0.35;
            float sparkle = step(0.994, random(floor(uv / 1.2)));
            float3 c = lerp(float3(0.58, 0.65, 0.78), float3(0.90, 0.92, 0.97), ridge) * (0.92 + 0.14 * fine) + sparkle * 0.45;
            result = float4(c, sparkle > 0 ? 220 : lerp(10, 28, ridge));
            break;
        }
        case Ice:
        {
            float crack = 1 - smoothstep(0.0, 0.038, abs(detailFbm(uv, 72, 6.4) - 0.5));
            float depth = detailFbm(uv, 160, 9);
            float3 c = lerp(float3(0.16, 0.34, 0.48), float3(0.48, 0.74, 0.88), depth) * (0.88 + 0.22 * fine) + crack * 0.38;
            result = float4(c, lerp(120, 220, 1 - crack));
            break;
        }
        case SnowRock:
        {
            float ridge = noise.ridged(uv / 44, 3);
            float3 rock = float3(0.12, 0.125, 0.15) * (0.62 + 0.62 * ridge) * (0.84 + 0.28 * fine);
            float settled = top ? 1 : smoothstep(0.52, 0.68, detailFbm(uv, 55, 4) + (frac(-p.y / 380) < 0.16 ? 0.38 : 0));
            result = float4(lerp(rock, float3(0.84, 0.88, 0.94) * (0.92 + 0.12 * fine), settled), lerp(10, 26, settled));
            break;
        }
        case Logs:
        {
            float log = floor(p.y / 22);
            float bark = noise.fbm(float2(uv.x / 18, uv.y / 5 + log * 1.7), 3);
            float3 c = float3(0.17, 0.11, 0.07) * (0.58 + 0.65 * bark) * (0.88 + 0.22 * fine);
            c = lerp(c, float3(0.035, 0.022, 0.018), grout(float2(0.5, frac(p.y / 22)), 0.13));
            result = float4(top ? lerp(c, float3(0.85, 0.88, 0.93), 0.85) : c, 8);
            break;
        }
        case Sand:
        {
            float dune = detailFbm(uv, 260, 1);
            float ripple = sin(uv.x * 0.13 + uv.y * 0.05 + detailFbm(uv, 75, 8.2) * 6) * 0.5 + 0.5;
            float3 c = lerp(float3(0.50, 0.36, 0.20), float3(0.74, 0.58, 0.35), dune * 0.68 + ripple * 0.32);
            result = float4(c * (0.88 + 0.22 * fine), lerp(6, 18, fine));
            break;
        }
        case Sandstone:
        {
            float bed = frac(-p.y / 34 + detailFbm(uv, 110, 9.1) * 0.6);
            float3 c = lerp(float3(0.48, 0.24, 0.13), float3(0.68, 0.47, 0.26), smoothstep(0.18, 0.82, bed));
            c *= (0.76 + 0.36 * detailFbm(uv, 26, 9.4)) * (0.86 + 0.24 * fine);
            result = float4(c, lerp(8, 22, fbm));
            break;
        }
        case Clay:
        {
            float2 b = uv / float2(56, 28);
            b.x += floor(b.y) * 0.5;
            float3 c = float3(0.54, 0.35, 0.21) * (0.8 + 0.28 * random(floor(b))) * (0.8 + 0.3 * fbm) * (0.88 + 0.22 * fine);
            result = float4(lerp(c, float3(0.40, 0.30, 0.20), grout(frac(b), 0.06)), 8);
            break;
        }
        case Basalt:
        {
            float2 b = uv / float2(70, 90);
            b.x += floor(b.y) * 0.5;
            float2 cell = floor(b);
            float ridge = noise.ridged(uv / 38, 3);
            float3 c = float3(0.085, 0.075, 0.078) * (0.62 + 0.65 * random(cell)) * (0.7 + 0.55 * ridge) * (0.85 + 0.28 * fine);
            c = lerp(c, float3(0.018), grout(frac(b), 0.055));
            float fall = lavafall(p, n);
            result = float4(lerp(c, blackbody(0.6 + 0.4 * fall), smoothstep(0.1, 0.4, fall)), lerp(28, 4, fall));
            break;
        }
        case Obsidian:
        {
            float vein = 1 - smoothstep(0.0, 0.032, abs(detailFbm(uv, 64, 12.1) - 0.5));
            float chip = noise.ridged(uv / 30, 3);
            float3 c = float3(0.038, 0.028, 0.058) * (0.72 + 0.55 * chip) * (0.9 + 0.2 * fine) + vein * float3(0.28, 0.07, 0.02);
            result = float4(c, lerp(160, 260, chip));
            break;
        }
        case Turf:
        {
            float3 c = meadowTint(p.xz) * (0.48 + 0.32 * fbm) * (0.86 + 0.26 * fine);
            float2 cell = floor(p.xz / 10);
            float flower = step(0.993, random(cell)) * (1 - smoothstep(1.5, 3, length(frac(p.xz / 10) - 0.5) * 10));
            float3 petal = colours.oklch(0.8, 0.16, random(cell + 3.1)).rgb;
            result = float4(lerp(c, petal, flower), 8);
            break;
        }
        case Bark:
        {
            float fissure = smoothstep(0.42, 0.74, noise.ridged(float2(uv.x / 7.5, uv.y / 42), 3));
            float3 c = lerp(float3(0.055, 0.036, 0.025), float3(0.23, 0.145, 0.09), fissure) * (0.84 + 0.28 * fine);
            result = float4(c, 8);
            break;
        }
        case MossRock:
        {
            float ridge = noise.ridged(uv / 42, 3);
            float3 rock = float3(0.19, 0.19, 0.18) * (0.64 + 0.58 * ridge) * (0.85 + 0.26 * fine);
            float moss = top ? 0.92 : smoothstep(0.48, 0.68, detailFbm(uv, 62, 6) + (frac(-p.y / 300) < 0.2 ? 0.32 : 0));
            result = float4(lerp(rock, meadowTint(p.xz + p.y) * (0.72 + 0.3 * fine), moss), lerp(16, 8, moss));
            break;
        }
        case Hedge:
        {
            float clump = detailFbm(uv, 14, 15.1) * 0.65 + fine * 0.35;
            float3 c = lerp(float3(0.025, 0.11, 0.025), float3(0.15, 0.38, 0.08), clump);
            result = float4(c, 10);
            break;
        }
        case Asphalt:
        {
            // Grimy cracked oily tarmac with rain-slicked grime puddles and faded dirty road markings.
            float puddle = smoothstep(0.54, 0.70, detailFbm(uv, 160, 21.3));
            float oil = detailFbm(uv, 74, 21.8);
            float crack = smoothstep(0.84, 0.94, noise.ridged(uv / 58, 3));
            float3 tar = float3(0.055, 0.058, 0.055) * (0.68 + 0.45 * fine) * (0.78 + 0.35 * oil) * (1 - crack * 0.55);
            float laneX = step(abs(p.x), 8.0) * step(0.45, frac(p.z / 110.0));
            float laneZ = step(abs(p.z), 8.0) * step(0.45, frac(p.x / 110.0));
            float worn = smoothstep(0.35, 0.65, fbm);
            float3 c = lerp(tar, float3(0.52, 0.42, 0.16), max(laneX, laneZ) * 0.55 * worn);
            c = lerp(c, c * 0.5 + float3(0.025, 0.03, 0.025), puddle);
            result = float4(c, lerp(14, 210, puddle));
            break;
        }
        case Concrete:
        {
            // Heavy soot-stained, water-streaked brutalist industrial concrete with mossy damp near the ground.
            float2 panel = frac(uv / float2(128, 64));
            float streak = detailFbm(float2(uv.x / 16, uv.y / 140), 1.0, 22.7);
            float soot = smoothstep(0.42, 0.78, detailFbm(uv, 90, 22.4));
            float3 c = float3(0.22, 0.22, 0.20) * (0.68 + 0.36 * fbm) * (0.82 + 0.28 * fine) * (0.72 + 0.34 * streak);
            c *= 1.0 - soot * 0.35;
            // Damp grime & algae creeping up from the floor/sewer level.
            float damp = abs(n.y) < 0.5 ? (1 - smoothstep(0, 72, -p.y)) * (0.4 + 0.6 * fbm) : 0;
            c = lerp(c, float3(0.06, 0.08, 0.045), damp * 0.65);
            c = lerp(c, float3(0.055, 0.055, 0.05), grout(panel, 0.028));
            result = float4(c, lerp(12, 65, damp));
            break;
        }
        case Tenement:
        {
            // Grimy soot-blackened industrial high-rise facade with dingy amber & sickly fluorescent windows (NO neon).
            float2 grid = uv / float2(52, 42);
            float2 wid = floor(grid);
            float2 wuv = frac(grid);
            float frame = grout(wuv, 0.16);
            float litRoll = random(wid + float2(7.3, 19.1));
            float isLit = step(0.68, litRoll) * (1 - frame) * (abs(n.y) < 0.5 ? 1.0 : 0.0);
            float3 sodiumWin = float3(0.88, 0.56, 0.22);
            float3 fluorWin = float3(0.55, 0.68, 0.44);
            float3 winCol = lerp(sodiumWin, fluorWin, step(0.86, litRoll)) * (0.65 + 0.35 * random(wid + 3.1));
            float3 darkGlass = float3(0.035, 0.04, 0.038) * (0.7 + 0.5 * fbm);
            float3 sootWall = float3(0.11, 0.105, 0.095) * (0.65 + 0.5 * fbm) * (0.85 + 0.25 * fine);
            float3 c = lerp(lerp(darkGlass, winCol, isLit), sootWall, frame);
            result = float4(c, lerp(90, 14, frame));
            break;
        }
        case RustedIron:
        {
            // Corroded industrial iron girders & riveted grates with orange-brown rust, dark oil, and grime.
            float2 cell = frac(uv / 56);
            float rivet = 1 - smoothstep(2.0, 4.0, length((cell - 0.12) * 56));
            float rustMask = smoothstep(0.38, 0.72, detailFbm(uv, 32, 24.3));
            float3 iron = float3(0.11, 0.115, 0.12) * (0.75 + 0.35 * fine);
            float3 rust = float3(0.32, 0.13, 0.05) * (0.72 + 0.45 * fine);
            float3 c = lerp(iron, rust, rustMask) + rivet * 0.08;
            c = lerp(c, float3(0.03, 0.025, 0.02), grout(cell, 0.045));
            result = float4(c, lerp(95, 14, rustMask));
            break;
        }
        case SewerBrick:
        {
            // Slimy, wet, moss-and-grime-crusted dark sewer brickwork with damp sheen near the sludge.
            float2 b = uv / float2(56, 28);
            b.x += floor(b.y) * 0.5;
            float2 id = floor(b);
            float3 baseBrick = lerp(float3(0.14, 0.12, 0.09), float3(0.22, 0.17, 0.12), random(id));
            float3 c = baseBrick * (0.66 + 0.44 * detailFbm(uv, 24, 26.2)) * (0.82 + 0.3 * fine);
            float slime = smoothstep(0.45, 0.78, detailFbm(uv, 46, 26.8)) + (abs(n.y) < 0.5 ? (1 - smoothstep(0, 90, -p.y)) * 0.65 : 0);
            slime = saturate(slime);
            c = lerp(c, float3(0.065, 0.11, 0.045) * (0.7 + 0.5 * fine), slime * 0.68);
            float mortar = grout(frac(b), 0.085);
            c = lerp(c, float3(0.04, 0.045, 0.035), mortar);
            result = float4(c, lerp(22, 130, slime * (1 - mortar)));
            break;
        }
        default:
            result = float4(float3(0.12, 0.12, 0.14) * (0.8 + 0.35 * fbm) * (0.88 + 0.22 * fine), 70);
            break;
    }
    // Macro mottling + subtle floor grime keeps large surfaces alive.
    result.rgb *= (0.86 + 0.28 * macro) * (1 - grime);
    return result;
}

/// How much look `look` glows at `p`: lavafalls down basalt walls, a lift's edge on the beat, obsidian's veins.
float glowOf(uint look, float3 p, float3 n, float3 lo, float3 hi)
{
    float2 uv = faceUv(p, n);
    if (look == Basalt && biomeNow() == Lava)
        return lavafall(p, n) * (2.5 + 1.5 * beats.pulse(1, 0.4) * effectiveBeatLights());
    if (look == Lift)
    {
        float edge = min(min(p.x - lo.x, hi.x - p.x), min(p.z - lo.z, hi.z - p.z));
        float strip = 1 - smoothstep(4, 7, edge);
        return strip * (0.6 + 2.5 * beats.pulse(1, 0.3));
    }
    if (look == Obsidian)
        return (1 - smoothstep(0.0, 0.032, abs(detailFbm(uv, 64, 12.1) - 0.5))) * 0.85;
    if (look == Tenement && abs(n.y) < 0.5)
    {
        float2 grid = uv / float2(52, 42);
        float frame = grout(frac(grid), 0.16);
        float litRoll = random(floor(grid) + float2(7.3, 19.1));
        return step(0.68, litRoll) * (1 - frame) * 0.75;
    }
    return 0;
}
