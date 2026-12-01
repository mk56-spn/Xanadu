// BUILD, indirect compute dispatch: `gather` collects a GPU-decided number of active bars into a
// Gathered<uint>, `paint` runs [Pass(32, over: active)] indirectly (only over the gathered bars),
// and `tint` runs [Pass(32, groups: accentGroups)] indirectly by workgroup count.
import xanadu;

static const uint BARS = 256;

[Size(BARS)] List<float4> bars;
[Size(BARS)] Gathered<uint> active;
Stored<uint> accentGroups;

/// Every bar dark and active list reset before the indirect passes light the active ones.
[Pass(over: BARS)]
void clear(uint i)
{
    bars[i] = 0;
    if (i == 0)
        active.clear();
}

/// Picks how many bars are active on the GPU (wave across the frame) and how many groups to tint.
[Pass(over: BARS)]
void gather(uint i)
{
    uint limit = 48 + uint((0.5 + 0.5 * sin(time * 2.0)) * 160.0);
    if (i < limit)
        active.add(i);
    if (i == 0)
        accentGroups = 2;
}

/// Indirect over a Gathered block: only threads for gathered bars run.
[Pass(32, over: active)]
void paint(uint i)
{
    uint idx = active[i];
    float x = idx / float(BARS);
    float h = 0.35 + 0.45 * (0.5 + 0.5 * sin(x * 18.0 - time * 3.0));
    bars[idx] = float4(lerp(colours.deepSkyBlue, colours.mediumSpringGreen, x).rgb, h);
}

/// Indirect by workgroup count: highlights the first accentGroups * 32 bars in gold.
[Pass(32, groups: accentGroups)]
void tint(uint i)
{
    if (i < BARS && bars[i].a > 0)
        bars[i].rgb = lerp(bars[i].rgb, colours.gold.rgb, 0.7);
}

void graph()
{
    clear();
    gather();
    paint();
    tint();
}
