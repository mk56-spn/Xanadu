// GPU-picked pixel systems, launched by a block of commands: `base` renders a procedural scene into `gbuf`
// and writes a GPU command into `next` choosing between `warmGrade` (sampled read + warm grade)
// and `coolNeon` (direct image read + neon edge glow), both sharing one binding layout.
import xanadu;

uniform int mode = 0;

image float4 gbuf;
image float4 lit;
block Commands next[1];

/// Renders the base scene into gbuf and records the GPU-picked [Pixels] command for the box's tiles.
system base each pixel px in gbuf writes next
{
    float2 p = px.uv * 2.0 - 1.0;
    float d = length(p - float2(0.35 * sin(time), 0.25 * cos(time * 1.3)));
    float rings = 0.5 + 0.5 * sin(d * 24.0 - time * 4.0);
    float3 col = lerp(float3(0.08, 0.12, 0.22), float3(0.25, 0.75, 0.95), rings * exp(-d * 1.2));
    px.value = float4(col, 1.0);

    if (px.at.x == 0 && px.at.y == 0)
    {
        uint pick = mode > 0 ? uint(mode - 1) & 1 : (uint(time * 0.5) & 1);
        uint2 tiles = (uint2(px.size) + 7) / 8;
        next.set(0, pick, uint3(max(tiles.x, 1u), max(tiles.y, 1u), 1));
        next.use(1);
    }
}

/// Option 0: reads gbuf via sampled() and applies a warm sunset grade.
system warmGrade launched by next each pixel px in lit reads gbuf
{
    float4 c = sampled(gbuf, float2(px.at) + 0.5, px.size);
    float3 warm = float3(c.r * 1.35 + 0.15, c.g * 0.85 + 0.05, c.b * 0.45);
    px.value = float4(warm, 1.0);
}

/// Option 1: reads gbuf via sampled() and applies a cool cyan-magenta contrast grade.
system coolNeon launched by next each pixel px in lit reads gbuf
{
    float4 c = sampled(gbuf, float2(px.at) + 0.5, px.size);
    float3 cool = float3(c.b * 0.65, c.g * 1.25, c.r * 0.4 + 0.55);
    px.value = float4(cool, 1.0);
}

present(lit);
