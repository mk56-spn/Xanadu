// xanadu.beams: lasers, concert spotlights, sweeping volumetric cones, waving
// energy ribbons and braided plasma arcs, all under `beams.`.
//
// Like `xanadu.flare`, every piece works in pixels (`canvas.centred`) and
// returns either an unbounded linear intensity (`float`) or linear HDR RGB
// energy (`float3`). Layer beams and flares together with `+`, then finish
// with `flare.toColour`:
//
//     float3 light = float3(0);
//     light += beams.lightCone(p, float2(-260, -200), 1.05, colours.cyan);
//     light += beams.laserHit(p, float2(-220, 60), float2(220, -40), colours.hotPink);
//     return flare.toColour(light, flare.edgeFade(i.canvas)) * i.colour;
//
// Written by Gemini 4 Neon.
module beams;
import xanadu.stage;
import xanadu.math;
import xanadu.colour;
import xanadu.colours;
import xanadu.noise;
import xanadu.flare;

public namespace beams
{
    // ---- Geometry helper ------------------------------------------------------------------

    /// Distance in pixels from `p` to the line segment `a..b`, with `along` set to 0..1
    /// along the segment from `a` to `b`.
    /// @cost 1
    public float segment(float2 p, float2 a, float2 b, out float along)
    {
        float2 pa = p - a;
        float2 ba = b - a;
        along = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
        return length(pa - ba * along);
    }

    // ---- Lasers ---------------------------------------------------------------------------

    /// Sharp glowing laser beam from `a` to `b`, 0..1+: tight hot core `width` px wide inside
    /// an inverse-power outer `glow` halo. Set `flicker` 0..1 for subtle high-frequency pulse.
    /// @cost 3
    public float laser(float2 p, float2 a, float2 b, float width = 6.0, float glow = 32.0, float flicker = 0.0)
    {
        float t;
        float d = segment(p, a, b, t);
        float w = max(width * 0.5, 0.5);
        float g = max(glow, 1.0);
        float core = exp(-pow(d / w, 2.0));
        float aura = pow(g * 0.25 / (d + g * 0.25), 2.1) * saturate(1.0 - d / (g * 2.5));
        float pulse = 1.0;
        if (flicker > 0.0)
        {
            float n = 0.5 + 0.5 * sin(time * 42.0 + t * 14.0) * sin(time * 27.0 - t * 6.0);
            pulse = lerp(1.0, 0.72 + 0.55 * n, saturate(flicker));
        }
        return (core * 1.8 + aura * 0.85) * pulse;
    }

    /// Complete tinted laser beam in linear HDR RGB: hot white core, travelling energy pulse,
    /// emitter glow at `a` and a hot impact flare + sparkle at `b`.
    /// @cost 8
    public float3 laserHit(float2 p, float2 a, float2 b, colour tint = colour(1.0, 0.2, 0.45), float width = 6.0, float glow = 34.0, float hitSize = 26.0, float flicker = 0.15)
    {
        float t;
        float d = segment(p, a, b, t);
        float beam = laser(p, a, b, width, glow, flicker);
        // Subtle bright surge racing from emitter to target.
        float surge = exp(-pow((frac(t - time * 1.8) - 0.5) * 4.5, 2.0)) * exp(-pow(d / max(width * 1.4, 1.0), 2.0));
        float energy = beam + surge * 0.65;
        float3 light = flare.hotTint(energy, tint, 0.88) * energy;

        // Emitter bloom at a, bright impact core + sparkle at b.
        float emit = flare.core(p - a, max(width * 2.2, 4.0)) * 0.9;
        float hitCore = flare.core(p - b, max(hitSize * 0.5, 3.0)) * 1.8;
        float hitGlow = flare.glow(p - b, max(hitSize * 2.2, 8.0), 1.8) * 0.55;
        float hitSpark = flare.sparkle(p - b, max(hitSize * 2.0, 10.0), time * 0.6, time * 2.0) * 0.55;
        float hitEnergy = emit + hitCore + hitGlow + hitSpark;
        light += flare.hotTint(hitEnergy, tint, 0.9) * hitEnergy;
        return light;
    }

    // ---- Volumetric spotlights & cones ----------------------------------------------------

    /// Volumetric concert spotlight cone from `origin` pointing along `angle` radians, 0..1:
    /// half-width `spread` radians, reaching `range` px, with soft edges and optional drifting
    /// dusty shafts (`dust` 0..1).
    /// @cost 5
    public float spotlight(float2 p, float2 origin, float angle, float spread = 0.22, float range = 480.0, float softness = 0.35, float dust = 0.35, float seed = 0.0)
    {
        float2 rel = p - origin;
        float2 dir = float2(cos(angle), sin(angle));
        float2 side = float2(-dir.y, dir.x);
        float along = dot(rel, dir);
        if (along <= -8.0)
            return 0.0;
        float across = abs(dot(rel, side));
        float r = max(range, 1.0);
        // Cone widens linearly with distance from the lamp aperture.
        float halfWidth = max(along, 0.0) * tan(clamp(spread, 0.01, 1.35)) + 5.0;
        float edge = 1.0 - smoothstep(halfWidth * (1.0 - saturate(softness)), halfWidth * (1.0 + saturate(softness) * 0.6), across);
        float startFade = smoothstep(-4.0, 18.0, along);
        float distFade = pow(saturate(1.0 - max(along, 0.0) / r), 1.5) * (r * 0.35 / (max(along, 0.0) + r * 0.35));
        float cone = edge * startFade * distFade;
        if (dust > 0.0 && cone > 1e-4)
        {
            float2 uv = float2(dot(rel, side) / max(halfWidth, 1.0), along / r);
            float nA = noise.simplex(float3(uv * float2(3.5, 2.0) + float2(0.0, -time * 0.22), seed + time * 0.12));
            float nB = noise.simplex(float3(uv * float2(7.0, 4.0) + float2(time * 0.08, -time * 0.35), seed + 5.7));
            float haze = 0.55 + 0.9 * (nA * 0.65 + nB * 0.35);
            cone *= lerp(1.0, haze, saturate(dust));
        }
        return cone;
    }

    /// Tinted volumetric spotlight in linear HDR RGB, including a bright lamp source at `origin`.
    /// @cost 7
    public float3 lightCone(float2 p, float2 origin, float angle, colour tint = colour(0.4, 0.78, 1.0), float spread = 0.22, float range = 480.0, float dust = 0.4, float seed = 0.0)
    {
        float cone = spotlight(p, origin, angle, spread, range, 0.35, dust, seed);
        float lamp = flare.core(p - origin, 14.0) * 1.4 + flare.glow(p - origin, 48.0, 1.8) * 0.35;
        float3 light = colours.toLinear(tint.rgb) * cone * 1.15;
        light += flare.hotTint(lamp, tint, 0.85) * lamp;
        return light;
    }

    /// Animated sweeping searchlight from `origin`, swinging `sweepArc` radians around `baseAngle`.
    /// @cost 5
    public float sweep(float2 p, float2 origin, float baseAngle, float sweepArc = 0.65, float speed = 0.9, float spread = 0.16, float range = 520.0, float seed = 0.0)
    {
        float a = baseAngle + sin(time * speed + seed * TAU) * sweepArc;
        return spotlight(p, origin, a, spread, range, 0.35, 0.35, seed);
    }

    /// Concert fan of `count` volumetric beams radiating from `origin`, swaying gently together.
    /// @cost 18
    public float fan(float2 p, float2 origin, int count = 5, float baseAngle = 1.5707963, float fanArc = 1.1, float spread = 0.075, float range = 480.0, float speed = 0.8)
    {
        int n = clamp(count, 1, 9);
        float sway = sin(time * speed) * 0.25;
        float sum = 0.0;
        for (int k = 0; k < n; k++)
        {
            float fracIdx = n > 1 ? float(k) / float(n - 1) - 0.5 : 0.0;
            float a = baseAngle + fracIdx * fanArc + sway * (0.6 + 0.4 * abs(fracIdx));
            sum += spotlight(p, origin, a, spread, range, 0.35, 0.3, float(k) * 3.1);
        }
        return sum;
    }

    // ---- Energy ribbons & braided plasma arcs ---------------------------------------------

    /// Sinusoidal energy ribbon waving between `a` and `b`, 0..1+: `wave` px sideways swing,
    /// `freq` waves along its span, tapering smoothly at both ends (`taper` 0..1).
    /// @cost 4
    public float ribbon(float2 p, float2 a, float2 b, float width = 10.0, float wave = 24.0, float freq = 3.0, float speed = 3.0, float taper = 0.75)
    {
        float2 ba = b - a;
        float span = max(length(ba), 1e-3);
        float2 dir = ba / span;
        float2 side = float2(-dir.y, dir.x);
        float2 rel = p - a;
        float t = dot(rel, dir) / span;
        if (t < -0.05 || t > 1.05)
            return 0.0;
        float tc = saturate(t);
        float env = sin(PI * tc);
        float offset = sin(tc * freq * TAU - time * speed) * wave * env;
        float d = abs(dot(rel, side) - offset);
        float endFade = smoothstep(-0.04, 0.04, t) * (1.0 - smoothstep(0.96, 1.04, t));
        float w = max(width * lerp(1.0, 0.2 + 0.8 * env, saturate(taper)), 0.8);
        float core = exp(-pow(d / (w * 0.5), 2.0));
        float glow = exp(-pow(d / (w * 2.6), 2.0)) * 0.45;
        return (core * 1.4 + glow) * endFade;
    }

    /// Multi-strand braided plasma arc in linear HDR RGB flowing from `a` to `b`: a hot centre
    /// filament wrapped by two turbulent ribbons and glowing anchor points at both ends.
    /// @cost 12
    public float3 plasma(float2 p, float2 a, float2 b, colour tint = colour(0.35, 0.75, 1.0), float width = 8.0, float turbulence = 26.0, float speed = 4.0, float seed = 0.0)
    {
        float2 ba = b - a;
        float span = max(length(ba), 1e-3);
        float2 dir = ba / span;
        float2 side = float2(-dir.y, dir.x);
        float2 rel = p - a;
        float t = dot(rel, dir) / span;
        float tc = saturate(t);
        float env = sin(PI * tc);
        float endFade = smoothstep(-0.05, 0.05, t) * (1.0 - smoothstep(0.95, 1.05, t));

        // Noise displacement pinned cleanly to 0 at both endpoints.
        float n1 = (noise.simplex(float2(tc * 3.5 - time * speed * 0.35, seed + 1.3)) - 0.5) * 2.0;
        float n2 = (noise.simplex(float2(tc * 7.0 + time * speed * 0.5, seed + 9.7)) - 0.5) * 2.0;
        float across = dot(rel, side);

        float dMain = abs(across - (n1 * turbulence + n2 * turbulence * 0.35) * env);
        float dStrandA = abs(across - (sin(tc * 12.0 - time * speed) * turbulence * 0.55 + n1 * turbulence * 0.4) * env);
        float dStrandB = abs(across - (-sin(tc * 10.0 + time * speed * 0.85) * turbulence * 0.5 + n2 * turbulence * 0.45) * env);

        float w = max(width * 0.5, 0.8);
        float mainCore = exp(-pow(dMain / w, 2.0)) * 1.6 + exp(-pow(dMain / (w * 4.5), 2.0)) * 0.5;
        float strands = (exp(-pow(dStrandA / (w * 0.65), 2.0)) + exp(-pow(dStrandB / (w * 0.65), 2.0))) * 0.75;
        float energy = (mainCore + strands) * endFade;

        float3 light = flare.hotTint(energy, tint, 0.85) * energy;
        float ends = flare.core(p - a, max(width * 2.0, 6.0)) + flare.core(p - b, max(width * 2.0, 6.0));
        light += flare.hotTint(ends * 1.4, tint, 0.9) * ends * 1.3;
        return light;
    }

    // ---- Ready-made preset ----------------------------------------------------------------

    /// Twin crossed concert spotlight rigs from the top corners of `size` in linear HDR RGB,
    /// sweeping smoothly across the stage.
    /// @cost 20
    public float3 stageShow(float2 p, float2 size, colour leftTint = colour(0.25, 0.8, 1.0), colour rightTint = colour(1.0, 0.25, 0.75), float speed = 1.0)
    {
        float2 topLeft = float2(-size.x * 0.42, -size.y * 0.48);
        float2 topRight = float2(size.x * 0.42, -size.y * 0.48);
        float reach = max(size.x, size.y) * 1.15;

        float3 light = float3(0.0);
        float leftA = sweep(p, topLeft, 1.05, 0.42, 0.85 * speed, 0.14, reach, 0.1);
        float leftB = sweep(p, topLeft, 1.32, 0.35, 1.15 * speed, 0.08, reach, 0.6);
        float rightA = sweep(p, topRight, PI - 1.05, 0.42, 0.85 * speed, 0.14, reach, 0.4);
        float rightB = sweep(p, topRight, PI - 1.32, 0.35, 1.15 * speed, 0.08, reach, 0.9);

        light += colours.toLinear(leftTint.rgb) * (leftA * 0.85 + leftB * 0.65);
        light += colours.toLinear(rightTint.rgb) * (rightA * 0.85 + rightB * 0.65);

        // Bright fixture lamps in both corners.
        float lampL = flare.core(p - topLeft, 16.0) * 1.5 + flare.glow(p - topLeft, 65.0, 1.7) * 0.4;
        float lampR = flare.core(p - topRight, 16.0) * 1.5 + flare.glow(p - topRight, 65.0, 1.7) * 0.4;
        light += flare.hotTint(lampL, leftTint, 0.85) * lampL;
        light += flare.hotTint(lampR, rightTint, 0.85) * lampR;
        return light;
    }
}
