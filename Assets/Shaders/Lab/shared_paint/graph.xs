// The writing half of a pair: two shared declarations, the frame's, and nothing drawn of its own.
// `heat` is the screen's size: a field of blobs drifting over this item's box. `spots` says where
// each blob is on the screen this frame. Lab/shared_look shows them; open it with
// --beside=Lab/shared_paint (this stack drawn after it) and the runner still runs this one first.
import xanadu;

image float heat shared;
list float4 spots[8] shared;

const int BLOBS = 6;

/// Where blob `k` is, in pixels from the item's centre.
float2 blob(int k, float2 size)
{
    float a = k * TAU / BLOBS + time * (0.4 + 0.09 * k);
    return float2(cos(a), sin(a * 1.3)) * size * 0.32;
}

system paint each pixel px in heat writes spots
{
    float field = 0;
    for (int k = 0; k < BLOBS; k++)
    {
        float2 d = px.centred - blob(k, px.size);
        field += 2600 / (dot(d, d) + 1);
    }
    px.value = field;

    // A thread a blob says where it is on the screen: its place, its ring's radius, its hue.
    if (px.at.y == 0 && px.at.x < BLOBS)
    {
        int k = int(px.at.x);
        spots[k] = float4(px.screenPixel - px.centred + blob(k, px.size), 36 + 10 * k, float(k) / BLOBS);
    }
}
