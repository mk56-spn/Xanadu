// SHADE: a bar for each way against sizeLevels: green when it sized every node the same, red when it didn't, its
// length the share of nodes that agree. The thin bar under them is how many rounds sizeJumping took, of the tree's
// depth plus one.
import xanadu;

float4 shade(ItemInput i)
{
    uint way = uint(i.uv.y * 4);
    if (way == 3)
    {
        uint depth = levelStarts[31] + 1;
        bool lit = i.uv.x < results[4] / float(max(depth, 1u) * 2) && frac(i.uv.y * 4) < 0.3;
        return lit ? colours.gold : colours.midnightBlue;
    }
    if (frac(i.uv.y * 4) > 0.8)
        return colours.midnightBlue;
    uint wrong = results[way + 1];
    float agree = 1 - wrong / float(NODES);
    if (i.uv.x > agree)
        return colours.dimGray;
    return wrong == 0 ? colours.limeGreen : colours.orangeRed;
}
