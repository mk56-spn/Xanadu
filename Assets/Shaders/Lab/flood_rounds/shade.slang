// SHADE: each cell coloured by its steps from the source, in bands; walls dark, cells the fill
// never reached grey. The bar along the top is how many rounds the GPU ran this frame, of ROUNDS.
import xanadu;

float4 shade(ItemInput i)
{
    if (i.uv.y < 0.02)
        return i.uv.x < book.ran / float(ROUNDS) ? colours.gold : colours.dimGray;
    uint2 c = min(uint2(i.uv * float2(W, H)), uint2(W - 1, H - 1));
    if (wall(c))
        return colours.midnightBlue;
    uint s = steps[c.y * W + c.x];
    if (s == UNREACHED)
        return colours.slateGray;
    float t = s / float(max(book.ran, 1));
    colour band = lerp(colours.orangeRed, colours.deepSkyBlue, t);
    return frac(s / 8.0) < 0.5 ? band : lerp(band, colours.white, 0.25);
}
