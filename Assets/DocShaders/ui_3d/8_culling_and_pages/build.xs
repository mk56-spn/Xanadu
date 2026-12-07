// Step 8: Frustum culling and QuadPages.
// A 24-panel ring around the player (~240 rows), each panel a tree of its own in one LayoutRows block; which rows each
// material draws is [Cached], so it builds once.
// Each frame, placePanels tests each panel's 3D slab with visibleTo() and emits visible rows into QuadPages (32 quads per meshlet page);
// indirect mesh draws launch only as many workgroups as survived culling.
import xanadu;
import ui;
import ui.layout;
import ui.spatial;
import ui.walk;

const uint Panels = 24;
const uint RowsPerPanel = 10; // 0 root, 1 header, 2 body, 3 left, 4 right, 5..6 buttons, 7 toggle, 8..9 sliders
const uint Nodes = Panels * RowsPerPanel;
const uint ParentLevels = 3;
const uint MostPages = Nodes / 32 + Panels;
const float EyeHeight = 230;

const uint KindBox = 0, KindFront = 1;
const uint KindButton = 1, KindToggle = 2, KindSlider = 3;

[Default(8)] uniform float rise;

resource Walker walker;
resource Grab grab;
outbox PointerHold hold;
[Screen(1920, 1080)] inbox Screen view;

block LayoutRows tree[Nodes, ParentLevels];

// Which rows each material draws ([Cached] once)
[Cached] list uint lookRows[2 * Nodes];        // 0: boxes (roots), 1: front rows (offset Nodes)
[Cached] list uint2 panelLooks[Panels * 2];    // per panel, (start, count) per material

// Per-frame culling & interaction state
list UiPlane placed[Panels];
list uint visPageCount[2];
list uint2 visPages[2 * MostPages];
list uint boxPageCount[1];
list uint frontPageCount[1];

list Aim aim[1];
list uint picked[2];
list uint hitPanels[Panels];
list uint hitPanelCount[1];
list float controlValues[Nodes];

image float4 wallColour;
[Precise] image float4 wallWorld;
[Depth] image float wallDepth;
image float4 shown;

QuadPages wallPages()
{
    QuadPages q;
    q.counts = visPageCount;
    q.pages = visPages;
    q.rows = lookRows;
    q.maxPages = MostPages;
    q.rowStride = Nodes;
    return q;
}

uint panelOf(uint r) => r / RowsPerPanel;
uint localOf(uint r) => r % RowsPerPanel;
uint kindOf(uint r) { uint l = localOf(r); return l == 5 || l == 6 ? KindButton : l == 7 ? KindToggle : l >= 8 ? KindSlider : 0; }
uint depthOf(uint r) { uint l = localOf(r); return l == 0 ? 0 : l <= 2 ? 1 : l <= 4 ? 2 : 3; }
float depthOut(uint r) => float(depthOf(r)) * max(rise, 0.5);
uint pickedRow() => Pick(picked).row();

Eye eyeOn(float2 box) => walker.eye(box, 1.1);

system buildLooks once
{
    for (uint p = 0; p < Panels; p++)
    {
        uint b = p * RowsPerPanel;
        lookRows[p] = b + 0;
        panelLooks[p * 2 + 0] = uint2(p, 1);

        uint fStart = p * 9;
        for (uint k = 0; k < 9; k++)
            lookRows[Nodes + fStart + k] = b + 1 + k;
        panelLooks[p * 2 + 1] = uint2(fStart, 9);
    }
}

system setupRows once
{
    for (uint r = 0; r < Nodes; r++)
        tree.clear(r);

    for (uint p = 0; p < Panels; p++)
    {
        uint b = p * RowsPerPanel;
        tree.boxes[b + 0] = centred(float2(420, 250));
        tree.containers[b + 0] = Container.fixedStack(0, AlignStart, AlignStretch, 14, 10);

        tree.boxes[b + 1] = centred(float2(392, 38));
        tree.boxes[b + 2] = centred(float2(392, 174));
        tree.containers[b + 2] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, 0, 10);
        tree.flexes[b + 2] = Flex.grows(float2(392, 174));

        tree.boxes[b + 3] = centred(float2(191, 174));
        tree.containers[b + 3] = Container.fixedStack(0, AlignStart, AlignStretch, 8, 8);
        tree.flexes[b + 3] = Flex.grows(float2(191, 174));

        tree.boxes[b + 4] = centred(float2(191, 174));
        tree.containers[b + 4] = Container.fixedStack(0, AlignStart, AlignStretch, 8, 8);
        tree.flexes[b + 4] = Flex.grows(float2(191, 174));

        for (uint k = 5; k < 10; k++)
        {
            tree.boxes[b + k] = centred(float2(175, 44));
            tree.flexes[b + k] = Flex.grows(float2(175, 44));
            tree.takesInput[b + k] = 1;
        }

        // Each panel its own tree: root (header, body), body (left, right), left (buttons), right (toggle, sliders).
        tree.parents[b + 1] = b + 0;
        tree.parents[b + 2] = b + 0;
        tree.parents[b + 3] = b + 2;
        tree.parents[b + 4] = b + 2;
        for (uint k = 5; k < 8; k++)
            tree.parents[b + k] = b + 3;
        for (uint k = 8; k < 10; k++)
            tree.parents[b + k] = b + 4;
    }
    tree.shape();
}

system prep after setupRows each r < Nodes
{
    tree.prep(r);
}

system layOut after prep each thread < 512 in groups of 512
{
    tree.layOut(thread);
}

system walk once
{
    Walker w = walker;
    w.start(float3(0, -EyeHeight, 0), 0.0, 0.06);
    w.step(700, EyeHeight, 2400, 1400, 3.5, grab.holdingKind(KindSlider));
    walker = w;
}

system clearPages after walk once
{
    wallPages().clear(2);
}

system placePanels after layOut, clearPages each p < Panels
{
    uint b = p * RowsPerPanel;
    float2 size = tree.laidBoxes[b].size();
    float2 topLeft = tree.worlds[b].world().place.apply(tree.laidBoxes[b].min);
    float angle = float(p) * TAU / float(Panels);
    float radius = 1250 + (p % 2) * 260;
    float3 at = float3(sin(angle) * radius, 0, cos(angle) * radius);
    float3 inward = normalize(float3(-sin(angle), 0, -cos(angle)));

    UiPlane plane;
    if (p % 4 == 1)
        plane = UiPlane.tilted(at - float3(0, 330, 0), inward, 0.35, size, 0.9, topLeft);
    else if (p % 4 == 2)
        plane = UiPlane.tilted(at - float3(0, 110, 0) + inward * 120, inward, -0.55, size, 0.78, topLeft);
    else
        plane = UiPlane.upright(at, inward, size, 1.0, topLeft);
    placed[p] = plane;

    float2 screenSize = view[0].size;
    float2 standing = size * plane.origin.w;
    if (!plane.visibleTo(eyeOn(screenSize), screenSize, standing, max(rise, 0.5) * 4.0))
        return;

    QuadPages qp = wallPages();
    uint2 r0 = panelLooks[p * 2 + 0];
    uint2 r1 = panelLooks[p * 2 + 1];
    qp.emit(0, r0.x, r0.y);
    qp.emit(1, r1.x, r1.y);
}

system pageLooks after placePanels once
{
    QuadPages qp = wallPages();
    boxPageCount[0] = qp.pageCount(0);
    frontPageCount[0] = qp.pageCount(1);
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
    float2 standing = tree.laidBoxes[p * RowsPerPanel].size() * plane.origin.w;
    if (!plane.hitsSlab(aim[0].ray, standing, max(rise, 0.5) * 4.0))
        return;
    uint slot;
    InterlockedAdd(hitPanelCount[0], 1, slot);
    if (slot < Panels)
        hitPanels[slot] = p;
}

float distanceTo(uint r)
{
    if (localOf(r) < 5)
        return asfloat(NoHit);
    return rowHitDistance(tree, r, placed[panelOf(r)], depthOut(r), aim[0].ray);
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
        if (sliderFraction(tree, g.row, placed[panelOf(g.row)], depthOut(g.row), aim[0].ray, frac))
            controlValues[g.row] = frac + 1.0;
    }
}

float sliderValue(uint r, float fallback) => controlValues[r] >= 1.0 ? controlValues[r] - 1.0 : fallback;

system boxQuads after touch, pageLooks launch row page in boxPageCount each meshlet m (128 corners, 64 triangles) counts wallPages().quadCounts(0, copy) out wallDepth
{
    uint count = wallPages().quadCounts(0, copy).x / 4;
    uint r = wallPages().rowOf(0, copy, min(m.thread / 4, max(count, 1u) - 1));
    m = placed[panelOf(r)].rowQuad(m, tree, r, 0.0, eyeOn(boxSize));
    raster m

    each fragment ItemInput i
    {
        uint r = wallPages().drawnRow(0, copy, drawnTriangle);
        uint p = panelOf(r);
        float aa = quadAa(i.local);
        Measured card = Box(tree.laidBoxes[r].size(), 14).measured(i.local);
        colour base = colours.oklch(0.20, 0.05, float(p) / float(Panels));
        colour c = base;
        c.paint(Stripes(16).moved(float2(time * 8, 0)).filled(i.local, aa), base.brightened(1.25));
        c.paint(card.outlined(2, aa), base.brightened(1.8));
        merge c.withAlpha(card.filled(aa)) into wallColour;
        merge float4(i.world, 1) into wallWorld;
    }
}

system frontQuads after boxQuads launch row page in frontPageCount each meshlet m (128 corners, 64 triangles) counts wallPages().quadCounts(1, copy) in wallDepth
{
    uint count = wallPages().quadCounts(1, copy).x / 4;
    uint r = wallPages().rowOf(1, copy, min(m.thread / 4, max(count, 1u) - 1));
    m = placed[panelOf(r)].rowQuad(m, tree, r, depthOut(r), eyeOn(boxSize));
    raster m

    each fragment ItemInput i
    {
        merge frontLook(i) into wallColour with blend mix;
    }
}

float4 frontLook(ItemInput i)
{
    uint r = wallPages().drawnRow(1, copy, drawnTriangle);
    uint p = panelOf(r);
    uint l = localOf(r);
    if (l == 2)
        return colours.transparent;

    float2 size = tree.laidBoxes[r].size();
    float aa = quadAa(i.local);
    Measured shape = Box(size, 8).measured(i.local);
    bool hov = r == pickedRow();
    bool held = grab.holding(r);
    colour accent = colours.oklch(0.74, 0.18, float(p) / float(Panels));

    if (l == 3 || l == 4)
    {
        colour c = colours.transparent;
        c.paint(shape.filled(aa), colour(0.14, 0.17, 0.24).withAlpha(0.72));
        c.paint(shape.outlined(1, aa), colour(0.30, 0.36, 0.48));
        return c;
    }

    if (l >= 8)
    {
        float v = sliderValue(r, 0.35 + 0.02 * float(p));
        colour c = colours.transparent;
        c.paint(shape.filled(aa), colour(0.10, 0.12, 0.17));
        c.paint(shape.outlined(hov || held ? 2 : 1.2, aa), hov || held ? colour(1.0, 0.88, 0.4) : colour(0.28, 0.33, 0.42));
        float trackW = size.x - 18;
        c.paint(Box(float2(trackW, 10), 5).filled(i.local, aa), colour(0.22, 0.26, 0.34));
        float fillW = max(trackW * v, 10);
        c.paint(Box(float2(fillW, 10), 5).moved(float2((fillW - trackW) * 0.5, 0)).filled(i.local, aa), accent);
        float knobX = lerp(-trackW * 0.5 + 5, trackW * 0.5 - 5, v);
        c.paint(Circle(held ? 8.5 : 7).moved(float2(knobX, 0)).filled(i.local, aa), colours.white);
        return c;
    }

    if (l == 7)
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
        c.paint(Label(text("KIOSK ").appended(p + 1).sans(), 15).filled(i.local, aa), colours.white);
    else
        c.paint(Label(text("GO ").appended(uint(controlValues[r])).sans(), 12).filled(i.local, aa), colours.white);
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
    ItemVertex corner(uint k) => view[0].panel(item.corner(k), Rect(24, 24, 560, 68));
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge hudLook(i) into frame with blend mix;
    }
}

float4 hudLook(ItemInput i)
{
    colour c = colours.transparent;
    c.paint(Box(float2(536, 44), 10).filled(i.local, 1), colour(0.03, 0.04, 0.06, 0.72));
    uint pages = boxPageCount[0] + frontPageCount[0];
    Text msg = text("ROWS ").appended(Nodes).appended(text("  PAGES ")).appended(pages);
    c.paint(Label(msg.sans(), 15).filled(i.local, 1), colours.white);
    return c;
}
