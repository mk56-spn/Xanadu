// xanadu.flare: optical lens flares, glows, streaks, starbursts, iris ghosts,
// coronas and glints, all under `flare.`.
//
// Every primitive works in pixels (like `canvas.centred` and `looks.`) and
// returns either an unbounded linear intensity (`float`) or linear HDR RGB
// energy (`float3`). Layer pieces with `+`, then finish with `flare.toColour`
// (which tonemaps hot cores naturally and gives clean alpha for transparent
// quads) or paint onto a scene with `blend.add`:
//
//     float2 origin = mouse;
//     float3 energy = flare.cinematic(i.canvas.centred, origin, colours.gold);
//     return flare.toColour(energy, flare.edgeFade(i.canvas)) * i.colour;
//
// Or build your own from the optical pieces:
//
//     float2 p = i.canvas.centred - origin;
//     float3 light = float3(0);
//     float core = flare.core(p, 18);
//     float glow = flare.glow(p, 80, 1.7) * 0.5;
//     light += flare.hotTint(core + glow, colours.gold) * (core * 2.2 + glow);
//     light += flare.anamorphic(p, 420, 6, colours.skyBlue) * 0.8;
//     light += flare.rainbowRing(p, 130, 14) * 0.25;
//     light += flare.ghosts(i.canvas.centred, origin, 6) * 0.45;
module flare;
import xanadu.pixel;
import xanadu.math;
import xanadu.colour;
import xanadu.colours;
import xanadu.noise;
import xanadu.tonemap;

public namespace flare
{
    // ---- Colour, energy and quad-edge helpers ---------------------------------------------

    /// Smooth visible-spectrum tint in linear RGB for `t` in 0..1 (violet through cyan, green,
    /// yellow to red). Useful for lens coatings, diffraction fringes and chromatic ghosts.
    /// @cost 1
    public float3 spectral(float t)
    {
        float3 c = 0.5 + 0.5 * cos(TAU * (saturate(t) * 0.82 + float3(0.75, 0.42, 0.12)));
        return c * c;
    }

    /// Linear RGB tint that shifts smoothly towards hot white as `energy` rises. `heat` 0..1
    /// controls how eagerly bright cores bleach to white.
    /// @cost 1
    public float3 hotTint(float energy, colour tint, float heat = 0.75)
    {
        float3 linear = colours.toLinear(tint.rgb);
        float hot = saturate(energy * heat / (1.0 + energy * 0.35));
        return lerp(linear, float3(1.0), hot);
    }

    /// Fades to 0 over the outer `margin` (0..0.5 of the half-size) of `canvas`, so a flare
    /// drawn on a transparent quad never shows a hard box edge.
    /// @cost 1
    public float edgeFade(Canvas canvas, float margin = 0.1)
    {
        float2 halfSize = max(canvas.size * 0.5, float2(1e-4));
        float2 edgeUv = abs(canvas.centred) / halfSize;
        float start = saturate(1.0 - max(margin, 1e-4));
        return (1.0 - smoothstep(start, 1.0, edgeUv.x)) * (1.0 - smoothstep(start, 1.0, edgeUv.y));
    }

    /// Converts accumulated linear HDR `energy` into a display-ready sRGB `colour`, tonemapped
    /// with ACES so bright cores roll off smoothly to white. Alpha tracks the brightest channel
    /// so the result composites cleanly over transparent backgrounds or with `blend.add`.
    /// @cost 2
    public colour toColour(float3 energy, float edge = 1.0)
    {
        float3 hdr = max(energy, float3(0.0)) * saturate(edge);
        colour mapped = tonemap.acesFitted(colour(hdr, 1.0));
        float a = saturate(max(mapped.r, max(mapped.g, mapped.b)));
        return colour(mapped.rgb, a);
    }

    // ---- Core & atmospheric glow ----------------------------------------------------------

    /// Tight exponential light core around 0, 0..1: `radius` px wide, higher `falloff` makes
    /// the shoulder steeper (2 is Gaussian).
    /// @cost 1
    public float core(float2 p, float radius = 16.0, float falloff = 2.0)
    {
        float d = length(p) / max(radius, 1e-3);
        return exp(-pow(d, max(falloff, 0.25)));
    }

    /// Long-tailed atmospheric halo around 0, 0..1: smooth inverse-power decay `r / (d + r)`
    /// that never blows up at the centre and carries a lush outer tail.
    /// @cost 1
    public float glow(float2 p, float radius = 80.0, float power = 1.6)
    {
        float r = max(radius, 1e-3);
        return pow(r / (length(p) + r), max(power, 0.25));
    }

    // ---- Streaks & anamorphic flares ------------------------------------------------------

    /// One bright streak along `angle` radians, reaching `span` px each side, `thickness` px
    /// across: a razor core inside a softer spread that tapers towards both tips.
    /// @cost 2
    public float streak(float2 p, float span = 260.0, float thickness = 6.0, float angle = 0.0, float falloff = 1.5)
    {
        float2 q = angle != 0.0 ? rotate(p, -angle) : p;
        float along = abs(q.x) / max(span, 1e-3);
        float reach = pow(saturate(1.0 - along), max(falloff, 0.2));
        float w = max(thickness * (0.28 + 0.72 * reach), 1e-3);
        float across = abs(q.y);
        float sharp = exp(-pow(across / w, 2.0));
        float spread = exp(-pow(across / (w * 4.5), 2.0)) * 0.32 * reach;
        return reach * (sharp + spread);
    }

    /// Two perpendicular streaks forming a classic cross flare, rotated by `angle` radians.
    /// @cost 3
    public float cross(float2 p, float span = 220.0, float thickness = 5.0, float angle = 0.0, float falloff = 1.5)
    {
        float2 q = angle != 0.0 ? rotate(p, -angle) : p;
        return streak(q, span, thickness, 0.0, falloff) + streak(q.yx, span, thickness, 0.0, falloff);
    }

    /// Cinematic anamorphic lens streak in linear RGB: a wide tinted sweep with chromatic
    /// dispersion (`dispersion` widens red and tightens blue) and a hot white core line.
    /// @cost 4
    public float3 anamorphic(float2 p, float span = 420.0, float thickness = 6.0, colour tint = colour(0.35, 0.65, 1.0), float angle = 0.0, float dispersion = 0.14)
    {
        float2 q = angle != 0.0 ? rotate(p, -angle) : p;
        float sR = streak(q, span * (1.0 + dispersion), thickness * 1.15, 0.0, 1.45);
        float sG = streak(q, span, thickness, 0.0, 1.5);
        float sB = streak(q, span * (1.0 - dispersion * 0.6), thickness * 0.9, 0.0, 1.55);
        float3 base = colours.toLinear(tint.rgb);
        float hot = streak(q, span * 0.55, thickness * 0.35, 0.0, 2.2);
        return float3(sR, sG, sB) * base + float3(hot * 0.85);
    }

    // ---- Aperture diffraction & rings -----------------------------------------------------

    /// Camera-aperture diffraction starburst: `blades` main spikes with softer secondary rays
    /// between them, decaying over `radius` px. Higher `sharpness` narrows each spike.
    /// @cost 3
    public float starburst(float2 p, float radius = 200.0, int blades = 6, float sharpness = 10.0, float angle = 0.0)
    {
        float d = length(p);
        float r = max(radius, 1e-3);
        float theta = atan2(p.y, p.x) - angle;
        float n = max(float(blades), 2.0);
        // Primary blade spikes and a dimmer double-frequency harmonic.
        float mainSpikes = pow(abs(cos(theta * n * 0.5)), max(sharpness, 1.0));
        float subSpikes = pow(abs(cos(theta * n + PI * 0.5)), max(sharpness * 1.4, 1.0)) * 0.35;
        float radial = pow(r * 0.25 / (d + r * 0.25), 1.8) * saturate(1.0 - d / (r * 1.35));
        // Soften the pinpoint centre so the spikes emerge smoothly from the core.
        float mask = smoothstep(0.0, r * 0.04, d);
        return (mainSpikes + subSpikes) * radial * mask;
    }

    /// Chromatic halo ring around 0 in linear RGB: evaluates a soft ring at slightly separated
    /// R, G, B radii (`spread`). Set `crescent` in 0..1 to bias the ring toward `angle`.
    /// @cost 3
    public float3 rainbowRing(float2 p, float radius = 130.0, float width = 14.0, float spread = 0.08, float crescent = 0.0, float angle = 0.0)
    {
        float d = length(p);
        float r = max(radius, 1e-3);
        float w = max(width, 1e-3);
        float ringR = exp(-pow((d - r * (1.0 + spread)) / w, 2.0));
        float ringG = exp(-pow((d - r) / w, 2.0));
        float ringB = exp(-pow((d - r * (1.0 - spread)) / w, 2.0));
        float arc = 1.0;
        if (crescent > 0.0)
        {
            float theta = atan2(p.y, p.x) - angle;
            float side = saturate(0.5 + 0.5 * cos(theta));
            arc = lerp(1.0, side * side, saturate(crescent));
        }
        return float3(ringR, ringG, ringB) * arc;
    }

    // ---- Lens ghosts & aperture irises ----------------------------------------------------

    /// Soft regular `sides`-gon lens iris around 0, 0..1: translucent interior with a brighter
    /// outer rim (`rim` 0..1) like an internal camera aperture reflection.
    /// @cost 3
    public float iris(float2 p, float radius = 36.0, int sides = 6, float rim = 0.45, float soft = 5.0, float angle = 0.0)
    {
        float r = max(radius, 1e-3);
        float s = max(soft, 0.5);
        float n = clamp(float(sides), 3.0, 12.0);
        float theta = atan2(p.y, p.x) - angle;
        float sector = TAU / n;
        // Distance to a regular n-gon's edge in polar form.
        float poly = cos(floor(0.5 + theta / sector) * sector - theta) * length(p);
        float apothem = r * cos(PI / n);
        float dist = poly - apothem;
        float fill = 1.0 - smoothstep(-s, s, dist);
        float edge = exp(-pow(dist / max(s * 0.9, 1.0), 2.0)) * saturate(rim);
        float radialShade = 0.55 + 0.45 * saturate(poly / max(apothem, 1e-3));
        return saturate(fill * radialShade * 0.65 + edge);
    }

    /// Chain of `count` optical-axis lens ghosts in linear RGB, mirrored from `origin` across
    /// the canvas centre (0, 0). Each ghost has its own size, spectral tint and subtle RGB
    /// radial chromatic aberration.
    /// @cost 14
    public float3 ghosts(float2 position, float2 origin, int count = 6, float seed = 0.0, int sides = 6, float scale = 1.0)
    {
        float3 sum = float3(0.0);
        int n = clamp(count, 1, 12);
        float axisAngle = atan2(-origin.y, -origin.x);
        float2 axisDir = length(origin) > 1e-3 ? normalize(-origin) : float2(1.0, 0.0);
        // Ghosts brighten gently when off-centre and fade if the source is very far off-screen.
        float distFromCentre = length(origin);
        float axisFade = smoothstep(1600.0, 500.0, distFromCentre);
        for (int k = 0; k < n; k++)
        {
            float3 r = random3(float2(float(k) * 1.73, seed + 2.31));
            // Place ghosts along the line from origin through centre to the opposite side.
            float t = lerp(0.35, 1.95, (float(k) + 0.3 + r.x * 0.5) / float(n));
            float2 centre = lerp(origin, -origin, t);
            float radius = (18.0 + 46.0 * r.y * r.y) * max(scale, 0.1);
            float soft = max(radius * (0.14 + 0.22 * r.z), 3.0);
            float2 d = position - centre;
            // Slight RGB separation along the optical axis.
            float2 shift = axisDir * (radius * 0.07);
            float gR = iris(d - shift, radius, sides, 0.45, soft, axisAngle);
            float gG = iris(d, radius, sides, 0.45, soft, axisAngle);
            float gB = iris(d + shift, radius, sides, 0.45, soft, axisAngle);
            float3 tint = lerp(float3(1.0), spectral(r.z * 0.85 + float(k) * 0.13), 0.72);
            float weight = (0.18 + 0.35 * (1.0 - r.y)) * (1.0 - 0.35 * abs(t - 1.15));
            sum += float3(gR, gG, gB) * tint * max(weight, 0.05);
        }
        return sum * axisFade;
    }

    /// Subtle chromatic lens-edge crescent arc on the opposite side of the optical axis from
    /// `origin` (classic wide-angle / anamorphic glass reflection).
    /// @cost 3
    public float3 causticArc(float2 position, float2 origin, float radius = 190.0, float width = 22.0, float spread = 0.09)
    {
        float dOrigin = length(origin);
        if (dOrigin < 1.0)
            return float3(0.0);
        float2 dir = origin / dOrigin;
        float2 arcCentre = -origin * 0.75;
        float angle = atan2(-dir.y, -dir.x);
        float show = smoothstep(30.0, 180.0, dOrigin) * smoothstep(1400.0, 450.0, dOrigin);
        return rainbowRing(position - arcCentre, radius, width, spread, 0.9, angle) * show;
    }

    // ---- Dynamic light effects: corona, god rays, sparkle ---------------------------------

    /// Shimmering polar-noise corona around 0, 0..1: seamless around the full circle, drifting
    /// smoothly with `time * speed`.
    /// @cost 6
    public float corona(float2 p, float radius = 160.0, float rays = 14.0, float speed = 0.35, float seed = 0.0)
    {
        float d = length(p);
        float r = max(radius, 1e-3);
        float2 dir = d > 1e-4 ? p / d : float2(1.0, 0.0);
        // Sample 3D simplex on a circle so there is no seam at -PI / +PI.
        float n1 = noise.simplex(float3(dir * max(rays * 0.25, 0.5), time * speed + seed));
        float n2 = noise.simplex(float3(dir * max(rays * 0.6, 1.0) + 7.3, time * speed * 1.4 - seed));
        float pattern = saturate(n1 * 0.65 + n2 * 0.35);
        float radial = pow(r * 0.35 / (d + r * 0.35), 2.0) * saturate(1.0 - d / (r * 1.4));
        return pattern * pattern * radial * 1.6;
    }

    /// Soft volumetric-style shafts radiating from 0, 0..1: drifting angular noise with smooth
    /// distance attenuation.
    /// @cost 6
    public float godRays(float2 p, float radius = 280.0, float density = 8.0, float speed = 0.25, float seed = 0.0)
    {
        float d = length(p);
        float r = max(radius, 1e-3);
        float2 dir = d > 1e-4 ? p / d : float2(1.0, 0.0);
        float2 q = dir * max(density * 0.3, 0.5);
        float shaftA = noise.simplex(float3(q, time * speed + seed));
        float shaftB = noise.simplex(float3(q * 2.1 + 11.7, -time * speed * 0.7 + seed));
        float beams = smoothstep(0.32, 0.88, shaftA * 0.65 + shaftB * 0.35);
        float radial = pow(saturate(1.0 - d / r), 1.6) * smoothstep(0.0, r * 0.08, d);
        return beams * radial;
    }

    /// Crisp 4-point diamond glint with subtle diagonal needles and a hot pinpoint core, 0..1+.
    /// Pass `time` (or `time + id`) to `phase` for a gentle twinkle.
    /// @cost 3
    public float sparkle(float2 p, float size = 48.0, float angle = 0.0, float phase = 0.0)
    {
        float twinkle = 0.75 + 0.25 * sin(phase * 4.5);
        float s = max(size, 1.0) * twinkle;
        float mainCross = cross(p, s, max(s * 0.045, 0.8), angle, 1.8);
        float diagCross = cross(p, s * 0.45, max(s * 0.03, 0.6), angle + PI * 0.25, 2.0) * 0.45;
        float pin = core(p, max(s * 0.14, 1.5), 2.0) * 1.3;
        return mainCross + diagCross + pin;
    }

    // ---- Ready-made presets (linear HDR RGB energy) ---------------------------------------

    /// Full cinematic lens flare in linear RGB: hot core, atmospheric glow, anamorphic streak,
    /// 6-blade starburst, chromatic halo ring, caustic arc and optical-axis iris ghosts.
    /// @cost 28
    public float3 cinematic(float2 position, float2 origin, colour tint = colour(1.0, 0.72, 0.38), float scale = 1.0, float anamorphicAmount = 1.0, float ghostsAmount = 1.0)
    {
        float s = max(scale, 0.1);
        float2 p = position - origin;
        float3 light = float3(0.0);

        float c = core(p, 18.0 * s);
        float g = glow(p, 78.0 * s, 1.65) * 0.55;
        light += hotTint(c + g, tint, 0.85) * (c * 2.2 + g);

        if (anamorphicAmount > 0.0)
        {
            colour streakTint = tint.mixed(colours.skyBlue, 0.45);
            light += anamorphic(p, 420.0 * s, 6.0 * s, streakTint) * (0.85 * anamorphicAmount);
        }

        float spikes = starburst(p, 210.0 * s, 6, 10.0, 0.0);
        light += colours.toLinear(tint.rgb) * spikes * 0.85;
        light += rainbowRing(p, 128.0 * s, 14.0 * s, 0.075) * 0.26;

        if (ghostsAmount > 0.0)
        {
            light += ghosts(position, origin, 6, 3.17, 6, s) * (0.45 * ghostsAmount);
            light += causticArc(position, origin, 190.0 * s, 22.0 * s, 0.09) * (0.22 * ghostsAmount);
        }

        return light;
    }

    /// Warm radiating sun / energy orb in linear RGB: hot core, wide glow, living corona,
    /// god rays and soft optical-axis ghosts.
    /// @cost 24
    public float3 sun(float2 position, float2 origin, colour tint = colour(1.0, 0.82, 0.45), float scale = 1.0)
    {
        float s = max(scale, 0.1);
        float2 p = position - origin;
        float3 linearTint = colours.toLinear(tint.rgb);

        float c = core(p, 28.0 * s, 2.2);
        float g = glow(p, 120.0 * s, 1.45) * 0.7;
        float cor = corona(p, 190.0 * s, 14.0, 0.35);
        float rays = godRays(p, 320.0 * s, 8.0, 0.25) * 0.45;

        float3 light = hotTint(c + g + cor, tint, 0.9) * (c * 2.5 + g);
        light += linearTint * (cor * 0.8 + rays);
        light += ghosts(position, origin, 4, 7.1, 8, s * 0.9) * 0.25;
        return light;
    }

    /// Compact metallic / UI highlight glint in linear RGB: hot sparkle + tiny halo.
    /// @cost 4
    public float3 glint(float2 p, float size = 48.0, colour tint = colours.white, float phase = 0.0)
    {
        float sp = sparkle(p, size, 0.0, phase);
        float g = glow(p, max(size * 0.3, 4.0), 2.0) * 0.35;
        return hotTint(sp + g, tint, 0.85) * (sp + g);
    }
}
