// Step 7: Atomic picking across a room of panels (Pick, hitsSlab).
// Each thread tests one panel's 3D bounding slab (hitsSlab); only intersected panels are tested row-by-row
// into Pick(picked): pass 1 atomically records the nearest distance (InterlockedMin), pass 2 claims the winning row.
import xanadu;
import ui;
import ui.layout;
import ui.spatial;
import ui.walk;

const uint Panels = 12;
const uint RowsPerPanel = 6;
const uint Nodes = Panels * RowsPerPanel; // 72 rows
const uint ParentLevels = 2;
const float EyeHeight = 220;

const uint KindButton = 1, KindToggle = 2, KindSlider = 3;

[Default(8)] uniform float rise;

resource Walker walker;
resource Grab grab;
outbox PointerHold hold;
[Screen(1920, 1080)] inbox Screen view;

list Aim aim[1];
list uint picked[2];
list uint hitPanels[Panels];
list uint hitPanelCount[1];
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
uint pickedRow() => Pick(picked).row();

Eye eyeOn(float2 box) => walker.eye(box, 1.1);

system walk once
{
    Walker w = walker;
    w.start(float3(0, -EyeHeight, -120), 0.0, 0.14);
    w.step(600, EyeHeight, 2400, 1400, 3.5, grab.holdingKind(KindSlider));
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
        boxes[b + 0] = centred(float2(340, 210));
        containers[b + 0] = fixedStack(0, AlignStart, AlignStretch, 12, 10);

        boxes[b + 1] = centred(float2(316, 36));
        boxes[b + 2] = centred(float2(316, 140));
        containers[b + 2] = fixedStack(0, AlignStart, AlignStretch, 8, 8);
        flexes[b + 2] = { float2(316, 140), float2(0), float2(0), 1.0, 3 };

        for (uint k = 3; k < 6; k++)
        {
            boxes[b + k] = centred(float2(300, 36));
            flexes[b + k] = { float2(300, 36), float2(0), float2(0), 1.0, 3 };
            takesInput[b + k] = 1;
        }

        childOrder[b + 0] = b + 1;
        childOrder[b + 1] = b + 2;
        childOrder[b + 2] = b + 3;
        childOrder[b + 3] = b + 4;
        childOrder[b + 4] = b + 5;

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
    for (uint p = 0; p < Panels; p++)
    {
        uint b = p * RowsPerPanel;
        float2 size = laidBoxes[b].size();
        float2 topLeft = worlds[b].world().place.apply(laidBoxes[b].min);
        float angle = (float(p) - float(Panels - 1) * 0.5) * 0.24;
        float radius = 640 + (p % 2) * 180;
        float3 at = float3(sin(angle) * radius, 0, cos(angle) * radius);
        float3 inward = normalize(float3(-sin(angle), 0, -cos(angle)));
        uint kind = p % 4;
        if (kind == 1)
            placed[p] = UiPlane.tilted(at - float3(0, 290, 0), inward, 0.38, size, 0.9, topLeft);
        else if (kind == 2)
            placed[p] = UiPlane.tilted(at - float3(0, 95, 0) + inward * 140, inward, -0.58, size, 0.72, topLeft);
        else if (kind == 3)
            placed[p] = UiPlane.flat(at - float3(0, 2, 0) + inward * 210, inward, size, 0.72, topLeft);
        else
            placed[p] = UiPlane.upright(at, inward, size, 1.0, topLeft);
    }
}

system aimAt after walk once
{
    Screen s = view[0];
    Grab g = grab;
    float2 pixel = g.aimPixel(s, g.kind == KindSlider);
    if (g.active != 0)
        grab = g;
    aim[0] = Aim.fromScreen(s, eyeOn(s.size), pixel);
    Pick(picked).clear();
    hitPanelCount[0] = 0;
}

system hitFindPanels after aimAt, placePanels each p < Panels
{
    UiPlane plane = placed[p];
    float2 standing = laidBoxes[p * RowsPerPanel].size() * plane.origin.w;
    if (!plane.hitsSlab(aim[0].ray, standing, max(rise, 0.5) * 3.0))
        return;
    uint slot;
    InterlockedAdd(hitPanelCount[0], 1, slot);
    if (slot < Panels)
        hitPanels[slot] = p;
}

float distanceTo(uint r)
{
    if (localOf(r) < 3)
        return asfloat(NoHit);
    return rowHitDistance(treeRows(), r, placed[panelOf(r)], depthOut(r), aim[0].ray);
}

system hitTest after hitFindPanels each thread < 128 in groups of 64
{
    Pick pick = Pick(picked);
    uint nPanels = min(hitPanelCount[0], Panels);
    for (uint i = 0; i < nPanels; i++)
    {
        uint b = hitPanels[i] * RowsPerPanel;
        for (uint k = thread; k < RowsPerPanel; k += 128)
            pick.test(distanceTo(b + k));
    }
}

system hitClaim after hitTest each thread < 128 in groups of 64
{
    Pick pick = Pick(picked);
    if (!pick.hasHit())
        return;
    uint nPanels = min(hitPanelCount[0], Panels);
    for (uint i = 0; i < nPanels; i++)
    {
        uint b = hitPanels[i] * RowsPerPanel;
        for (uint k = thread; k < RowsPerPanel; k += 128)
            pick.claim(b + k, distanceTo(b + k));
    }
}

system touch after hitClaim once
{
    Screen s = view[0];
    Grab g = grab;
    if (g.active == 0 && Aim.pressed(s))
    {
        uint r = pickedRow();
        if (r != NoRow)
        {
            uint kind = kindOf(r);
            g.begin(r, kind, aim[0].pixel);
            if (kind == KindButton)
                controlValues[r] += 1;
            else if (kind == KindToggle)
                controlValues[r] = controlValues[r] > 0.5 ? 0 : 1;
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
        if (sliderFraction(treeRows(), g.row, placed[panelOf(g.row)], depthOut(g.row), aim[0].ray, frac))
            controlValues[g.row] = frac + 1.0;
    }
}

float sliderValue(uint r, float fallback) => controlValues[r] >= 1.0 ? controlValues[r] - 1.0 : fallback;

system boxQuads after touch each meshlet m (48 corners, 24 triangles) out wallDepth
{
    uint p = min(m.thread / 4, Panels - 1);
    m = placed[p].rowQuad(m, treeRows(), p * RowsPerPanel, 0.0, eyeOn(boxSize));
    raster m

    each fragment ItemInput i
    {
        uint p = drawnTriangle / 2;
        uint r = p * RowsPerPanel;
        float aa = quadAa(i.local);
        Measured card = Box(laidBoxes[r].size(), 14).measured(i.local);
        colour base = colours.oklch(0.20, 0.05, float(p) / float(Panels));
        colour c = base;
        c.paint(Stripes(16).moved(float2(time * 8, 0)).filled(i.local, aa), base.brightened(1.25));
        c.paint(card.outlined(2, aa), base.brightened(1.8));
        merge c.withAlpha(card.filled(aa)) into wallColour;
        merge float4(i.world, 1) into wallWorld;
    }
}

const uint FrontPerPanel = 5;
const uint FrontTotal = Panels * FrontPerPanel;

uint frontRowAt(uint nth) => (nth / FrontPerPanel) * RowsPerPanel + 1 + (nth % FrontPerPanel);

system frontQuads after boxQuads each meshlet m (240 corners, 120 triangles) in wallDepth
{
    uint r = frontRowAt(min(m.thread / 4, FrontTotal - 1));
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
    bool hov = r == pickedRow();
    bool held = grab.holding(r);
    colour accent = colours.oklch(0.74, 0.18, float(p) / float(Panels));

    if (l == 5)
    {
        float v = sliderValue(r, 0.3 + 0.05 * float(p));
        colour c = colours.transparent;
        c.paint(shape.filled(aa), colour(0.10, 0.12, 0.17));
        c.paint(shape.outlined(hov || held ? 2 : 1.2, aa), hov || held ? colour(1.0, 0.88, 0.4) : colour(0.28, 0.33, 0.42));
        float trackW = size.x - 22;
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
        c.paint(Box(float2(42, 18), 9).moved(float2(size.x * 0.5 - 30, 0)).filled(i.local, aa), on ? accent : colour(0.24, 0.27, 0.35));
        c.paint(Circle(7).moved(float2(size.x * 0.5 - 30 + (on ? 10 : -10), 0)).filled(i.local, aa), colours.white);
        c.paint(Label((on ? text("ON") : text("OFF")).sans(), 12).moved(float2(-28, 0)).filled(i.local, aa), colours.white);
        return c;
    }

    colour fill = l == 1 ? accent.tinted(colour(0.14, 0.17, 0.23), 0.65)
                         : held ? accent.brightened(0.8) : hov ? accent.brightened(1.15) : accent.tinted(colour(0.16, 0.22, 0.34), 0.45);
    colour c = colours.transparent;
    c.paint(shape.filled(aa), fill);
    c.paint(shape.outlined(hov ? 2.5 : 1.4, aa), hov ? colour(1.0, 0.90, 0.42) : fill.brightened(1.4));

    if (l == 1)
    {
        Text title = text("PANEL ").appended(p + 1);
        c.paint(Label(title.sans(), 15).filled(i.local, aa), colours.white);
    }
    else
    {
        Text bt = text("PRESS ").appended(uint(controlValues[r]));
        c.paint(Label(bt.sans(), 12).filled(i.local, aa), colours.white);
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
    c.paint(Circle(4).filled(fromAim), pickedRow() != NoRow ? colour(1.0, 0.86, 0.35) : colours.white);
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
    uint hit = pickedRow();
    Text msg = hit != NoRow ? text("SLABS ").appended(hitPanelCount[0]).appended(text("  HIT ")).appended(hit)
                            : text("SLABS ").appended(hitPanelCount[0]);
    c.paint(Label(msg.sans(), 15).filled(i.local, 1), hit != NoRow ? colour(1.0, 0.86, 0.35) : colours.white);
    return c;
}
