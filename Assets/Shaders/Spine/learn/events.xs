module learn.events;
use engine.item;
import xanadu.art;

// Events (Docs/xslang/spine.md §9.4d): 3000 threads emit a Ping each, every seventh a second one, in whatever order
// the GPU runs them; the consumer sees them sorted by sender. The strip paints the order it saw them in, a cell an
// event, coloured by sender: a smooth sweep of colour means the order held.

event Ping { uint from; float second; }

public tag EventsStrip;

const uint PingSenders = 3000u;
const uint StripColumns = 64u;

/// One thread: the strip over the whole screen.
system events_start once
{
    list uint state[1]; // strip id + 1

    if (state[0] == 0u) {
        let s = spawn;
        add EventsStrip to s;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to s;
        add Target(FinalFrame) to s;
        add DrawOrder(0u) to s;
        state[0] = s.id + 1u;
        return;
    }
    at<DrawRect>(state[0] - 1u)->rect = float4(0.0, 0.0, screenSize.x, screenSize.y);
}

system events_send each i < 3000
{
    emit Ping(from: i, second: 0.0);
    if ((i % 7u) == 0u)
        emit Ping(from: i, second: 1.0);
}

/// Writes down who sent each event, in the order it was handed them.
system events_take each event p of Ping
{
    list uint seen[4096];

    seen[_tid.x] = p.from + 1u + (p.second > 0.5 ? 0x80000000u : 0u);
}

system events_strip_look
    each fragment px of entity e with EventsStrip
{
    ItemInput i = itemInput(px);
    uint rows = (PingSenders + PingSenders / 7u + 1u + StripColumns - 1u) / StripColumns;
    uint2 cell = uint2(i.uv * float2(float(StripColumns), float(rows)));
    uint k = cell.y * StripColumns + cell.x;
    uint s = events_take.seen[k];
    float3 rgb = float3(0.05, 0.05, 0.06);
    if (s != 0u) {
        float t = float((s & 0x7FFFFFFFu) - 1u) / float(PingSenders);
        rgb = 0.5 + 0.5 * cos(6.2831853 * (t + float3(0.0, 0.33, 0.67)));
        if ((s & 0x80000000u) != 0u) rgb *= 0.55;
    }
    float2 f = frac(i.uv * float2(float(StripColumns), float(rows)));
    rgb *= step(0.06, f.x) * step(0.06, f.y) * 0.85 + 0.15;
    merge float4(rgb, 1.0) into e.target with blend mix;
}
