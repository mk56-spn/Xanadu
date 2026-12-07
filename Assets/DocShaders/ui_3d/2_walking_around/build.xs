// Step 2: Walking around the panel (ui.walk).
// Walker handles first-person movement (WASD, Shift, Space) and looking (click view to capture mouse, Escape to release,
// or right-drag / arrow keys).
import xanadu;
import ui;
import ui.layout;
import ui.spatial;
import ui.walk;

const float EyeHeight = 165;
const float2 PanelSize = float2(440, 270);

resource Walker walker;
outbox PointerHold hold;
[Screen(1920, 1080)] inbox Screen view;

image float4 wallColour;
[Precise] image float4 wallWorld;
[Depth] image float wallDepth;
image float4 shown;

Eye eyeOn(float2 box) => walker.eye(box, 1.0);

UiPlane panelPlane() => UiPlane.upright(float3(0, 0, 520), float3(0, 0, -1), PanelSize, 1.0, -PanelSize * 0.5);

system walk once
{
    Walker w = walker;
    w.start(float3(0, -EyeHeight, 0), 0.0, 0.03);
    w.step(550, EyeHeight, 2400, 1400, 3.5);
    walker = w;

    if (cursor.pressed(buttons.left) && !cursor.captured)
        hold.take();
}

system panelDraw after walk each meshlet m (4 corners, 2 triangles) out wallDepth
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
    c.paint(Label(text("WALK AROUND ME").sans(), 28).moved(float2(0, -32)).filled(i.local, aa), colours.white);
    c.paint(Label(text("WASD  SHIFT  SPACE").sans(), 16).moved(float2(0, 18)).filled(i.local, aa), colour(0.96, 0.80, 0.36));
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

system hud once
{
    ItemVertex corner(uint k) => view[0].panel(item.corner(k), Rect(24, 24, 520, 68));
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge hudLook(i) into frame with blend mix;
    }
}

float4 hudLook(ItemInput i)
{
    colour c = colours.transparent;
    c.paint(Box(float2(496, 44), 10).filled(i.local, 1), colour(0.03, 0.04, 0.06, 0.72));
    Text msg = cursor.captured ? text("WASD  ESC RELEASES") : text("CLICK TO WALK");
    c.paint(Label(msg.sans(), 16).filled(i.local, 1), colours.white.withAlpha(0.9));
    return c;
}
