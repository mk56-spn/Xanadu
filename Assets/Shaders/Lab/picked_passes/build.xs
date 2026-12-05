// BUILD, the GPU picking a pass: `pick` writes one command into `next`, which of `cool` and `warm`
// runs and on how many groups of bars; `cool` and `warm` are launched by `next`, so whatever it wrote runs.
// The CPU never learns which ran or how big: it records one generated-commands run (the device
// layer's), and the GPU binds the pass and sizes its dispatch from what `pick` left.
import xanadu;

const uint BARS = 256;
const uint GROUP = 32;

// Each bar's colour, alpha its height; 0 where nothing lit it this frame.
list float4 bars[BARS];

// What runs after pick: one command.
block Commands next[1];

/// Every bar dark, before anything lights some.
system clear each i < BARS writes bars
{
    bars[i] = 0;
}

/// From one thread: cool (0, the first launched by next) on even seconds, warm on odd, over one to eight groups of bars as the four seconds go by.
system pick once writes next
{
    uint warm = uint(time) & 1;
    uint groups = 1 + uint(frac(time / 4) * (BARS / GROUP));
    next.set(0, warm, uint3(groups, 1, 1));
    next.use(1);
}

/// The bars a command gives it, blue-green waves.
system cool after clear launched by next each i < BARS in groups of GROUP writes bars
{
    float x = i / float(BARS);
    bars[i] = float4(lerp(colours.deepSkyBlue, colours.mediumSpringGreen, x).rgb, 0.45 + 0.3 * sin(x * 30 - time * 4));
}

/// The bars a command gives it, gold-red steps.
system warm after clear launched by next each i < BARS in groups of GROUP writes bars
{
    float x = i / float(BARS);
    bars[i] = float4(lerp(colours.gold, colours.orangeRed, x).rgb, 0.35 + 0.5 * step(0.5, frac(x * 8 + time)));
}
