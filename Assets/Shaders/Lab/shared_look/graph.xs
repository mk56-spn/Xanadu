// The reading half of a pair: shows what another stack wrote into two shared declarations.
// Alone it shows the cleared heat (dark) and no rings. Open it with --beside=Lab/shared_paint:
// that stack is drawn after this one, but writes what this one reads, so its systems run first.
import xanadu;

image float heat shared;
list float4 spots[8] shared;
image float4 shown;

system look each pixel px in shown reads heat, spots
{
    float field = heat[uint2(px.screenPixel)];
    float3 tone = lerp(colours.midnightBlue.rgb, colours.hotPink.rgb, saturate(field * 0.5));
    tone = lerp(tone, float3(1), saturate(field - 2) * 0.5);

    // A ring round every spot the writer left, in its hue.
    for (int k = 0; k < 8; k++)
    {
        float4 spot = spots[k];
        if (spot.z <= 0)
            continue;
        float ring = sdf.filled(abs(length(px.screenPixel - spot.xy) - spot.z) - 2, 1);
        tone = lerp(tone, colours.hotPink.hueShifted(spot.w).rgb, ring);
    }
    px.value = float4(tone, 1);
}

present(shown);
