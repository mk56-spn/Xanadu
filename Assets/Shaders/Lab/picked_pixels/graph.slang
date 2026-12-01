// GPU-picked [Pixels] passes via Commands.run(...): `base` renders a procedural scene into `gbuf`
// and writes a GPU command into `next` choosing between `warmGrade` (sampled read + warm grade)
// and `coolNeon` (direct image read + neon edge glow), both sharing one binding layout.
import xanadu;

[Default(0)] uniform int mode;

Image<float4> gbuf;
Image<float4> lit;
[Size(1)] Commands next;

/// Renders the base scene into gbuf and records the GPU-picked [Pixels] command for the box's tiles.
[Pixels]
void base(ItemInput i)
{
    float2 p = i.uv * 2.0 - 1.0;
    float d = length(p - float2(0.35 * sin(time), 0.25 * cos(time * 1.3)));
    float rings = 0.5 + 0.5 * sin(d * 24.0 - time * 4.0);
    float3 col = lerp(float3(0.08, 0.12, 0.22), float3(0.25, 0.75, 0.95), rings * exp(-d * 1.2));
    gbuf[group.pixel] = float4(col, 1.0);

    if (group.pixel.x == 0 && group.pixel.y == 0)
    {
        uint pick = mode > 0 ? uint(mode - 1) & 1 : (uint(time * 0.5) & 1);
        uint2 tiles = (uint2(i.rest.size) + 7) / 8;
        next.set(0, pick, uint3(max(tiles.x, 1u), max(tiles.y, 1u), 1));
        next.use(1);
    }
}

/// Option 0: reads gbuf via sampled() and applies a warm sunset grade.
[Pixels]
void warmGrade(ItemInput i)
{
    float4 c = sampled(gbuf, float2(group.pixel) + 0.5, i.rest.size);
    float3 warm = float3(c.r * 1.35 + 0.15, c.g * 0.85 + 0.05, c.b * 0.45);
    lit[group.pixel] = float4(warm, 1.0);
}

/// Option 1: reads gbuf via sampled() and applies a cool cyan-magenta contrast grade.
[Pixels]
void coolNeon(ItemInput i)
{
    float4 c = sampled(gbuf, float2(group.pixel) + 0.5, i.rest.size);
    float3 cool = float3(c.b * 0.65, c.g * 1.25, c.r * 0.4 + 0.55);
    lit[group.pixel] = float4(cool, 1.0);
}

void graph()
{
    base();
    next.run(warmGrade, coolNeon);
    present(lit);
}
