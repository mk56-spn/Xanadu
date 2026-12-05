// SHADE: the bars whichever pass the GPU picked lit; the dark ones it left out.
import xanadu;

float4 shade(ItemInput i)
{
    uint bar = min(uint(i.uv.x * BARS), BARS - 1);
    float4 lit = bars[bar];
    colour sky = lerp(colours.midnightBlue, colours.black, i.uv.y);
    bool inside = 1 - i.uv.y < lit.a && frac(i.uv.x * BARS) > 0.15;
    return inside ? float4(lit.rgb, 1) : sky;
}
