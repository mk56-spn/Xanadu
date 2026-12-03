// SHADE: a bar for each way against levelsOne (jumpOne, levelMany, jumpMany, top to bottom): green when it sized every
// node the same, red when it didn't, its length the share that agree.
import xanadu;

float4 shade(ItemInput i)
{
    uint way = min(uint(i.uv.y * 3), 2u);
    if (frac(i.uv.y * 3) > 0.8)
        return colours.midnightBlue;
    uint wrong = results[way + 1];
    if (i.uv.x > 1 - wrong / float(N))
        return colours.dimGray;
    return wrong == 0 ? colours.limeGreen : colours.orangeRed;
}
