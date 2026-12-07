// Step 1: A 2D UI panel placed in 3D space.
// UiPlane turns 2D panel coordinates into a 3D surface; m.seen() projects each corner through Eye with perspective.
import xanadu;
import ui;
import ui.layout;
import ui.spatial;

const float2 PanelSize = float2(420, 260);
[Default(0)] uniform float orbit;

[Screen(1920, 1080)] inbox Screen view;

image float4 wallColour;
[Precise] image float4 wallWorld;
[Depth] image float wallDepth;
image float4 shown;

Eye eyeOn(float2 box) => Eye(float3(sin(orbit) * 320, -165, 520 - cos(orbit) * 520), -orbit, 0.03, Eye.lens(box.y, 1.0));

UiPlane panelPlane() => UiPlane.upright(float3(0, 0, 520), float3(0, 0, -1), PanelSize, 1.0, -PanelSize * 0.5);

system panelDraw each meshlet m (4 corners, 2 triangles) out wallDepth
{
    UiPlane plane = panelPlane();
    uint t = m.thread;
    float2 uv = float2(t & 1, (t >> 1) & 1);
    float2 p2 = lerp(-PanelSize * 0.5, PanelSize * 0.5, uv);
    m.seen(plane.toWorld(p2, 0.0), plane.out.xyz, eyeOn(boxSize));
    m.corner.uv = uv;
    m.corner.local = (uv - 0.5) * PanelSize;
    uint first = (t / 2) * 4;
    m.triangle = (t & 1) == 0 ? uint3(first, first + 1, first + 2) : uint3(first + 1, first + 3, first + 2);
    raster m

    each fragment ItemInput i
    {
        merge panelLook(i) into wallColour;
        merge float4(i.world, 1) into wallWorld;
    }
}

float4 panelLook(ItemInput i)
{
    float aa = quadAa(i.local);
    Measured card = Box(PanelSize, 16).measured(i.local);
    colour c = colour(0.13, 0.16, 0.22);
    c.paint(Stripes(18).moved(float2(time * 12, 0)).filled(i.local, aa), colour(0.16, 0.20, 0.28));
    c.paint(card.outlined(3, aa), colour(0.36, 0.54, 0.85));
    c.paint(Label(text("HELLO 3D UI").sans(), 34).moved(float2(0, -28)).filled(i.local, aa), colours.white);
    c.paint(Label(text("A PANEL IN SPACE").sans(), 22).moved(float2(0, 22)).filled(i.local, aa), colour(0.75, 0.85, 1.0));
    return c.withAlpha(card.filled(aa));
}

colour skyToward(float3 way) => colour(0.14, 0.17, 0.23).tinted(colour(0.03, 0.04, 0.08), saturate(-way.y * 2.2));

colour floorAt(float3 p, float far, float focal)
{
    float pixel = far / focal;
    colour c = colour(0.05, 0.055, 0.075);
    c.paint(Grid(pixel * 1.5, 160).filled(p.xz, pixel) * saturate(1 - pixel * 6 / 160),
        colour(0.22, 0.28, 0.42), blend.add);
    return c;
}

system compose each pixel px in shown
{
    Eye eye = eyeOn(px.canvas.size);
    Ray ray = eye.ray(float2(px.at), px.canvas.size);
    float4 seen = wallWorld[px.at];
    float4 wall = wallColour[px.at];
    float far = ray.ground(0);

    colour c = far > 0 ? floorAt(ray.at(far), far, eye.focal) : skyToward(ray.direction);
    if (seen.w > 0.5)
        c = c.tinted(colour(wall.rgb), saturate(wall.a));
    px.value = c;
}

present(shown);
