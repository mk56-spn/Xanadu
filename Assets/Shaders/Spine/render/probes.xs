module render.probes;
using engine.view as view;
using render.shapes as shapes;
using render.lights as lights;
using render.sky as sky;

// Light from all round by probes: a 24 x 4 x 24 grid of points 2 m apart that follows the eye (snapped to the grid, each
// slot keeping its cell as the grid slides, so what it learnt stays). Every frame a quarter of the probes cast 32 rays at
// the shapes, in directions turned anew each time: a ray that meets a shape brings back that point's direct light plus
// what the probes learnt there (so light bounces again and again over frames); one that meets nothing, the sky. Each probe
// keeps first-order spherical harmonics of what it sees, a little of each turn blended in. A point reads the eight probes
// round it, weighted towards those in front of its surface; a probe buried in a sphere or box is left out. Past the grid the light is the sky's alone, a probe of the
// same kind kept after the grid's, and the grid fades into it over its last cell.

const uint ProbesX = 24, ProbesY = 4, ProbesZ = 24;
const uint Probes = ProbesX * ProbesY * ProbesZ;    // the sky's own probe follows them
const uint ProbeRows = Probes + 1;
const uint ProbeRays = 32;
/// Frames a round of the grid takes: each frame one probe in this many casts its rays, so a probe learns over about 20 of
/// its own turns.
const uint ProbeTurns = 4;
const uint TurnProbes = Probes / ProbeTurns;
const uint TurnRays = TurnProbes * ProbeRays;
const float Spacing = 2;
const float FirstHeight = 0.5;   // the lowest layer, over the ground (y down: at y = -0.5)
/// The grid sits this far off whole metres, where walls are built: no probe lies in a wall's face.
const float Aside = 0.35;
/// How far out of its surface a point reads the probes, so one on a probe's plane still reads probes in front of it.
const float ReadOut = 0.5;

/// How much of the old a probe keeps each turn.
[Default(0.95)] uniform float probeKeep;

/// A probe's light as first-order spherical harmonics, a float4 a channel (L00, L1-1, L10, L11 over y, z, x), and the
/// cell it holds (w: 0 until it has one, 2 when it is buried).
struct ProbeLight {
    float4 r;
    float4 g;
    float4 b;
    int4 cell;
};

pool Buffer probeLight { type: ProbeLight, rows: ProbeRows };
pool Buffer probeRays { type: float4, rows: TurnRays };

/// After this, irradianceAt knows the light round any point, a little truer each frame. Call it after the shapes and
/// lights are listed and the sky is filled.
public void UpdateProbes()
{
    CastProbeRays();
    BlendProbes();
    BlendSkyProbe();
}

/// The grid's first cell this frame, round the eye.
int3 gridBase(float3 eye)
{
    int3 at = int3(floor((eye - Aside) / Spacing));
    return int3(at.x - int(ProbesX / 2), 0, at.z - int(ProbesZ / 2));
}

float3 cellPosition(int3 cell)
{
    return float3(cell.x * Spacing + Aside, -FirstHeight - cell.y * Spacing, cell.z * Spacing + Aside);
}

/// `a` into 0 up to `n`. Written with a division: the GPU does not define `%` of a negative number.
int wrap(int a, int n) { int m = a - a / n * n; return m < 0 ? m + n : m; }

/// The row holding `cell`.
uint cellRow(int3 cell) { return (uint(wrap(cell.z, int(ProbesZ))) * ProbesY + uint(cell.y)) * ProbesX + uint(wrap(cell.x, int(ProbesX))); }

/// The cell row `i` holds this frame: the one of the grid's that wraps onto it.
int3 rowCell(uint i, int3 base)
{
    int3 slot = int3(i % ProbesX, (i / ProbesX) % ProbesY, i / (ProbesX * ProbesY));
    return int3(base.x + wrap(slot.x - base.x, int(ProbesX)), slot.y, base.z + wrap(slot.z - base.z, int(ProbesZ)));
}

/// Direction `i` of `n` spread evenly over the sphere (Fibonacci), turned by `turn`.
float3 sphereDirection(uint i, uint n, float turn)
{
    float y = 1 - (i + 0.5) * 2 / n;
    float r = sqrt(max(0.0, 1 - y * y));
    float a = i * 2.3999632 + turn;
    return float3(cos(a) * r, y, sin(a) * r);
}

float4 harmonics(float3 d) { return float4(0.282095, 0.488603 * d.y, 0.488603 * d.z, 0.488603 * d.x); }

/// Irradiance from one probe on normal `n`.
float3 probeIrradiance(ProbeLight p, float3 n)
{
    float4 basis = float4(0.886227, 1.023328 * n.y, 1.023328 * n.z, 1.023328 * n.x);
    return max(float3(dot(p.r, basis), dot(p.g, basis), dot(p.b, basis)), 0.0);
}

/// The light arriving at `at` on a surface facing `n` (irradiance), from the probes round it, `eye` the camera's place.
public float3 irradianceAt(float3 eye, float3 at, float3 n)
{
    int3 base = gridBase(eye);
    float3 read = at + n * ReadOut;
    float3 g = float3((read.x - Aside) / Spacing, (-read.y - FirstHeight) / Spacing, (read.z - Aside) / Spacing);
    int3 low = int3(floor(g));
    float3 f = g - float3(low);
    float3 sum = float3(0, 0, 0);
    float weights = 0;
    for (uint k = 0; k < 8; k++) {
        int3 o = int3(k & 1, (k >> 1) & 1, k >> 2);
        int3 cell = int3(low.x + o.x, clamp(low.y + o.y, 0, int(ProbesY) - 1), low.z + o.z);
        if (cell.x < base.x || cell.x >= base.x + int(ProbesX) || cell.z < base.z || cell.z >= base.z + int(ProbesZ)) continue;
        ProbeLight p = probeLight[cellRow(cell)];
        if (p.cell.w != 1 || any(p.cell.xyz != cell)) continue;
        float3 t = lerp(1 - f, f, float3(o));
        float3 toProbe = cellPosition(cell) - at;
        float facing = dot(normalize(toProbe + n * 1e-3), n) * 0.5 + 0.5;
        float w = t.x * t.y * t.z * (facing * facing + 0.05);
        sum += probeIrradiance(p, n) * w;
        weights += w;
    }
    float3 open = probeIrradiance(probeLight[Probes], n);
    float2 inside = min(g.xz - float2(base.xz), float2(base.xz + int2(ProbesX, ProbesZ)) - 1 - g.xz);
    float grid = saturate(min(inside.x, inside.y));
    return weights <= 1e-5 ? open : lerp(open, sum / weights, grid);
}

/// The direct light leaving a matt surface of `albedo` at `at`, facing `n`: the sun and every point light, each as a
/// point (light bounced on is soft enough).
float3 directLeaving(float3 at, float3 n, float3 albedo)
{
    float3 toSun = sky.sunToward();
    float ns = saturate(dot(n, toSun));
    float3 light = float3(0, 0, 0);
    if (ns > 0 && !shapes.rayBlocked(at, toSun, shapes.RayFar)) light = sky.sunLight() * ns;
    for (uint i = 0, count = lights.LightList.count; i < count; i++) {
        lights.LightRow row = lights.LightList.rows[i];
        float3 d = row.at.xyz - at;
        float far = length(d);
        if (far >= row.at.w) continue;
        float3 to = d / far;
        float nl = saturate(dot(n, to));
        if (nl <= 0 || shapes.rayBlocked(at, to, far)) continue;
        light += row.colour.rgb * lights.lightFalloff(far, row.at.w) * nl;
    }
    return albedo / 3.1415927 * light;
}

/// The light arriving at `o` from along unit `d`: what the nearest shape that way sends back, else the sky.
public float3 lightAlong(float3 o, float3 d, float3 eye)
{
    shapes.RayHit hit = shapes.nearestHit(o, d, shapes.RayFar);
    return hit.distance < 0 ? sky.skyAlong(d) : lightFrom(hit, o, d, eye);
}

/// What the shape a ray met sends back along it.
float3 lightFrom(shapes.RayHit hit, float3 o, float3 d, float3 eye)
{
    float3 n = dot(hit.normal, d) > 0 ? -hit.normal : hit.normal;
    float3 at = o + d * hit.distance + n * 0.01;
    float3 albedo = get<shapes.Material>(hit.id).colour;
    return directLeaving(at, n, albedo) + albedo / 3.1415927 * irradianceAt(eye, at, n);
}

[Threads(TurnRays)]
void CastProbeRays(uint t)
{
    view.View v;
    if (!view.mainView(v)) return;
    uint row = t / ProbeRays * ProbeTurns + frameIndex % ProbeTurns;
    float turn = ((frameIndex * 2654435761u + row * 40503u) & 65535) / 65536.0 * 6.2831853;
    float3 d = sphereDirection(t % ProbeRays, ProbeRays, turn);
    float3 from = cellPosition(rowCell(row, gridBase(v.position)));
    shapes.RayHit hit = shapes.nearestHit(from, d, shapes.RayFar);
    float3 seen = hit.distance < 0 ? sky.skyAlong(d) : (hit.inside ? float3(0, 0, 0) : lightFrom(hit, from, d, v.position));
    probeRays[t] = float4(seen, hit.distance >= 0 && hit.inside ? 1 : 0);
}

/// This frame's probes: what their rays saw blended in. A probe new to its cell takes it whole.
[Threads(TurnProbes)]
void BlendProbes(uint t)
{
    view.View v;
    if (!view.mainView(v)) return;
    uint row = t * ProbeTurns + frameIndex % ProbeTurns;
    int3 cell = rowCell(row, gridBase(v.position));
    float turn = ((frameIndex * 2654435761u + row * 40503u) & 65535) / 65536.0 * 6.2831853;
    float4 r = float4(0, 0, 0, 0), g = r, b = r;
    float buried = 0;
    for (uint k = 0; k < ProbeRays; k++) {
        float3 seen = probeRays[t * ProbeRays + k].rgb;
        buried += probeRays[t * ProbeRays + k].w;
        float4 basis = harmonics(sphereDirection(k, ProbeRays, turn)) * (4 * 3.1415927 / ProbeRays);
        r += seen.r * basis;
        g += seen.g * basis;
        b += seen.b * basis;
    }
    ProbeLight p = probeLight[row];
    float keep = p.cell.w == 0 || any(p.cell.xyz != cell) ? 0 : saturate(probeKeep);
    p.r = lerp(r, p.r, keep);
    p.g = lerp(g, p.g, keep);
    p.b = lerp(b, p.b, keep);
    // a probe inside a solid sees only its own inside: no point reads it
    p.cell = int4(cell, buried > ProbeRays / 4 ? 2 : 1);
    probeLight[row] = p;
}

/// The sky's own probe: what a point with nothing round it sees.
void BlendSkyProbe()
{
    float4 r = float4(0, 0, 0, 0), g = r, b = r;
    for (uint k = 0; k < 128; k++) {
        float3 d = sphereDirection(k, 128, 0);
        float3 seen = sky.skyAlong(d);
        float4 basis = harmonics(d) * (4 * 3.1415927 / 128);
        r += seen.r * basis;
        g += seen.g * basis;
        b += seen.b * basis;
    }
    ProbeLight p;
    p.r = r;
    p.g = g;
    p.b = b;
    p.cell = int4(0, 0, 0, 1);
    probeLight[Probes] = p;
}
