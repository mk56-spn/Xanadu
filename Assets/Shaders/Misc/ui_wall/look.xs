// The scene round the rows (materials.xs draws them): a pixel system lays the floor and sky behind them and hazes the
// far ones, and the readout goes over the top.

/// How far each level stands out of the one it hangs in, in pixels.
[Default(8)] uniform float rise;

const float FloorLines = 200;
const float HazeFar = 30000;

struct WallTexel
{
    float4 colour;
    float4 world;           // xyz, w = 1 where a node was drawn
};

image float4 wallColour;
[Precise] image float4 wallWorld;   // xyz, w = 1 where a row was drawn
[Depth] image float wallDepth;      // the boxes keep it, the leaves test it
image float4 shown;

/// Corner `uv` of row `n`'s laid box, in the world: through its place in the tree, then its tower's (plaza.xs).
float3 cornerOf(uint n, float2 uv)
{
    Rectangle box = laidBoxes[n];
    Shows v = shows[n];
    return inWorld(v.tower, worlds[n].world().place.apply(lerp(box.min, box.max, uv)), v.depth);
}

/// A container's colour at level `l`: eight tones round the wheel, a little darker the deeper.
colour toneOf(uint l) => colours.oklch(0.42 + 0.03 * float(l % 3), 0.07, float(l % 8) / 8.0);

/// The way pixel `pixel` of a box `size` looks, in the world.
float3 lookingThrough(float2 pixel, float2 size, Eye eye) => eye.way(pixel + 0.5 - size * 0.5);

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
    float3 way = lookingThrough(float2(at), canvas.size, eye);
    float4 seen = wallWorld[at];
    colour c;
    if (seen.w > 0.5)
        c = hazed(colour(wallColour[at].rgb), way, distance(seen.xyz, eye.position));
    else if (way.y > 1e-4)
    {
        float far = -eye.position.y / way.y;
        float3 p = eye.position + way * far;
        c = hazed(floorAt(p, far, eye.focal), way, far);
    }
    else
        c = skyToward(way);
    // The aim, as hitWall tests it: a white dot ringed in black.
    float2 fromAim = float2(at) + 0.5 - aim[0].pixel * canvas.size / view[0].size;
    c.paint(Circle(6).filled(fromAim), colours.black);
    c.paint(Circle(4).filled(fromAim), colours.white);
    px.value = c;
}

// ---- The readout ----------------------------------------------------------------------------------------------------

system readout once
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);
        float s = v.rest.size.y / 1080;
        float2 size = float2(820, 64);
        v.local = (v.uv - 0.5) * size;
        v.position = v.rest.corner + (float2(24, 24) + v.uv * size) * s;
        return v;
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
    if (hit != ~0u)
        c.paint(Label(text("HIT ").appended(hit), 18).moved(float2(-250, 16)).filled(p, 1), colour(1, 0.82, 0.3, 1));
    return c;
}

present(shown);
