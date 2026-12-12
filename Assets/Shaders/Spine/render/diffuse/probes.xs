module render.diffuse.probes;
use engine.view;
use render.lit;
use render.shapes;
use render.sky.sky;
use render.hits;
use render.lights.clustered;

// Light from all round by probes: a 24 x 4 x 24 grid of points 2 m apart that follows the eye (snapped to the grid,
// each slot keeping its cell as the grid slides, so what it learnt stays). Every frame a quarter of the probes cast 32
// rays at the shapes, in directions turned anew each time: a ray that meets a shape brings back that point's direct
// light plus what the probes learnt there (so light bounces again and again over frames); one that meets nothing, the
// sky. Each probe keeps first-order spherical harmonics of what it sees, a little of each turn blended in. A pixel
// reads the eight probes round it, weighted towards those in front of its surface. Past the grid the light is the sky's
// alone, a probe of the same kind kept after the grid's (probes[Probes]), and the grid fades into it over its last
// cell.

public const uint ProbesX = 24u;
public const uint ProbesY = 4u;
public const uint ProbesZ = 24u;
public const uint Probes = 2304u;           // 24 * 4 * 24; the sky's own probe follows them
public const uint ProbeRays = 32u;
/// Frames a round of the grid takes: each frame one probe in this many casts its rays, so a probe learns over about
/// 20 of its own turns, a third of a second at 240 Hz.
public const uint ProbeTurns = 4u;
public const float ProbeSpacing = 2.0;
public const float ProbeFirstHeight = 0.5;  // the lowest layer, over the ground (y down: at y = -0.5)

/// Hysteresis: how much of the old a probe keeps each turn.
[Default(0.95)] uniform float probeKeep;

/// A probe's light as first-order spherical harmonics, a float4 a channel (L00, L1-1, L10, L11 over y, z, x), and the
/// cell it holds (w: 0 until it has one).
public struct ProbeLight {
    float4 r;
    float4 g;
    float4 b;
    int4 cell;
};

/// The grid's first cell this frame, round the eye.
int3 probesBase(float3 eye)
{
    int3 at = int3(floor(eye / ProbeSpacing));
    return int3(at.x - int(ProbesX >> 1u), 0, at.z - int(ProbesZ >> 1u));
}

float3 probeAt(int3 cell) { return float3(cell.x * ProbeSpacing, -ProbeFirstHeight - cell.y * ProbeSpacing, cell.z * ProbeSpacing); }

int probesWrap(int a, int n) { int m = a % n; return m < 0 ? m + n : m; }

/// The slot holding `cell`.
uint probesSlot(int3 cell)
{
    return (uint(probesWrap(cell.z, int(ProbesZ))) * ProbesY + uint(cell.y)) * ProbesX + uint(probesWrap(cell.x, int(ProbesX)));
}

/// Irradiance from probe `p` on normal `n`.
float3 probeIrradiance(ProbeLight p, float3 n)
{
    float4 basis = float4(0.886227, 1.023328 * n.y, 1.023328 * n.z, 1.023328 * n.x);
    return max(float3(dot(p.r, basis), dot(p.g, basis), dot(p.b, basis)), 0.0);
}

/// Irradiance at `at` on normal `n` from the probes round it; the sky's where it lies past the grid.
float3 probesIrradiance(ProbeLight* probes, float3 eye, float3 at, float3 n)
{
    int3 base = probesBase(eye);
    float3 g = float3(at.x / ProbeSpacing, (-at.y - ProbeFirstHeight) / ProbeSpacing, at.z / ProbeSpacing);
    int3 lo = int3(floor(g));
    float3 f = g - float3(lo);
    float3 sum = float3(0.0, 0.0, 0.0);
    float weights = 0.0;
    for (uint k = 0u; k < 8u; k++) {
        int3 o = int3(k & 1u, (k >> 1u) & 1u, k >> 2u);
        int3 cell = int3(lo.x + o.x, clamp(lo.y + o.y, 0, int(ProbesY) - 1), lo.z + o.z);
        if (cell.x < base.x || cell.x >= base.x + int(ProbesX) || cell.z < base.z || cell.z >= base.z + int(ProbesZ)) continue;
        ProbeLight p = probes[probesSlot(cell)];
        if (p.cell.w == 0 || any(p.cell.xyz != cell)) continue;
        float3 t = lerp(1.0 - f, f, float3(o));
        float3 toProbe = probeAt(cell) - at;
        float facing = dot(normalize(toProbe + n * 1e-3), n) * 0.5 + 0.5;
        float w = t.x * t.y * t.z * (facing * facing + 0.05);
        sum += probeIrradiance(p, n) * w;
        weights += w;
    }
    float3 open = probeIrradiance(probes[Probes], n);
    float2 inside = min(g.xz - float2(base.xz), float2(base.xz + int2(ProbesX, ProbesZ)) - 1.0 - g.xz);
    float grid = saturate(min(inside.x, inside.y));
    return weights <= 1e-5 ? open : lerp(open, sum / weights, grid);
}

/// Direction `i` of `n` spread evenly over the sphere (Fibonacci), turned by `turn`.
float3 probesDirection(uint i, uint n, float turn)
{
    float y = 1.0 - (float(i) + 0.5) * 2.0 / float(n);
    float r = sqrt(max(0.0, 1.0 - y * y));
    float a = float(i) * 2.3999632 + turn;
    return float3(cos(a) * r, y, sin(a) * r);
}

/// The lanes sharing a probe's rays, side by side in a wave: each casts every ProbeLanes-th ray, and their sums meet
/// by shuffles.
public const uint ProbeLanes = 8u;

/// Threads a frame: this turn's probes, ProbeLanes each.
public const uint ProbeThreads = 4608u;     // Probes / ProbeTurns * ProbeLanes

/// `v` summed over the ProbeLanes lanes of this lane's probe.
float4 probesLanesSum(float4 v)
{
    uint lane = WaveGetLaneIndex();
    for (uint m = 1u; m < ProbeLanes; m <<= 1u)
        v += WaveReadLaneAt(v, lane ^ m);
    return v;
}

/// ProbeLanes threads a probe, for this frame's turn of the grid: the probe's cell this frame, its rays, and what they
/// saw blended in. A probe new to its cell waits for its turn (at most ProbeTurns - 1 frames), and until then the
/// pixels reading it pass it by (its cell isn't theirs).
system probes_update
    after shapes_spheres, shapes_capsules, shapes_sheets, shapes_patches, lights_gather, view_find
    each t < ProbeThreads
{
    list ProbeLight probes[2305];   // Probes, then the sky's
    uint view = view_find.found[0];
    if (view == 0u) return;
    uint i = t / ProbeLanes * ProbeTurns + frameIndex % ProbeTurns, lane = t % ProbeLanes;
    float3 eye = get<View>(view - 1u).eye.xyz;
    int3 base = probesBase(eye);
    uint row = i / ProbesX, layer = i / (ProbesX * ProbesY);
    int3 slot = int3(i % ProbesX, row % ProbesY, layer);
    int3 cell = int3(base.x + probesWrap(slot.x - base.x, int(ProbesX)), slot.y, base.z + probesWrap(slot.z - base.z, int(ProbesZ)));
    ProbeLight p = probes[i];
    bool fresh = p.cell.w == 0 || any(p.cell.xyz != cell);

    float3 at = probeAt(cell);
    uint shapeCount = min(shapes_clear.count[0], ShapesMost);
    uint lightCount = min(lights_clear.count[0], LightsMost);
    float turn = float((frameIndex * 2654435761u + i * 40503u) & 65535u) / 65536.0 * 6.2831853;
    float4 r = float4(0.0, 0.0, 0.0, 0.0), g = r, b = r;
    for (uint k = lane; k < ProbeRays; k += ProbeLanes) {
        float3 d = probesDirection(k, ProbeRays, turn);
        ShapeHit hit = shapesNearest(shapes_clear.shapes, shapeCount, shapes_clear.patchPoints, at, d, ShapesFar);
        float3 seen;
        if (hit.t < 0.0) {
            seen = sky(d);
        } else {
            float3 hp = at + d * hit.t;
            float3 hn = dot(hit.normal, d) > 0.0 ? -hit.normal : hit.normal;
            float3 albedo = has<Finish>(hit.id) ? get<Finish>(hit.id).albedo.rgb : float3(0.5, 0.5, 0.5);
            float3 lifted = hp + hn * 0.01;
            seen = hitDirect(lifted, hn, albedo, shapes_clear.shapes, shapeCount, shapes_clear.patchPoints, lights_clear.lights, lightCount)
                + albedo / 3.1415927 * probesIrradiance(probes, eye, lifted, hn);
        }
        float4 basis = float4(0.282095, 0.488603 * d.y, 0.488603 * d.z, 0.488603 * d.x) * (4.0 * 3.1415927 / float(ProbeRays));
        r += seen.r * basis;
        g += seen.g * basis;
        b += seen.b * basis;
    }
    r = probesLanesSum(r);
    g = probesLanesSum(g);
    b = probesLanesSum(b);
    if (lane != 0u) return;
    float keep = fresh ? 0.0 : saturate(probeKeep);
    p.r = lerp(r, p.r, keep);
    p.g = lerp(g, p.g, keep);
    p.b = lerp(b, p.b, keep);
    p.cell = int4(cell, 1);
    probes[i] = p;
}

/// One thread: the sky's own probe, what a point with nothing round it sees (256 rays, the same every frame).
system probes_sky
    after probes_update
    once
{
    float4 r = float4(0.0, 0.0, 0.0, 0.0), g = r, b = r;
    for (uint k = 0u; k < 256u; k++) {
        float3 d = probesDirection(k, 256u, 0.0);
        float3 seen = sky(d);
        float4 basis = float4(0.282095, 0.488603 * d.y, 0.488603 * d.z, 0.488603 * d.x) * (4.0 * 3.1415927 / 256.0);
        r += seen.r * basis;
        g += seen.g * basis;
        b += seen.b * basis;
    }
    ProbeLight p;
    p.r = r;
    p.g = g;
    p.b = b;
    p.cell = int4(0, 0, 0, 1);
    probes_update.probes[Probes] = p;
}
