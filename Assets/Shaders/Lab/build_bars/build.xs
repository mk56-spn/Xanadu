// The smallest that shows a repeat: `grow` writes a wave of bar heights, then
// `smooth` runs `passes` times, each one a dispatch of its own reading what the last wrote,
// ping-ponging between the two halves of one buffer. SHADE draws the bars.
import xanadu;

const uint BARS = 256;

// Two halves: the heights `grow` wrote, then each smoothing's result in the other half.
list float heights[2 * BARS];

// How many smoothing passes run: each blurs the bars a little more.
[Options("0|1|2|3|4|5|6|7|8")] uniform int passes = 4;

system grow each i < BARS writes heights
{
    float x = i / float(BARS);
    heights[i] = 0.5 + 0.35 * sin(x * 40 + time * 3) * step(0.5, frac(x * 4 + time * 0.2));
}

/// Round r smooths one half into the other (r even: the first into the second), each bar the mean of it and its
/// neighbours.
system smooth after grow repeat r < passes each i < BARS writes heights
{
    uint from = r & 1;
    uint a = from * BARS, b = (1 - from) * BARS;
    float left = heights[a + max(i, 1) - 1], right = heights[a + min(i + 1, BARS - 1)];
    heights[b + i] = (left + heights[a + i] + right) / 3;
}
