// Step 6: Tilted and flat panels (UiPlane.upright, tilted, flat).
// One LayoutRows buffer can hold several independent UI panels side by side; each top root is placed into its own UiPlane
// in 3D space (an upright kiosk, an upward-tilted desk with negative tip, and a floor pad).
import xanadu;
import ui;
import ui.layout;
import ui.spatial;
import ui.walk;

const uint Panels = 3;
const uint RowsPerPanel = 6;
const uint Nodes = Panels * RowsPerPanel; // per panel: 0 root, 1 header, 2 body, 3 button, 4 toggle, 5 slider
const uint ParentLevels = 2;
const float EyeHeight = 230;

const uint KindButton = 1, KindToggle = 2, KindSlider = 3;

[Default(8)] uniform float rise;

resource Walker walker;
resource Grab grab;
outbox PointerHold hold;
[Screen(1920, 1080)] inbox Screen view;

list Aim aim[1];
list uint hoveredRow[1];
list float controlValues[Nodes];
list UiPlane placed[Panels];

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
list LevelParent levelParents[Panels * 3];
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

uint panelOf(uint r) => r / RowsPerPanel;
uint localOf(uint r) => r % RowsPerPanel;
uint kindOf(uint r) { uint l = localOf(r); return l == 3 ? KindButton : l == 4 ? KindToggle : l == 5 ? KindSlider : 0; }
uint depthOf(uint r) { uint l = localOf(r); return l == 0 ? 0 : l <= 2 ? 1 : 2; }
float depthOut(uint r) => float(depthOf(r)) * max(rise, 0.5);

Eye eyeOn(float2 box) => walker.eye(box, 1.05);

system walk once
{
    Walker w = walker;
    w.start(float3(0, -EyeHeight, -60), 0.0, 0.25);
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

    for (uint p = 0; p < Panels; p++)
    {
        uint b = p * RowsPerPanel;
        boxes[b + 0] = centred(float2(420, 220));
        containers[b + 0] = fixedStack(0, AlignStart, AlignStretch, 14, 10);

        boxes[b + 1] = centred(float2(392, 40));
        boxes[b + 2] = centred(float2(392, 142));
        containers[b + 2] = fixedStack(0, AlignStart, AlignStretch, 8, 8);
        flexes[b + 2] = { float2(392, 142), float2(0), float2(0), 1.0, 3 };

        for (uint k = 3; k < 6; k++)
        {
            boxes[b + k] = centred(float2(376, 38));
            flexes[b + k] = { float2(376, 38), float2(0), float2(0), 1.0, 3 };
            takesInput[b + k] = 1;
        }

        // Child order: b -> [b+1, b+2], b+2 -> [b+3, b+4, b+5]
        childOrder[b + 0] = b + 1;
        childOrder[b + 1] = b + 2;
        childOrder[b + 2] = b + 3;
        childOrder[b + 3] = b + 4;
        childOrder[b + 4] = b + 5;

        // Level 0: roots [0..2]; Level 1: bodies [3..5]; Top: roots [6..8]
        levelParents[p] = makeParent(b + 0, b + 0, 2, containers[b + 0]);
        levelParents[Panels + p] = makeParent(b + 2, b + 2, 3, containers[b + 2]);
        LevelParent top = (LevelParent)0;
        top.range = uint4(b + 0, 0, 0, 0);
        levelParents[Panels * 2 + p] = top;
    }

    levelStarts[0] = 0;
    levelStarts[1] = Panels;
    levelStarts[2] = Panels * 2;
    levelStarts[3] = Panels * 3;
}

system prep after setup each r < Nodes
{
    prepRows(treeRows(), r, 1);
}

system layOut after prep each thread < 512 in groups of 512
{
    layOutRows(treeRows(), thread, ParentLevels, 0xFFFFFFFF);
}

system placePanels after layOut once
{
    float2 s0 = laidBoxes[0].size();
    float2 tl0 = worlds[0].world().place.apply(laidBoxes[0].min);
    placed[0] = UiPlane.upright(float3(0, 0, 620), float3(0, 0, -1), s0, 1.0, tl0);

    float2 s1 = laidBoxes[RowsPerPanel].size();
    float2 tl1 = worlds[RowsPerPanel].world().place.apply(laidBoxes[RowsPerPanel].min);
    placed[1] = UiPlane.tilted(float3(-185, -100, 320), normalize(float3(0.40, 0, -0.92)), -0.60, s1, 0.72, tl1);

    float2 s2 = laidBoxes[RowsPerPanel * 2].size();
    float2 tl2 = worlds[RowsPerPanel * 2].world().place.apply(laidBoxes[RowsPerPanel * 2].min);
    placed[2] = UiPlane.flat(float3(185, -2, 300), normalize(float3(-0.30, 0, -0.95)), s2, 0.74, tl2);
}

system touch after placePanels, walk once
{
    Screen s = view[0];
    Grab g = grab;
    float2 pixel = g.aimPixel(s, g.kind == KindSlider);
    Aim a = Aim.fromScreen(s, eyeOn(s.size), pixel);
    aim[0] = a;

    LayoutRows rows = treeRows();
    float best = asfloat(NoHit);
    uint winner = NoRow;
    for (uint r = 0; r < Nodes; r++)
    {
        if (localOf(r) < 3)
            continue;
        float d = rowHitDistance(rows, r, placed[panelOf(r)], depthOut(r), a.ray);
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
        if (sliderFraction(rows, g.row, placed[panelOf(g.row)], depthOut(g.row), a.ray, frac))
            controlValues[g.row] = frac + 1.0;
    }
}

float sliderValue(uint r, float fallback) => controlValues[r] >= 1.0 ? controlValues[r] - 1.0 : fallback;

system boxQuads after touch each meshlet m (12 corners, 6 triangles) out wallDepth
{
    uint p = min(m.thread / 4, Panels - 1);
    uint r = p * RowsPerPanel;
    m = placed[p].rowQuad(m, treeRows(), r, 0.0, eyeOn(boxSize));
    raster m

    each fragment ItemInput i
    {
        uint p = drawnTriangle / 2;
        uint r = p * RowsPerPanel;
        float aa = quadAa(i.local);
        Measured card = Box(laidBoxes[r].size(), 14).measured(i.local);
        colour base = colours.oklch(0.22, 0.05, float(p) / 3.0 + 0.12);
        colour c = base;
        c.paint(Stripes(18).moved(float2(time * 8, 0)).filled(i.local, aa), base.brightened(1.25));
        c.paint(card.outlined(2, aa), base.brightened(1.8));
        merge c.withAlpha(card.filled(aa)) into wallColour;
        merge float4(i.world, 1) into wallWorld;
    }
}

const uint FrontCount = Panels * 5;

uint frontRowAt(uint nth)
{
    uint p = nth / 5;
    uint k = nth % 5;
    return p * RowsPerPanel + 1 + k;
}

system frontQuads after boxQuads each meshlet m (60 corners, 30 triangles) in wallDepth
{
    uint r = frontRowAt(min(m.thread / 4, FrontCount - 1));
    m = placed[panelOf(r)].rowQuad(m, treeRows(), r, depthOut(r), eyeOn(boxSize));
    raster m

    each fragment ItemInput i
    {
        merge frontLook(i) into wallColour with blend mix;
    }
}

float4 frontLook(ItemInput i)
{
    uint r = frontRowAt(drawnTriangle / 2);
    uint p = panelOf(r);
    uint l = localOf(r);
    if (l == 2)
        return colours.transparent;

    float2 size = laidBoxes[r].size();
    float aa = quadAa(i.local);
    Measured shape = Box(size, 8).measured(i.local);
    bool hov = r == hoveredRow[0];
    bool held = grab.holding(r);
    colour accent = colours.oklch(0.74, 0.18, float(p) / 3.0 + 0.12);

    if (l == 5)
    {
        float v = sliderValue(r, 0.35 + 0.2 * float(p));
        colour c = colours.transparent;
        c.paint(shape.filled(aa), colour(0.10, 0.12, 0.17));
        c.paint(shape.outlined(hov || held ? 2 : 1.2, aa), hov || held ? colour(1.0, 0.88, 0.4) : colour(0.28, 0.33, 0.42));
        float trackW = size.x - 24;
        c.paint(Box(float2(trackW, 10), 5).filled(i.local, aa), colour(0.22, 0.26, 0.34));
        float fillW = max(trackW * v, 10);
        c.paint(Box(float2(fillW, 10), 5).moved(float2((fillW - trackW) * 0.5, 0)).filled(i.local, aa), accent);
        float knobX = lerp(-trackW * 0.5 + 5, trackW * 0.5 - 5, v);
        c.paint(Circle(held ? 8.5 : 7).moved(float2(knobX, 0)).filled(i.local, aa), colours.white);
        return c;
    }

    if (l == 4)
    {
        bool on = controlValues[r] > 0.5;
        colour c = colours.transparent;
        c.paint(shape.filled(aa), colour(0.14, 0.17, 0.23));
        c.paint(shape.outlined(hov ? 2 : 1.2, aa), hov ? colour(1.0, 0.88, 0.4) : colour(0.28, 0.33, 0.44));
        c.paint(Box(float2(44, 20), 10).moved(float2(size.x * 0.5 - 34, 0)).filled(i.local, aa), on ? accent : colour(0.24, 0.27, 0.35));
        c.paint(Circle(7.5).moved(float2(size.x * 0.5 - 34 + (on ? 10 : -10), 0)).filled(i.local, aa), colours.white);
        c.paint(Label((on ? text("TOGGLE: ON") : text("TOGGLE: OFF")).sans(), 12).moved(float2(-30, 0)).filled(i.local, aa), colours.white);
        return c;
    }

    colour fill = l == 1 ? accent.tinted(colour(0.14, 0.17, 0.23), 0.65)
                         : held ? accent.brightened(0.8) : hov ? accent.brightened(1.15) : accent.tinted(colour(0.16, 0.22, 0.34), 0.45);
    colour c = colours.transparent;
    c.paint(shape.filled(aa), fill);
    c.paint(shape.outlined(hov ? 2.5 : 1.4, aa), hov ? colour(1.0, 0.90, 0.42) : fill.brightened(1.4));

    if (l == 1)
    {
        Text title = p == 0 ? text("UPRIGHT KIOSK") : p == 1 ? text("TILTED DESK") : text("FLOOR PAD");
        c.paint(Label(title.sans(), 16).filled(i.local, aa), colours.white);
    }
    else
    {
        Text bt = text("CLICKS ").appended(uint(controlValues[r]));
        c.paint(Label(bt.sans(), 13).filled(i.local, aa), colours.white);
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
