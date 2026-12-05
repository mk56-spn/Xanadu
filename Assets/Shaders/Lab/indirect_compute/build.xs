// BUILD, counts the GPU decides: `gather` collects a GPU-decided number of active bars into
// `active`, counting them in `activeCount`; `paint` runs over just the gathered bars, and `tint`
// over `accentGroups` groups of 32, a count `gather` set too. Neither count comes back to the CPU.
import xanadu;

const uint BARS = 256;

list float4 bars[BARS];
list uint active[BARS];
resource uint activeCount;
resource uint accentGroups;

/// Every bar dark and the active count reset before the passes light the active ones.
system clear each i < BARS writes bars, activeCount
{
    bars[i] = 0;
    if (i == 0)
        activeCount = 0;
}

/// Picks how many bars are active on the GPU (wave across the frame) and how many groups to tint.
system gather after clear each i < BARS writes active, activeCount, accentGroups
{
    uint limit = 48 + uint((0.5 + 0.5 * sin(time * 2.0)) * 160.0);
    if (i < limit)
    {
        uint slot;
        InterlockedAdd(activeCount, 1, slot);
        active[slot] = i;
    }
    if (i == 0)
        accentGroups = 2;
}

/// Only the gathered bars.
system paint after gather each i < activeCount max BARS reads active, activeCount writes bars
{
    uint idx = active[i];
    float x = idx / float(BARS);
    float h = 0.35 + 0.45 * (0.5 + 0.5 * sin(x * 18.0 - time * 3.0));
    bars[idx] = float4(lerp(colours.deepSkyBlue, colours.mediumSpringGreen, x).rgb, h);
}

/// Highlights the first accentGroups * 32 bars in gold.
system tint after paint each i < accentGroups * 32 max BARS reads accentGroups writes bars
{
    if (bars[i].a > 0)
        bars[i].rgb = lerp(bars[i].rgb, colours.gold.rgb, 0.7);
}
