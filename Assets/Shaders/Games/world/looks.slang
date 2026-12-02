// What the built things are made of, all from noise and patterns worked out where they're seen: lime plaster with
// grime up from the ground and patches fallen off; half-timbering with its posts, rails and braces and the windows of
// the upper floors; rubble and dressed stone; boards; brick; glass that glows from inside at night. Each look has a
// relief its normal is bent by.

/// The face's own 2D coordinates: along it and up it (up is altitude).
float2 faceUv(float3 p, float3 n)
{
    float3 a = abs(n);
    return a.y > a.x && a.y > a.z ? p.xz : a.x > a.z ? float2(p.z, -p.y) : float2(p.x, -p.y);
}

float grout(float2 at, float width) => 1 - smoothstep(0, width, min(min(at.x, 1 - at.x), min(at.y, 1 - at.y)));

/// Courses of blocks `size` big, every other one shifted, a little uneven: the block's id and how near its joint.
float2 coursed(float2 uv, float2 size, float salt, out float2 id)
{
    float row = floor(uv.y / size.y);
    float shift = random(float2(row, salt)) * size.x;
    float2 q = float2(uv.x + shift, uv.y) / size;
    id = floor(q);
    return frac(q);
}

/// How much of a face of a lit window shows at `uv` (window `size`, frames `frame` thick): 0 frame, 1 pane.
float pane(float2 at, float2 size, float frame)
{
    float2 d = abs(at - size * 0.5);
    float outer = step(d.x, size.x * 0.5) * step(d.y, size.y * 0.5);
    float bars = step(frame * 0.5, d.x) * step(frame * 0.5, d.y);
    float inner = step(d.x, size.x * 0.5 - frame) * step(d.y, size.y * 0.5 - frame);
    return outer * inner * bars;
}

struct Look
{
    float3 albedo;
    float shine;
    float relief;           // 0..1, for the normal
    float glow;
};

Look looked(float3 a, float shine, float relief, float glow = 0) { Look l = { a, shine, relief, glow }; return l; }

/// How much the night lights the windows and lamps: 0 by day, 1 at night.
float lampsLit() => smoothstep(0.15, 0.6, sky.lightWay.w);

/// Look `look` at world point `p`, facing `n`, on box `s`.
Look lookOf(Solid s, float3 p, float3 n)
{
    float2 uv = faceUv(p, n);
    float alt = -p.y, bottom = -s.hi.y;
    float grain = noise.perlin(uv / 3.1 + s.seed * 17) * 0.5 + noise.perlin(uv / 11) * 0.5;
    float mottle = noise.fbm(uv / 70 + s.seed * 9, 3);
    float2 id;
    switch (s.look)
    {
        case Plaster:
        case Framed:
        {
            float3 lime = lerp(float3(0.64, 0.62, 0.56), float3(0.75, 0.73, 0.67), mottle);
            float grime = (1 - smoothstep(0, 46 + 30 * mottle, alt - bottom)) * 0.45 + smoothstep(0.55, 0.8, noise.fbm(float2(uv.x / 30, uv.y / 140), 3)) * 0.12;
            float3 c = lime * (1 - grime);
            float relief = 0.25 + grain * 0.2;
            // Patches where the plaster fell off and the stones show.
            float bare = smoothstep(0.72, 0.75, noise.fbm(uv / 55 + s.seed * 3, 4));
            float2 f = coursed(uv, float2(26, 13), 3, id);
            c = lerp(c, lerp(float3(0.5, 0.46, 0.4), float3(0.3, 0.27, 0.23), grout(f, 0.12)) * (0.85 + 0.3 * random(id)), bare);
            relief = lerp(relief, 0.6 - grout(f, 0.12) * 0.5, bare);
            if (s.look == Framed && abs(n.y) < 0.5)
            {
                // Posts every 46, rails at each storey and sill, braces in every third bay; windows up the storeys.
                float storey = (alt - bottom) / 118;
                float inStorey = frac(storey) * 118;
                float bay = uv.x / 46;
                float post = 1 - step(5, abs(frac(bay + 0.5) - 0.5) * 46 * 2);
                float rail = 1 - step(5, abs(inStorey - 2)) + (1 - step(4, abs(inStorey - 40)));
                float brace = 1 - step(4.5, abs(frac(bay) * 46 - inStorey * 0.39 - 4) * 0.9);
                brace *= step(0.66, random(float2(floor(bay), floor(storey) + s.seed * 7)));
                float beam = saturate(post + rail + brace);
                float wood = noise.perlin(float2(uv.x / 2, uv.y / 25)) * 0.4 + 0.6;
                c = lerp(c, float3(0.15, 0.10, 0.07) * wood, beam);
                relief = lerp(relief, 0.9, beam);
                if (storey >= 1)
                {
                    float2 cell = float2(frac(bay) * 46, inStorey);
                    float win = pane(cell - float2(8, 44), float2(30, 48), 4);
                    float frame = pane(cell - float2(6, 42), float2(34, 52), 0) * (1 - win);
                    float on = step(0.45, random(float2(floor(bay), floor(storey)) + s.seed)) * lampsLit();
                    c = lerp(c, float3(0.2, 0.13, 0.08), frame);
                    c = lerp(c, float3(0.05, 0.06, 0.07), win);
                    return looked(c, lerp(10, 260, win), relief * (1 - win), win * on * 2.4);
                }
            }
            return looked(c, 10, relief);
        }
        case Stone:
        case Moss:
        {
            float2 f = coursed(uv, float2(34 + 10 * random(floor(uv.y / 17)), 17), 5, id);
            float joint = grout(f, 0.1 + 0.04 * random(id));
            float3 c = lerp(float3(0.30, 0.29, 0.27), float3(0.48, 0.45, 0.40), random(id)) * (0.85 + 0.3 * grain);
            c = lerp(c, float3(0.10, 0.09, 0.08), joint * 0.85);
            if (s.look == Moss)
            {
                float moss = smoothstep(0.45, 0.7, noise.fbm(uv / 25 + s.seed, 4) + (n.y < -0.5 ? 0.35 : 0) + joint * 0.2);
                c = lerp(c, float3(0.15, 0.2, 0.07) * (0.7 + 0.6 * grain), moss);
            }
            return looked(c, 14, (1 - joint) * (0.6 + 0.4 * grain));
        }
        case Ashlar:
        {
            float2 f = coursed(uv, float2(52, 26), 7, id);
            float joint = grout(f, 0.05);
            float weather = smoothstep(0.4, 0.8, noise.fbm(float2(uv.x / 60, uv.y / 200), 4));
            float3 c = lerp(float3(0.52, 0.49, 0.44), float3(0.62, 0.58, 0.52), random(id)) * (0.88 + 0.24 * grain);
            c = lerp(c, c * float3(0.62, 0.64, 0.6), weather);
            c = lerp(c, float3(0.2, 0.19, 0.17), joint);
            return looked(c, 16, (1 - joint) * (0.75 + 0.25 * grain));
        }
        case Planks:
        case Door:
        case Shutter:
        case Hay:
        {
            float3 size = s.hi - s.lo;
            bool across = size.x > size.z;
            float2 bw = s.look == Door || s.look == Shutter ? float2(uv.x, uv.y) : (n.y < -0.5 || n.y > 0.5) ? (across ? p.zx : p.xz) : uv.yx;
            float board = floor(bw.x / 13);
            float gap = 1 - step(0.8, abs(frac(bw.x / 13) - 0.5) * 2) ;
            float wood = noise.fbm(float2(bw.x / 2.5 + board * 7, bw.y / 40), 3);
            float3 c = lerp(float3(0.22, 0.15, 0.09), float3(0.38, 0.27, 0.16), wood) * (0.85 + 0.3 * random(float2(board, s.seed)));
            if (s.look == Door)
            {
                c *= float3(0.75, 0.72, 0.7);
                float band = step(abs(frac(uv.y / 34) - 0.5), 0.06);
                c = lerp(c, float3(0.06, 0.06, 0.06), band);
            }
            if (s.look == Shutter)
            {
                float3 paint = float3[4](float3(0.20, 0.30, 0.22), float3(0.22, 0.28, 0.36), float3(0.38, 0.16, 0.12), float3(0.42, 0.40, 0.34))[uint(s.seed * 4) % 4];
                float worn = smoothstep(0.55, 0.8, noise.fbm(uv / 6 + s.seed, 3));
                c = lerp(paint * (0.8 + 0.3 * wood), c, worn);
            }
            if (s.look == Hay)
            {
                float straw = noise.perlin(float2(uv.x / 0.8, uv.y / 9)) * 0.5 + noise.perlin(float2(uv.x / 3, uv.y / 2)) * 0.5;
                return looked(lerp(float3(0.42, 0.34, 0.16), float3(0.72, 0.6, 0.32), straw), 4, straw);
            }
            return looked(c * lerp(0.55, 1, gap), 12, gap * (0.5 + 0.5 * wood));
        }
        case Timber:
        {
            float wood = noise.fbm(float2(uv.x / 1.8, uv.y / 30) + s.seed, 4);
            return looked(lerp(float3(0.10, 0.07, 0.05), float3(0.24, 0.16, 0.10), wood), 10, wood);
        }
        case Glass:
        {
            float3 size = s.hi - s.lo;
            float2 local = float2(abs(n.x) > 0.5 ? p.z - s.lo.z : p.x - s.lo.x, s.hi.y - p.y);
            float2 span = float2(abs(n.x) > 0.5 ? size.z : size.x, size.y);
            float mullion = 1 - pane(local, span, 4);
            float on = step(0.3, s.seed) * lampsLit();
            float3 c = lerp(float3(0.035, 0.045, 0.05), float3(0.15, 0.1, 0.06), mullion);
            float warm = (1 - mullion) * on * (2.2 + 0.3 * sin(time * 7 + s.seed * 40));
            return looked(c, lerp(300, 10, mullion), mullion, warm);
        }
        case Stained:
        {
            // Leaded glass: small diamonds of deep reds, blues and golds in lead cames, lit from inside at night.
            float2 q = float2(uv.x + uv.y, uv.x - uv.y) / 9;
            float2 cell = floor(q), at = frac(q);
            float lead = 1 - smoothstep(0.06, 0.14, min(min(at.x, 1 - at.x), min(at.y, 1 - at.y)));
            float pick = random(cell + floor(uv.x / 40) * 3.1);
            float3 tint = pick < 0.35 ? float3(0.45, 0.06, 0.05) : pick < 0.7 ? float3(0.06, 0.12, 0.42) : pick < 0.88 ? float3(0.5, 0.36, 0.06) : float3(0.12, 0.3, 0.12);
            float3 c = lerp(tint * 0.5, float3(0.04, 0.04, 0.045), lead);
            float glow = (1 - lead) * (0.3 + 1.15 * lampsLit());
            return looked(c, lerp(200, 10, lead), lead, glow);
        }
        case Brick:
        {
            float2 f = coursed(uv, float2(20, 8), 11, id);
            float joint = grout(f, 0.1);
            float3 c = lerp(float3(0.35, 0.16, 0.11), float3(0.5, 0.26, 0.17), random(id)) * (0.85 + 0.3 * grain);
            float soot = smoothstep(0, 60, alt - (-s.lo.y) + 60) * 0.7;
            c = lerp(lerp(c, float3(0.42, 0.4, 0.36), joint), float3(0.05, 0.05, 0.05), soot);
            return looked(c, 10, 1 - joint);
        }
        case Cloth:
        {
            float stripe = step(0.5, frac((p.x + p.z) / 24));
            float3 dye = float3[4](float3(0.48, 0.14, 0.11), float3(0.2, 0.27, 0.45), float3(0.5, 0.42, 0.18), float3(0.28, 0.36, 0.2))[uint(s.seed * 4) % 4];
            float3 c = lerp(dye, float3(0.7, 0.66, 0.58), stripe * 0.75) * (0.85 + 0.25 * noise.perlin(uv / 1.5));
            return looked(c, 6, 0.3);
        }
        case Iron:
            return looked(float3(0.06, 0.06, 0.065) * (0.8 + 0.4 * grain), 120, grain * 0.3);
        case Lantern:
        {
            float bright = 0.25 + 3.2 * lampsLit();
            float cage = step(0.8, frac(uv.x / 5)) + step(0.8, frac(uv.y / 6));
            return looked(lerp(float3(1.0, 0.72, 0.36), float3(0.05), saturate(cage)), 60, 0.2, bright * (1 - saturate(cage)));
        }
        case Hearth:
        {
            float flame = noise.fbm(float3(uv / 6, time * 2.2), 3);
            float fire = smoothstep(0.4, 0.75, flame) * (1 - smoothstep(0, 30, alt - bottom - 4));
            float3 c = lerp(float3(0.05, 0.045, 0.04), float3(1.0, 0.45, 0.12), fire);
            return looked(c, 5, 0.4, fire * 2.8);
        }
        case Rock:
        {
            float lichen = smoothstep(0.55, 0.75, noise.fbm(uv / 14 + s.seed * 5, 4));
            float3 c = lerp(float3(0.34, 0.33, 0.31), float3(0.5, 0.48, 0.44), noise.fbm(uv / 30, 4)) * (0.85 + 0.3 * grain);
            c = lerp(c, float3(0.5, 0.5, 0.32), lichen * 0.6);
            return looked(c, 12, noise.ridged(uv / 20, 4));
        }
        default:
            return looked(float3(0.5), 10, 0);
    }
}

/// The normal at `p`, bent by the look's relief over the face.
float3 bentNormal(Solid s, float3 p, float3 n)
{
    float3 up = abs(n.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0);
    float3 t = normalize(cross(up, n));
    float3 b = cross(n, t);
    float eps = 0.9;
    float h0 = lookOf(s, p, n).relief, hx = lookOf(s, p + t * eps, n).relief, hy = lookOf(s, p + b * eps, n).relief;
    return normalize(n - (t * (hx - h0) + b * (hy - h0)) * (1.4 / eps));
}
