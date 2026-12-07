// Step 5: Pressing buttons, flipping toggles and dragging sliders in 3D.
// Grab remembers which control is held and locks camera look while dragging a slider in captured mouse mode;
// sliderFraction() turns the 3D ray crossing into a 0..1 slider value.
import xanadu;
import ui;
import ui.layout;
import ui.spatial;
import ui.walk;

const uint Nodes = 11;
const uint ParentLevels = 3;
const float EyeHeight = 165;

const uint KindButton = 1, KindToggle = 2, KindSlider = 3;

[Default(10)] uniform float rise;

resource Walker walker;
resource Grab grab;
outbox PointerHold hold;
[Screen(1920, 1080)] inbox Screen view;

list Aim aim[1];
list uint hoveredRow[1];
list float controlValues[Nodes];

list Position positions[Nodes];
list Rectangle boxes[Nodes];
list Turn turns[Nodes];
list GroupPose groupPoses[Nodes];
list TweenPose tweenPoses[Nodes];
list Opacity opacities[Nodes];
list Clips clips[Nodes];
list TakesInput takesInput[Nodes];
list Hidden hidden[Nodes];
list Owner owners[Nodes];
list Container containers[Nodes];
list Flex flexes[Nodes];
list Anchor anchors[Nodes];
list DropdownList dropdownLists[Nodes];
list Scroll scrolls[Nodes];
list IgnoresLayout ignoresLayout[Nodes];
list uint childOrder[Nodes];
list LevelParent levelParents[5];
list uint levelStarts[ParentLevels + 2];
list Asked asked[Nodes];
list uint rowFlags[Nodes];
list LaidBox laidBoxes[Nodes];
list LaidPosition laidPositions[Nodes];
list LaidWorld worlds[Nodes];

image float4 wallColour;
[Precise] image float4 wallWorld;
[Depth] image float wallDepth;
image float4 shown;

LayoutRows treeRows()
{
    LayoutRows r;
    r.positions = positions;
    r.boxes = boxes;
    r.turns = turns;
    r.groupPoses = groupPoses;
    r.tweenPoses = tweenPoses;
    r.opacities = opacities;
    r.clips = clips;
    r.takesInput = takesInput;
    r.hidden = hidden;
    r.owners = owners;
    r.containers = containers;
    r.flexes = flexes;
    r.anchors = anchors;
    r.dropdownLists = dropdownLists;
    r.scrolls = scrolls;
    r.ignoresLayout = ignoresLayout;
    r.childOrder = childOrder;
    r.levelParents = levelParents;
    r.levelStarts = levelStarts;
    r.asked = asked;
    r.rowFlags = rowFlags;
    r.laidBoxes = laidBoxes;
    r.laidPositions = laidPositions;
    r.worlds = worlds;
    return r;
}

Container fixedStack(uint flags, uint main, uint cross, float padding, float spacing)
{
    Container c = (Container)0;
    c.flags = IsContainer | flags;
    c.main = main;
    c.cross = cross;
    c.padding = padding;
    c.spacing = spacing;
    return c;
}

LevelParent makeParent(uint row, uint orderStart, uint count, Container c)
{
    LevelParent lp;
    lp.range = uint4(row, 0, orderStart, count);
    lp.container = packContainer(c);
    return lp;
}

uint kindOf(uint r) => r == 5 || r == 6 ? KindButton : r == 7 || r == 8 ? KindToggle : r >= 9 ? KindSlider : 0;
uint depthOf(uint r) => r == 0 ? 0 : r <= 2 ? 1 : r <= 4 ? 2 : 3;
float depthOut(uint r) => float(depthOf(r)) * max(rise, 0.5);

Eye eyeOn(float2 box) => walker.eye(box, 1.0);

UiPlane panelPlane()
{
    float2 size = laidBoxes[0].size();
    return UiPlane.upright(float3(0, 0, 520), float3(0, 0, -1), size, 1.0, -size * 0.5);
}

system walk once
{
    Walker w = walker;
    w.start(float3(0, -EyeHeight, 0), 0.0, 0.03);
    w.step(550, EyeHeight, 2400, 1400, 3.5, grab.holdingKind(KindSlider));
    walker = w;
}

system setup once
{
    LayoutRows rows = treeRows();
    for (uint r = 0; r < Nodes; r++)
    {
        clearRow(rows, r);
        containers[r] = (Container)0;
    }

    positions[0] = float2(0);
    boxes[0] = centred(float2(500, 320));
    containers[0] = fixedStack(0, AlignStart, AlignStretch, 16, 12);

    boxes[1] = centred(float2(468, 46));
    boxes[2] = centred(float2(468, 230));
    containers[2] = fixedStack(Horizontal, AlignStart, AlignStretch, 0, 12);
    flexes[2] = { float2(468, 230), float2(0), float2(0), 1.0, 3 };

    boxes[3] = centred(float2(228, 230));
    containers[3] = fixedStack(0, AlignStart, AlignStretch, 12, 10);
    flexes[3] = { float2(228, 230), float2(0), float2(0), 1.0, 3 };

    boxes[4] = centred(float2(228, 230));
    containers[4] = fixedStack(0, AlignStart, AlignStretch, 12, 10);
    flexes[4] = { float2(228, 230), float2(0), float2(0), 1.0, 3 };

    for (uint r = 5; r <= 10; r++)
    {
        boxes[r] = centred(float2(204, 52));
        flexes[r] = { float2(204, 52), float2(0), float2(0), 1.0, 3 };
        takesInput[r] = 1;
    }

    childOrder[0] = 1; childOrder[1] = 2;
    childOrder[2] = 3; childOrder[3] = 4;
    childOrder[4] = 5; childOrder[5] = 6; childOrder[6] = 7;
    childOrder[7] = 8; childOrder[8] = 9; childOrder[9] = 10;

    levelParents[0] = makeParent(0, 0, 2, containers[0]);
    levelParents[1] = makeParent(2, 2, 2, containers[2]);
    levelParents[2] = makeParent(3, 4, 3, containers[3]);
    levelParents[3] = makeParent(4, 7, 3, containers[4]);
    LevelParent top = (LevelParent)0;
    levelParents[4] = top;

    levelStarts[0] = 0;
    levelStarts[1] = 1;
    levelStarts[2] = 2;
    levelStarts[3] = 4;
    levelStarts[4] = 5;
}

system prep after setup each r < Nodes
{
    prepRows(treeRows(), r, 1);
}

system layOut after prep each thread < 512 in groups of 512
{
    layOutRows(treeRows(), thread, ParentLevels, 0xFFFFFFFF);
}

system touch after layOut, walk once
{
    Screen s = view[0];
    Grab g = grab;
    float2 pixel = g.aimPixel(s, g.kind == KindSlider);
    Aim a = Aim.fromScreen(s, eyeOn(s.size), pixel);
    aim[0] = a;

    LayoutRows rows = treeRows();
    UiPlane plane = panelPlane();
    float best = asfloat(NoHit);
    uint winner = NoRow;
    for (uint r = 5; r < Nodes; r++)
    {
        float d = rowHitDistance(rows, r, plane, depthOut(r), a.ray);
        if (d < best)
        {
            best = d;
            winner = r;
        }
    }
    hoveredRow[0] = winner;

    if (g.active == 0 && Aim.pressed(s))
    {
        if (winner != NoRow)
        {
            uint kind = kindOf(winner);
            g.begin(winner, kind, a.pixel);
            if (kind == KindButton)
                controlValues[winner] += 1;
            else if (kind == KindToggle)
                controlValues[winner] = controlValues[winner] > 0.5 ? 0 : 1;
        }
        else if (!cursor.captured)
        {
            hold.take();
        }
    }

    g.releaseIfUp();
    grab = g;

    if (g.holdingKind(KindSlider))
    {
        float frac = 0;
        if (sliderFraction(rows, g.row, plane, depthOut(g.row), a.ray, frac))
            controlValues[g.row] = frac + 1.0;
    }
}

float sliderValue(uint r, float fallback) => controlValues[r] >= 1.0 ? controlValues[r] - 1.0 : fallback;

system boxQuads after touch each meshlet m (4 corners, 2 triangles) out wallDepth
{
    m = panelPlane().rowQuad(m, treeRows(), 0, 0.0, eyeOn(boxSize));
    raster m

    each fragment ItemInput i
    {
        float aa = quadAa(i.local);
        Measured card = Box(laidBoxes[0].size(), 16).measured(i.local);
        colour c = colour(0.12, 0.14, 0.19);
        c.paint(Stripes(18).moved(float2(time * 8, 0)).filled(i.local, aa), colour(0.15, 0.18, 0.25));
        c.paint(card.outlined(2, aa), colour(0.32, 0.42, 0.62));
        merge c.withAlpha(card.filled(aa)) into wallColour;
        merge float4(i.world, 1) into wallWorld;
    }
}

const uint FrontCount = 10;
const uint FrontRows[FrontCount] = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };

system frontQuads after boxQuads each meshlet m (40 corners, 20 triangles) in wallDepth
{
    uint r = FrontRows[min(m.thread / 4, FrontCount - 1)];
    m = panelPlane().rowQuad(m, treeRows(), r, depthOut(r), eyeOn(boxSize));
    raster m

    each fragment ItemInput i
    {
        merge frontLook(i) into wallColour with blend mix;
    }
}

float4 frontLook(ItemInput i)
{
    uint r = FrontRows[drawnTriangle / 2];
    if (r == 2)
        return colours.transparent;

    float2 size = laidBoxes[r].size();
    float aa = quadAa(i.local);
    Measured shape = Box(size, 10).measured(i.local);
    bool hov = r == hoveredRow[0];
    bool held = grab.holding(r);
    float hue = sliderValue(9, 0.14);
    colour accent = colours.oklch(0.75, 0.18, hue);

    if (kindOf(r) == KindSlider)
    {
        float v = r == 9 ? hue : sliderValue(10, 0.65);
        colour c = colours.transparent;
        c.paint(shape.filled(aa), colour(0.11, 0.13, 0.18));
        c.paint(shape.outlined(hov || held ? 2 : 1.2, aa), hov || held ? colour(1.0, 0.88, 0.4) : colour(0.26, 0.30, 0.40));
        float trackW = size.x - 24;
        float rad = 6;
        c.paint(Box(float2(trackW, rad * 2), rad).moved(float2(0, 8)).filled(i.local, aa), colour(0.22, 0.26, 0.34));
        float fillW = max(trackW * v, rad * 2);
        c.paint(Box(float2(fillW, rad * 2), rad).moved(float2((fillW - trackW) * 0.5, 8)).filled(i.local, aa), accent);
        float knobX = lerp(-trackW * 0.5 + rad, trackW * 0.5 - rad, v);
        c.paint(Circle(held ? 9.5 : 8).moved(float2(knobX, 8)).filled(i.local, aa), colours.white);
        c.paint(Label((r == 9 ? text("HUE") : text("GLOW")).sans(), 11).moved(float2(0, -10)).filled(i.local, aa), colours.white.withAlpha(0.85));
        return c;
    }

    if (kindOf(r) == KindToggle)
    {
        bool on = controlValues[r] > 0.5;
        colour c = colours.transparent;
        c.paint(shape.filled(aa), colour(0.14, 0.17, 0.23));
        c.paint(shape.outlined(hov ? 2 : 1.2, aa), hov ? colour(1.0, 0.88, 0.4) : colour(0.28, 0.33, 0.44));
        float2 pill = float2(52, 24);
        c.paint(Box(pill, 12).moved(float2(size.x * 0.5 - 38, 0)).filled(i.local, aa), on ? accent : colour(0.24, 0.27, 0.35));
        c.paint(Circle(9).moved(float2(size.x * 0.5 - 38 + (on ? 12 : -12), 0)).filled(i.local, aa), colours.white);
        c.paint(Label((on ? text("ON") : text("OFF")).sans(), 13).moved(float2(-36, 0)).filled(i.local, aa), colours.white);
        return c;
    }

    colour fill = r == 1 ? accent.tinted(colour(0.12, 0.14, 0.20), 0.65)
                : r <= 4 ? colour(0.16, 0.20, 0.28).withAlpha(0.82)
                         : held ? accent.brightened(0.8) : hov ? accent.brightened(1.15) : accent.tinted(colour(0.16, 0.22, 0.34), 0.45);
    colour c = colours.transparent;
    c.paint(shape.filled(aa), fill);
    c.paint(shape.outlined(hov ? 2.5 : 1.4, aa), hov ? colour(1.0, 0.90, 0.42) : fill.brightened(1.4));

    if (r == 1)
        c.paint(Label(text("CLICK AND DRAG IN 3D").sans(), 18).filled(i.local, aa), colours.white);
    else if (kindOf(r) == KindButton)
    {
        Text bt = text("PRESSES ");
        bt.append(uint(controlValues[r]));
        c.paint(Label(bt.sans(), 14).filled(i.local, aa), colours.white);
    }
    return c;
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

    float2 fromAim = aim[0].cursorOffset(float2(px.at), px.canvas.size, view[0].size);
    c.paint(Circle(6).filled(fromAim), colours.black);
    c.paint(Circle(4).filled(fromAim), grab.active != 0 || hoveredRow[0] != NoRow ? colour(1.0, 0.86, 0.35) : colours.white);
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
    c.paint(Label(text("CLICK SKY TO WALK").sans(), 14).filled(i.local, 1), colours.white.withAlpha(0.9));
    return c;
}
