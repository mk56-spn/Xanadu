// The scene round the rows (materials.slang draws them): a pass lays the floor and sky behind them and hazes the far
// ones, and the readout goes over the top.

/// How far each level stands out of the one it hangs in, in pixels.
[Default(8)] uniform float rise;

static const float FloorLines = 200;
static const float HazeFar = 30000;

struct WallTexel
{
    float4 colour;
    float4 world;           // xyz, w = 1 where a node was drawn
};

Image<float4> wallColour;
[Precise] Image<float4> wallWorld;
[DepthStencil] Image<float> wallDepth;
Image<float4> shown;

/// Corner `uv` of row `n`'s laid box, in the world: through its place in the tree, then its tower's (plaza.slang).
float3 cornerOf(uint n, float2 uv)
{
    Rectangle box = laidBoxes[n];
    Shows v = shows[n];
    return inWorld(v.tower, worlds[n].world().place.apply(lerp(box.min, box.max, uv)), v.depth);
}

/// A container's colour at level `l`: eight tones round the wheel, a little darker the deeper.
float3 toneOf(uint l) => colours.oklch(0.42 + 0.03 * float(l % 3), 0.07, float(l % 8) / 8.0).rgb;

/// How much of the pixel a rounded box of `size` covers at `p` from its top left, `aa` pixels of softness.
float boxCover(float2 p, float2 size, float radius, float aa)
{
    float2 d = abs(p - size * 0.5) - size * 0.5 + radius;
    return saturate(0.5 - (length(max(d, float2(0))) + min(max(d.x, d.y), 0.0) - radius) / aa);
}

float textCover(Text t, float2 p, float height, float aa) => saturate(0.5 - t.distance(p, height) / aa);

/// The way pixel `pixel` of a box `size` looks, in the world.
float3 lookingThrough(float2 pixel, float2 size, Eye eye)
{
    float3 v = float3((pixel + 0.5 - size * 0.5) / eye.focal, 1);
    return normalize(rotate3(rotate3(v, float3(-eye.pitch, 0, 0)), float3(0, eye.yaw, 0)));
}

float3 skyToward(float3 way) => lerp(float3(0.16, 0.18, 0.24), float3(0.03, 0.04, 0.08), saturate(-way.y * 2.2));

float3 hazed(float3 rgb, float3 way, float far) => lerp(rgb, skyToward(float3(way.x, 0, way.z)), saturate(far / HazeFar));

/// The floor: a grid every FloorLines pixels, thinned out with distance so it never shimmers.
float3 floorAt(float3 p, float far, float focal)
{
    float2 g = p.xz / FloorLines;
    float px = far / focal / FloorLines * 1.5;
    float2 d = abs(frac(g + 0.5) - 0.5);
    float line = saturate(1 - min(d.x, d.y) / max(px, 1e-4)) * saturate(1 - px * 4);
    float3 base = float3(0.05, 0.055, 0.07);
    return base + float3(0.16, 0.2, 0.3) * line;
}

[Pixels]
void compose(ItemInput i, Canvas canvas)
{
    uint2 at = group.pixel;
    if (any(float2(at) >= canvas.size))
        return;
    Eye eye = eyeOn(canvas.size);
    float3 way = lookingThrough(float2(at), canvas.size, eye);
    float4 seen = wallWorld[at];
    float3 rgb;
    if (seen.w > 0.5)
        rgb = hazed(wallColour[at].rgb, way, distance(seen.xyz, eye.position));
    else if (way.y > 1e-4)
    {
        float far = -eye.position.y / way.y;
        float3 p = eye.position + way * far;
        rgb = hazed(floorAt(p, far, eye.focal), way, far);
    }
    else
        rgb = skyToward(way);
    // The aim, as hitWall tests it: a white dot ringed in black.
    float aimed = distance(float2(at) + 0.5, aim[0].pixel * canvas.size / view[0].size);
    rgb = lerp(rgb, float3(0), saturate(6.5 - aimed));
    rgb = lerp(rgb, float3(1), saturate(4.5 - aimed));
    shown[at] = float4(rgb, 1);
}

// ---- The readout ----------------------------------------------------------------------------------------------------

[Draw(shade: readoutLook, blend: mix)]
ItemVertex readout(ItemVertex v)
{
    float s = v.rest.size.y / 1080;
    float2 size = float2(820, 64);
    v.local = (v.uv - 0.5) * size;
    v.position = v.rest.corner + (float2(24, 24) + v.uv * size) * s;
    return v;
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

void graph()
{
    measure();
    plant();
    raiseTowers();
    grow();
    countLevels();
    fileParents();
    walk();
    prepWall();
    if (way == 0)
        layOutWall();
    else
    {
        for (int d = 488; d >= 0; d--)
            fitWall(d);
        if (way == 1)
        {
            topWall();
            for (int d = 0; d < 489; d++)
                arrangeWall(d);
        }
        else
        {
            linkWall();
            sizeStartWall();
            for (uint r = 0; r < 9; r++)
                sizeJumpWall(r);
            arrangeAllWall();
            for (uint r = 0; r < 9; r++)
                worldJumpWall(r);
            for (uint r = 0; r < 9; r++)
                cutJumpWall(r);
            placeEndWall();
        }
    }
    placeTowers();
    aimAt();
    hitWall();
    hitNearest();
    touch();
    pageLooks();
    boxQuads(wallColour, wallWorld, depth: wallDepth);
    captionQuads(wallColour, depth: wallDepth);
    buttonQuads(wallColour, depth: wallDepth);
    swatchQuads(wallColour, depth: wallDepth);
    meterQuads(wallColour, depth: wallDepth);
    toggleQuads(wallColour, depth: wallDepth);
    compose();
    present(shown);
    readout(frame);
}
