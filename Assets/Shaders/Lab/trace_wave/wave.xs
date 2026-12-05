// A pixel system in tiles of 8 × 8 threads. A tile's threads may share groupshared memory and wait
// for each other (GroupMemoryBarrierWithGroupSync): load what the tile needs once, then all read
// it. `group` says where a thread sits: group.thread in its tile, group.place the tile's. It
// writes a colour and a depth (pixels into the screen) a pixel, and present shows them, the
// depth putting it in front of or behind what else the item draws.
import xanadu;

image float4 shown;
image float depth;

groupshared float wave[8];

system sea each pixel px in shown writes depth
{
    // One thread a column loads, everyone reads.
    if (group.thread.y == 0)
        wave[group.thread.x] = sin(time * 2 + (group.place.x * 8 + group.thread.x) * 0.05) * 60;
    GroupMemoryBarrierWithGroupSync();

    float d = px.centred.y - wave[group.thread.x];
    depth[px.at] = d;
    px.value = lerp(colours.midnightBlue, colours.skyBlue, saturate(0.5 - d / 200));
}

present(shown, depth);
