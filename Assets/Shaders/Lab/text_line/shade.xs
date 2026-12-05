// Text written by the shader itself (xanadu.text): a literal, numbers worked out on the GPU
// appended to it, and the result drawn as an ordinary shape.
import xanadu;

float4 shade(Canvas canvas)
{
    colour c = colour(0.04, 0.05, 0.09);

    Label title = Label(text("HELLO, SHADER!"), 120).moved(float2(0, -170));
    c.paint(title.haloed(24, 2), colours.cyan, blend.add);
    c.paint(title.filled(), colours.white);

    Text combo = text("COMBO x");
    combo.append(uint(time * 7));
    c.paint(Label(combo, 90).stroked(3), colours.gold);

    Text clock = text("t=").appended(time, 2).appended(text("  ")).appended(int(-42));
    c.paint(Label(clock, 60).moved(float2(0, 120)).filled(), colours.lime);

    c.paint(Label(text("{}[]()<>#@&%$?!~^|"), 44).rotated(sin(time) * 0.05).moved(float2(0, 220)).filled(), colours.white);
    return c;
}
