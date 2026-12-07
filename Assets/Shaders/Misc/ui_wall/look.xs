// The scene round the rows (materials.xs draws them): a pixel system lays the floor and sky behind them and hazes the
// far ones, and the readout goes over the top.

/// How far each level stands out of the one it hangs in, in pixels.
[Default(8)] uniform float rise;

const float FloorLines = 200;
const float HazeFar = 30000;

image float4 wallColour;
[Precise] image float4 wallWorld;   // xyz, w = 1 where a row was drawn
[Depth] image float wallDepth;      // the boxes keep it, the leaves test it
[Precise] image float wallRow;      // the box each pixel shows, row + 1; 0 where none is
image float4 shown;

/// A container's colour at level `l`: eight tones round the wheel, a little darker the deeper.
colour toneOf(uint l) => colours.oklch(0.42 + 0.03 * float(l % 3), 0.07, float(l % 8) / 8.0);

colour skyToward(float3 way) => colour(0.16, 0.18, 0.24).tinted(colour(0.03, 0.04, 0.08), saturate(-way.y * 2.2));

colour hazed(colour c, float3 way, float far) => c.tinted(skyToward(float3(way.x, 0, way.z)), saturate(far / HazeFar));

/// The floor: a grid every FloorLines pixels, a pixel and a half wide wherever it is, fading out with distance so it
/// never shimmers.
colour floorAt(float3 p, float far, float focal)
{
    float pixel = far / focal;
    colour c = colour(0.05, 0.055, 0.07);
    c.paint(Grid(pixel * 1.5, FloorLines).filled(p.xz, pixel) * saturate(1 - pixel * 6 / FloorLines),
        colour(0.21, 0.255, 0.37), blend.add);
    return c;
}

system compose each pixel px in shown
{
    uint2 at = px.at;
    Canvas canvas = px.canvas;
    Eye eye = eyeOn(canvas.size);
    Ray ray = eye.ray(float2(at), canvas.size);
    float4 seen = wallWorld[at];
    float far = ray.ground(0);
    colour c;
    if (seen.w > 0.5)
        c = hazed(colour(wallColour[at].rgb), ray.direction, distance(seen.xyz, eye.position));
    else if (far > 0)
        c = hazed(floorAt(ray.at(far), far, eye.focal), ray.direction, far);
    else
        c = skyToward(ray.direction);
    // The aim, as hitWall tests it: a white dot ringed in black.
    float2 fromAim = aim[0].cursorOffset(float2(at), canvas.size, view[0].size);
    c.paint(Circle(6).filled(fromAim), colours.black);
    c.paint(Circle(4).filled(fromAim), colours.white);
    px.value = c;
}

// ---- The readout ----------------------------------------------------------------------------------------------------

system readout once
{
    ItemVertex corner(uint k)
    {
        return view[0].panel(item.corner(k), Rect(24, 24, 844, 88));
    }
    raster 4 corners of corner as strip
    each fragment ItemInput i
    {
        merge readoutLook(i) into frame with blend mix;
    }
}

float4 readoutLook(ItemInput i)
{
    float2 p = i.local;
    colour c = colours.transparent;
    c.paint(Box(float2(820, 64), 12).filled(p, 1), colour(0.03, 0.04, 0.06, 0.72));
    c.paint(Label(text("ROWS ").appended(census[0]), 22).moved(float2(-250, -12)).filled(p, 1), colours.white);
    c.paint(Label(text("TOWERS ").appended(census[1]), 22).moved(float2(0, -12)).filled(p, 1), colours.white);
    c.paint(Label(text("PARENTS ").appended(census[2]), 22).moved(float2(250, -12)).filled(p, 1), colours.white);
    Text hint = cursor.captured ? text("WASD  ESC LETS GO") : text("CLICK TO WALK");
    c.paint(Label(hint, 18).moved(float2(0, 16)).filled(p, 1), colours.white.withAlpha(0.6));
    uint hit = pickedRow();
    if (hit != NoRow)
        c.paint(Label(text("HIT ").appended(hit), 18).moved(float2(-250, 16)).filled(p, 1), colour(1, 0.82, 0.3, 1));
    return c;
}

present(shown);
