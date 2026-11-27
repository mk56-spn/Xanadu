// BUILD, the GPU picking a pass: `pick` writes one command into `next`, which of `cool` and `warm`
// runs and on how many groups of bars, and graph() runs whatever it wrote with next.run(cool, warm).
// The CPU never learns which ran or how big: it records one generated-commands run (the device
// layer's), and the GPU binds the pass and sizes its dispatch from what `pick` left.
import xanadu;

static const uint BARS = 256;
static const uint GROUP = 32;

// Each bar's colour, alpha its height; 0 where nothing lit it this frame.
[Size(BARS)] List<float4> bars;

// What runs after pick: one command.
[Size(1)] Commands next;

/// Every bar dark, before anything lights some.
[Pass(64, over: BARS)]
void clear(uint i) { bars[i] = 0; }

/// From one thread: cool on even seconds, warm on odd, over one to eight groups of bars as the four seconds go by.
[Pass(1, groups: 1)]
void pick(uint i)
{
    uint warm = uint(time) & 1;
    uint groups = 1 + uint(frac(time / 4) * (BARS / GROUP));
    next.set(0, warm, uint3(groups, 1, 1));
    next.use(1);
}

/// The bars a command gives it, blue-green waves.
[Pass(GROUP, groups: BARS / GROUP)]
void cool(uint i)
{
    float x = i / float(BARS);
    bars[i] = float4(lerp(colours.deepSkyBlue, colours.mediumSpringGreen, x).rgb, 0.45 + 0.3 * sin(x * 30 - time * 4));
}

/// The bars a command gives it, gold-red steps.
[Pass(GROUP, groups: BARS / GROUP)]
void warm(uint i)
{
    float x = i / float(BARS);
    bars[i] = float4(lerp(colours.gold, colours.orangeRed, x).rgb, 0.35 + 0.5 * step(0.5, frac(x * 8 + time)));
}

void graph()
{
    clear();
    pick();
    next.run(cool, warm);
}
