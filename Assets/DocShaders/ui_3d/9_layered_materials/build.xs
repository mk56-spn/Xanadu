// Step 9: Splitting 3D controls by blend mode (layered materials).
// Different kinds of rows need different blends: opaque boxes write wallDepth, then translucent glass buttons (mix),
// glowing meters (premultiplied), and luminous captions (add) each get their own indirect mesh draw testing wallDepth.
import xanadu;
import ui;
import ui.layout;
import ui.spatial;
import ui.walk;

const uint Panels = 24;
const uint RowsPerPanel = 10; // 0 root, 1 header(Caption), 2 body, 3 left, 4 right, 5..6 buttons, 7 button, 8..9 meters
const uint Nodes = Panels * RowsPerPanel;
const uint ParentLevels = 3;
const uint MostPages = Nodes / 32 + Panels;
const float EyeHeight = 230;
const float HazeFar = 14000;

enum Look : uint
{
    Boxes,
    Buttons,
    Meters,
    Captions,
};
const uint Looks = 4;
const uint KindButton = 1, KindMeter = 2;

[Default(8)] uniform float rise;

resource Walker walker;
resource Grab grab;
outbox PointerHold hold;
[Screen(1920, 1080)] inbox Screen view;

block LayoutRows tree[Nodes, ParentLevels];
block QuadPages wallPages[Looks, Nodes, MostPages];
list uint2 panelLooks[Panels * Looks];

list UiPlane placed[Panels];
list uint boxPages[1];
list uint buttonPages[1];
list uint meterPages[1];
list uint captionPages[1];

list Aim aim[1];
block Pick pick;
block Gathered<uint> hitPanels[Panels];
list float controlValues[Nodes];

image float4 wallColour;
[Precise] image float4 wallWorld;
[Depth] image float wallDepth;
image float4 shown;

uint panelOf(uint r) => r / RowsPerPanel;
uint localOf(uint r) => r % RowsPerPanel;
uint kindOf(uint r) { uint l = localOf(r); return l >= 5 && l <= 7 ? KindButton : l >= 8 ? KindMeter : 0; }
uint depthOf(uint r) { uint l = localOf(r); return l == 0 ? 0 : l <= 2 ? 1 : l <= 4 ? 2 : 3; }
float depthOut(uint r) => float(depthOf(r)) * max(rise, 0.5);

Eye eyeOn(float2 box) => walker.eye(box, 1.1);

system buildLooks once
{
    for (uint p = 0; p < Panels; p++)
    {
        uint b = p * RowsPerPanel;

        // Material 0: Boxes (only root panel opaque so sub-containers can be frosted glass)
        wallPages.setRow(uint(Look.Boxes), p, b + 0);
        panelLooks[p * Looks + uint(Look.Boxes)] = uint2(p, 1);

        // Material 1: Buttons (5, 6, 7) + translucent inner panels (3, 4)
        uint btnStart = p * 5;
        wallPages.setRow(uint(Look.Buttons), btnStart + 0, b + 3);
        wallPages.setRow(uint(Look.Buttons), btnStart + 1, b + 4);
        wallPages.setRow(uint(Look.Buttons), btnStart + 2, b + 5);
        wallPages.setRow(uint(Look.Buttons), btnStart + 3, b + 6);
        wallPages.setRow(uint(Look.Buttons), btnStart + 4, b + 7);
        panelLooks[p * Looks + uint(Look.Buttons)] = uint2(btnStart, 5);

        // Material 2: Meters (8, 9)
        uint mStart = p * 2;
        wallPages.setRow(uint(Look.Meters), mStart + 0, b + 8);
        wallPages.setRow(uint(Look.Meters), mStart + 1, b + 9);
        panelLooks[p * Looks + uint(Look.Meters)] = uint2(mStart, 2);

        // Material 3: Captions (1)
        wallPages.setRow(uint(Look.Captions), p, b + 1);
        panelLooks[p * Looks + uint(Look.Captions)] = uint2(p, 1);
    }
}

system setupRows once
{
    for (uint r = 0; r < Nodes; r++)
        tree.clear(r);

    for (uint p = 0; p < Panels; p++)
    {
        uint b = p * RowsPerPanel;
        tree.size(b + 0, float2(420, 250));
        tree.containers[b + 0] = Container.fixedStack(Vertical, AlignStart, AlignStretch, 14, 10);

        tree.size(b + 1, float2(392, 38));
        tree.flex(b + 2, float2(392, 174));
        tree.containers[b + 2] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, 0, 10);

        tree.flex(b + 3, float2(191, 174));
        tree.containers[b + 3] = Container.fixedStack(Vertical, AlignStart, AlignStretch, 8, 8);

        tree.flex(b + 4, float2(191, 174));
        tree.containers[b + 4] = Container.fixedStack(Vertical, AlignStart, AlignStretch, 8, 8);

        for (uint k = 5; k < 10; k++)
        {
            tree.flex(b + k, float2(175, 44));
            tree.takesInput[b + k] = 1;
        }

        // Each panel its own tree: root (header, body), body (left, right), left (buttons), right (button, meters).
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

tree.run() after setupRows;

system walk once
{
    Walker w = walker;
    w.start(float3(0, -EyeHeight, 0), 0.0, 0.06);
    w.step(700, EyeHeight, 2400, 1400, 3.5, grab.holdingKind(KindMeter));
    walker = w;
}

system clearPages after buildLooks, walk once
{
    wallPages.clear();
}

system placePanels after tree_run, clearPages each p < Panels
{
    uint b = p * RowsPerPanel;
    float2 size = tree.laidBoxes[b].size();
    float2 topLeft = tree.topLeft(b);
    float angle = float(p) * TAU / float(Panels);
    float radius = 1200 + (p % 2) * 280;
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

    float2 screenSize = view.size;
    float2 standing = size * plane.origin.w;
    if (!plane.visibleTo(eyeOn(screenSize), screenSize, standing, max(rise, 0.5) * 4.0))
        return;

    for (uint m = 0; m < Looks; m++)
    {
        uint2 rng = panelLooks[p * Looks + m];
        wallPages.emit(m, rng.x, rng.y);
    }
}

system pageLooks after placePanels once
{
    boxPages[0] = wallPages.pageCount(uint(Look.Boxes));
    buttonPages[0] = wallPages.pageCount(uint(Look.Buttons));
    meterPages[0] = wallPages.pageCount(uint(Look.Meters));
    captionPages[0] = wallPages.pageCount(uint(Look.Captions));
}

system aimAt after walk once
{
    Grab g = grab;
    float2 pixel = g.aimPixel(view, g.kind == KindMeter);
    if (g.active != 0)
        grab = g;
    aim[0] = Aim.fromScreen(view, eyeOn(view.size), pixel);
    pick.clear();
    hitPanels.clear();
}

system hitFindPanels after aimAt, placePanels each p < Panels
{
    UiPlane plane = placed[p];
    float2 standing = tree.laidBoxes[p * RowsPerPanel].size() * plane.origin.w;
    if (plane.hitsSlab(aim[0].ray, standing, max(rise, 0.5) * 4.0))
        hitPanels.add(p);
}

float distanceTo(uint r)
{
    if (localOf(r) < 5)
        return noHit();
    return rowHitDistance(tree, r, placed[panelOf(r)], depthOut(r), aim[0].ray);
}

system hitTest after hitFindPanels each thread < 128 in groups of 64
{
    uint nPanels = hitPanels.count;
    for (uint i = 0; i < nPanels; i++)
    {
        uint b = hitPanels[i] * RowsPerPanel;
        for (uint k = thread; k < RowsPerPanel; k += 128)
            pick.test(distanceTo(b + k));
    }
}

system hitClaim after hitTest each thread < 128 in groups of 64
{
    if (!pick.hasHit())
        return;
    uint nPanels = hitPanels.count;
    for (uint i = 0; i < nPanels; i++)
    {
        uint b = hitPanels[i] * RowsPerPanel;
        for (uint k = thread; k < RowsPerPanel; k += 128)
            pick.claim(b + k, distanceTo(b + k));
    }
}

system touch after hitClaim once
{
    Grab g = grab;
    if (g.active == 0 && Aim.pressed(view))
    {
        uint r = pick.row();
        if (r != NoRow)
        {
            uint kind = kindOf(r);
            g.begin(r, kind, aim[0].pixel);
            if (kind == KindButton)
                controlValues[r] += 1;
        }
        else if (!cursor.captured)
        {
            hold.take();
        }
    }

    g.releaseIfUp();
    grab = g;

    if (g.holdingKind(KindMeter))
    {
        float frac = 0;
        if (sliderFraction(tree, g.row, placed[panelOf(g.row)], depthOut(g.row), aim[0].ray, frac))
            controlValues[g.row] = frac + 1.0;
    }
}

float meterValue(uint r, uint p) => controlValues[r] >= 1.0 ? controlValues[r] - 1.0 : 0.5 + 0.4 * sin(time * 1.4 + float(p + r) * 0.45);

MeshPart quadFor(MeshPart m, Look look)
{
    uint count = wallPages.quadCounts(uint(look), copy).x / 4;
    uint r = wallPages.rowOf(uint(look), copy, min(m.thread / 4, max(count, 1u) - 1));
    return placed[panelOf(r)].rowQuad(m, tree, r, depthOut(r), eyeOn(boxSize));
}

colour lit(uint r, colour c) => r == pick.row() ? c.tinted(colour(1.0, 0.85, 0.35), 0.5) : c;

// 1. Boxes: opaque (writes wallDepth & wallWorld)
system boxQuads after touch, pageLooks launch in boxPages each meshlet m (128 corners, 64 triangles) counts wallPages.quadCounts(uint(Look.Boxes), copy) out wallDepth
{
    m = quadFor(m, Look.Boxes);
    raster m

    each fragment i
    {
        uint r = wallPages.drawnRow(uint(Look.Boxes), copy, drawnTriangle);
        uint p = panelOf(r);
        float aa = quadAa(i.local);
        Measured card = Box(tree.laidBoxes[r].size(), 14).measured(i.local);
        colour base = colours.oklch(0.18, 0.05, float(p) / float(Panels));
        colour c = base;
        c.paint(Stripes(16).moved(float2(time * 9, 0)).filled(i.local, aa), base.brightened(1.32));
        c.paint(card.outlined(2, aa), base.brightened(1.9));
        merge c.withAlpha(card.filled(aa)) into wallColour;
        merge float4(i.world, 1) into wallWorld;
    }
}

// 2. Buttons & frosted sub-boxes: mix blend
system buttonQuads after boxQuads launch in buttonPages each meshlet m (128 corners, 64 triangles) counts wallPages.quadCounts(uint(Look.Buttons), copy) in wallDepth
{
    m = quadFor(m, Look.Buttons);
    raster m

    each fragment i
    {
        uint r = wallPages.drawnRow(uint(Look.Buttons), copy, drawnTriangle);
        uint p = panelOf(r);
        uint l = localOf(r);
        float2 size = tree.laidBoxes[r].size();
        float aa = quadAa(i.local);
        Measured shape = Box(size, 8).measured(i.local);
        if (l <= 4)
        {
            colour c = colours.transparent;
            c.paint(shape.filled(aa), colour(0.10, 0.14, 0.22, 0.45));
            c.paint(shape.outlined(1.2, aa), colour(0.35, 0.45, 0.65, 0.7));
            merge c into wallColour with blend mix;
        }

        colour accent = colours.oklch(0.70, 0.18, float(p) / float(Panels));
        float alpha = grab.holding(r) ? 0.85 : r == pick.row() ? 0.62 : 0.36;
        colour c = colours.transparent;
        c.paint(shape.filled(aa), lit(r, accent).withAlpha(alpha));
        c.paint(shape.outlined(1.8, aa), r == pick.row() ? colour(1.0, 0.88, 0.4) : colours.white);
        uint presses = uint(controlValues[r]);
        Label word = Label(presses > 0 ? text("GO ").appended(presses).sans() : text("GLASS").sans(), 14);
        c.paint(word.filled(i.local, aa), colours.white);
        merge c into wallColour with blend mix;
    }
}

// 3. Meters: premultiplied blend (dark track + glowing fill)
system meterQuads after buttonQuads launch in meterPages each meshlet m (128 corners, 64 triangles) counts wallPages.quadCounts(uint(Look.Meters), copy) in wallDepth
{
    m = quadFor(m, Look.Meters);
    raster m

    each fragment i
    {
        uint r = wallPages.drawnRow(uint(Look.Meters), copy, drawnTriangle);
        uint p = panelOf(r);
        float2 size = tree.laidBoxes[r].size();
        float aa = quadAa(i.local);
        float full = meterValue(r, p);
        float rad = 9.0;
        float2 barSize = float2(size.x - 16, rad * 2);
        float track = Box(barSize, rad).filled(i.local, aa);
        float fillW = max(barSize.x * full, rad * 2);
        float fill = Box(float2(fillW, barSize.y), rad).moved(float2((fillW - barSize.x) * 0.5, 0)).filled(i.local, aa);
        float knobX = lerp(-barSize.x * 0.5 + rad, barSize.x * 0.5 - rad, full);
        float knob = Circle(grab.holding(r) ? rad * 1.15 : rad * 0.95).moved(float2(knobX, 0)).filled(i.local, aa);

        float4 under = colours.black.withAlpha(0.75) * track;
        colour glowCol = lit(r, colours.oklch(0.78, 0.22, float(p) / float(Panels)).brightened(1.5));
        float4 glow = float4(glowCol.rgb * fill, 0);
        merge lerp(under * (1 - fill) + glow, colours.white, knob) into wallColour with blend premultiplied;
    }
}

// 4. Captions: additive blend (luminous labels)
system captionQuads after meterQuads launch in captionPages each meshlet m (128 corners, 64 triangles) counts wallPages.quadCounts(uint(Look.Captions), copy) in wallDepth
{
    m = quadFor(m, Look.Captions);
    raster m

    each fragment i
    {
        uint r = wallPages.drawnRow(uint(Look.Captions), copy, drawnTriangle);
        uint p = panelOf(r);
        float aa = quadAa(i.local);
        colour hue = colours.oklch(0.84, 0.16, frac(i.local.x / 180 - time * 0.35 + float(p) * 0.12));
        Label words = Label(text("MATERIAL KIOSK ").appended(p + 1).sans(), 18);
        merge hue.withAlpha(words.filled(i.local, aa)) into wallColour with blend add;
    }
}

colour skyToward(float3 way) => colour(0.14, 0.17, 0.23).tinted(colour(0.03, 0.04, 0.08), saturate(-way.y * 2.2));

colour hazed(colour c, float3 way, float far) => c.tinted(skyToward(float3(way.x, 0, way.z)), saturate(far / HazeFar));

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

    colour c = far > 0 ? hazed(floorAt(ray.at(far), far, eye.focal), ray.direction, far) : skyToward(ray.direction);
    if (seen.w > 0.5)
        c = c.tinted(hazed(colour(wall.rgb), ray.direction, distance(seen.xyz, eye.position)), saturate(wall.a));

    float2 fromAim = aim[0].cursorOffset(float2(px.at), px.canvas.size, view.size);
    c.paint(Circle(6).filled(fromAim), colours.black);
    c.paint(Circle(4).filled(fromAim), pick.row() != NoRow ? colour(1.0, 0.86, 0.35) : colours.white);
    px.value = c;
}

present(shown);

system hud once
{
    ItemVertex corner(uint k) => view.panel(item.corner(k), Rect(24, 24, 620, 68));
    raster quad of corner

    each fragment i
    {
        colour c = colours.transparent;
        c.paint(Box(float2(596, 44), 10).filled(i.local, 1), colour(0.03, 0.04, 0.06, 0.72));
        uint pages = boxPages[0] + buttonPages[0] + meterPages[0] + captionPages[0];
        Text msg = text("4 MATS  PAGES ").appended(pages);
        c.paint(Label(msg.sans(), 15).filled(i.local, 1), colours.white);
        merge c into frame with blend mix;
    }
}
