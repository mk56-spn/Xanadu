// Step 10: A living 2D GPU UI studio.
// Combines ui.screen, ui.layout (stacks, grid, flex, scroll + clip, anchored badge), tweenPoses & turns,
// hit-testing with rowHolds / pointedAt, and live [Typeset] text written by the GPU.
import xanadu;
import ui;
import ui.layout;

const uint Swatches = 6;
const uint Presets = 8;
const uint Nodes = 24 + Presets; // 32 rows (0..31)
const uint ParentLevels = 6;

// Tree indices:
// 0: Root (840x456, fixed, vertical)
//   1: Header (Horizontal: 4 title flex, 5 Reset button)
//   2: Body (Horizontal flex: 6 Sidebar, 7 Right pane)
//     6: Sidebar (vertical width 226: 8 Speed, 9 Glow, 10 Spin toggle, 11 Preview)
//     7: Right pane (vertical flex: 12 Swatch grid, 13 Scroll row)
//       12: Swatch grid (3x2: 14..19)
//       13: Scroll row (Horizontal flex: 20 Viewport, 21 Scrollbar)
//         20: Viewport (clips, scrolls child 22)
//           22: Content column (AutoHeight: 23..30 preset items)
//   3: Footer (live [Typeset] bar)
//   31: Anchored "GPU" badge (ignoresLayout = 1, pinned top-right of Root)

struct State
{
    uint started;
    uint hovered;
    uint dragging;      // 0: none, 8: speed, 9: glow, 21: scrollbar
    uint swatch;
    uint preset;
    uint spin;
    float speed;
    float glow;
    float scrollY;
    float targetScroll;
    float hoverScale[Nodes];
};

resource State state;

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
list LevelParent levelParents[10];
list uint levelStarts[ParentLevels + 2];
list Asked asked[Nodes];
list uint rowFlags[Nodes];
list LaidBox laidBoxes[Nodes];
list LaidPosition laidPositions[Nodes];
list LaidWorld worlds[Nodes];

[Screen(960, 540)] inbox Screen view;
outbox uint status[64];
[Typeset(status, 18, bold)] inbox Glyph statusText;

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

system setup once
{
    State st = state;
    if (st.started == 0)
    {
        st.started = 1;
        st.swatch = 1;
        st.preset = 0;
        st.spin = 1;
        st.speed = 0.55;
        st.glow = 0.70;
        for (uint r = 0; r < Nodes; r++)
            st.hoverScale[r] = 1.0;
        state = st;
    }

    LayoutRows rows = treeRows();
    for (uint r = 0; r < Nodes; r++)
    {
        clearRow(rows, r);
        containers[r] = (Container)0;
    }

    // 0: Root
    positions[0] = float2(480, 270);
    boxes[0] = centred(float2(840, 456));
    containers[0] = fixedStack(0, AlignStart, AlignStretch, 16, 10);

    // 1: Header (4 title flex, 5 Reset)
    boxes[1] = centred(float2(808, 46));
    containers[1] = fixedStack(Horizontal, AlignStart, AlignStretch, 8, 8);
    boxes[4] = centred(float2(180, 30));
    flexes[4] = { float2(180, 30), float2(120, 0), float2(0), 1.0, 3 };
    boxes[5] = centred(float2(96, 30));
    takesInput[5] = 1;

    // 2: Body (6 Sidebar, 7 Right pane)
    boxes[2] = centred(float2(808, 300));
    containers[2] = fixedStack(Horizontal, AlignStart, AlignStretch, 0, 12);
    flexes[2] = { float2(808, 300), float2(0), float2(0), 1.0, 3 };

    // 6: Sidebar
    boxes[6] = centred(float2(230, 300));
    containers[6] = fixedStack(0, AlignStart, AlignStretch, 10, 8);
    boxes[8] = centred(float2(210, 44));
    boxes[9] = centred(float2(210, 44));
    boxes[10] = centred(float2(210, 38));
    boxes[11] = centred(float2(210, 100));
    flexes[11] = { float2(210, 100), float2(0), float2(0), 1.0, 3 };
    takesInput[8] = 1;
    takesInput[9] = 1;
    takesInput[10] = 1;

    // 7: Right pane (12 Swatch grid, 13 Scroll row)
    boxes[7] = centred(float2(540, 300));
    containers[7] = fixedStack(0, AlignStart, AlignStretch, 0, 10);
    flexes[7] = { float2(540, 300), float2(0), float2(0), 1.0, 3 };

    // 12: 3x2 Swatch grid
    Container grid = Container.grid(3, AlignCenter, 8, 8, 8);
    grid.main = AlignCenter;
    boxes[12] = centred(float2(540, 120));
    containers[12] = grid;
    for (uint k = 0; k < Swatches; k++)
    {
        uint r = 14 + k;
        boxes[r] = centred(float2(166, 44));
        takesInput[r] = 1;
    }

    // 13: Scroll row (20 Viewport, 21 Scrollbar)
    boxes[13] = centred(float2(540, 160));
    containers[13] = fixedStack(Horizontal, AlignStart, AlignStretch, 0, 8);
    flexes[13] = { float2(540, 160), float2(0), float2(0), 1.0, 3 };

    // 20: Viewport
    boxes[20] = centred(float2(510, 160));
    containers[20] = fixedStack(0, AlignStart, AlignStretch, 0, 0);
    flexes[20] = { float2(510, 160), float2(0), float2(0), 1.0, 3 };
    clips[20] = 1;
    scrolls[20] = { 1, st.scrollY };

    // 21: Scrollbar
    boxes[21] = centred(float2(16, 160));
    takesInput[21] = 1;

    // 22: Content column
    Container contentCol = Container.stack(0, AlignStart, AlignStretch, 8, 6);
    contentCol.flags &= ~AutoWidth;
    boxes[22] = centred(float2(510, 320));
    containers[22] = contentCol;
    for (uint k = 0; k < Presets; k++)
    {
        uint r = 23 + k;
        boxes[r] = centred(float2(494, 42));
        takesInput[r] = 1;
    }

    // 3: Footer
    boxes[3] = centred(float2(808, 36));

    // 31: Anchored top-right badge (pinned outside the stack)
    boxes[31] = centred(float2(64, 22));
    ignoresLayout[31] = 1;
    anchors[31] = { float2(1, 0), float2(1, 0), float2(-18, -10), 1, 0 };

    // Smooth hover & selection pose
    for (uint r = 0; r < Nodes; r++)
        tweenPoses[r] = { float4(0, 0, st.hoverScale[r], st.hoverScale[r]), float4(0, 1, 0, 0) };
    if (st.spin != 0)
        turns[14 + st.swatch] = sin(time * (1.5 + st.speed * 4.5)) * 0.06;

    // Child order runs
    childOrder[0] = 1; childOrder[1] = 2; childOrder[2] = 3; childOrder[3] = 31;
    childOrder[4] = 4; childOrder[5] = 5;
    childOrder[6] = 6; childOrder[7] = 7;
    childOrder[8] = 8; childOrder[9] = 9; childOrder[10] = 10; childOrder[11] = 11;
    childOrder[12] = 12; childOrder[13] = 13;
    for (uint k = 0; k < Swatches; k++)
        childOrder[14 + k] = 14 + k;
    childOrder[20] = 20; childOrder[21] = 21;
    childOrder[22] = 22;
    for (uint k = 0; k < Presets; k++)
        childOrder[23 + k] = 23 + k;

    levelParents[0] = makeParent(0, 0, 4, containers[0]);
    levelParents[1] = makeParent(1, 4, 2, containers[1]);
    levelParents[2] = makeParent(2, 6, 2, containers[2]);
    levelParents[3] = makeParent(6, 8, 4, containers[6]);
    levelParents[4] = makeParent(7, 12, 2, containers[7]);
    levelParents[5] = makeParent(12, 14, Swatches, containers[12]);
    levelParents[6] = makeParent(13, 20, 2, containers[13]);
    levelParents[7] = makeParent(20, 22, 1, containers[20]);
    levelParents[8] = makeParent(22, 23, Presets, containers[22]);
    LevelParent top = (LevelParent)0;
    levelParents[9] = top;

    levelStarts[0] = 0;
    levelStarts[1] = 1;
    levelStarts[2] = 3;
    levelStarts[3] = 5;
    levelStarts[4] = 7;
    levelStarts[5] = 8;
    levelStarts[6] = 9;
    levelStarts[7] = 10;
}

system prep after setup each r < Nodes
{
    prepRows(treeRows(), r, 1);
}

system layOut after prep each thread < 512 in groups of 512
{
    layOutRows(treeRows(), thread, ParentLevels, 0xFFFFFFFF);
}

system think after layOut once
{
    Screen s = view[0];
    LayoutRows rows = treeRows();
    State st = state;

    float viewH = laidBoxes[20].size().y;
    float contentH = laidBoxes[22].size().y;
    float maxScroll = max(contentH - viewH, 0.0);

    if (rowHolds(rows, 20, s.at) && cursor.wheel != 0)
        st.targetScroll = clamp(st.targetScroll - cursor.wheel * 44.0, 0.0, maxScroll);

    uint hit = 0;
    for (uint r = Nodes; r-- > 0;)
    {
        if (takesInput[r] != 0 && rowHolds(rows, r, s.at))
        {
            hit = r;
            break;
        }
    }
    st.hovered = hit;

    if (s.pressed && (hit == 8 || hit == 9 || hit == 21))
        st.dragging = hit;

    if (st.dragging != 0)
    {
        uint d = st.dragging;
        Rectangle b = laidBoxes[d];
        float2 lp = pointedAt(worlds[d].world(), s.at, b.size()).local;
        if (d == 8)
            st.speed = saturate((lp.x - b.min.x) / max(b.size().x, 1.0));
        else if (d == 9)
            st.glow = saturate((lp.x - b.min.x) / max(b.size().x, 1.0));
        else if (d == 21)
        {
            st.targetScroll = saturate((lp.y - b.min.y) / max(b.size().y, 1.0)) * maxScroll;
            st.scrollY = st.targetScroll;
        }
        if (!s.held)
            st.dragging = 0;
    }

    st.targetScroll = clamp(st.targetScroll, 0.0, maxScroll);
    st.scrollY = damped(st.scrollY, st.targetScroll, 18.0, dt);

    if (s.released && hit != 0 && rowHolds(rows, hit, s.pressedAt))
    {
        if (hit == 5)
        {
            st.swatch = 1;
            st.preset = 0;
            st.spin = 1;
            st.speed = 0.55;
            st.glow = 0.70;
            st.targetScroll = 0;
        }
        else if (hit == 10)
            st.spin = st.spin == 0 ? 1 : 0;
        else if (hit >= 14 && hit < 14 + Swatches)
            st.swatch = hit - 14;
        else if (hit >= 23 && hit < 23 + Presets)
            st.preset = hit - 23;
    }

    for (uint r = 0; r < Nodes; r++)
    {
        bool active = takesInput[r] != 0 && st.hovered == r;
        bool pressed = active && s.held && rowHolds(rows, r, s.pressedAt);
        float goal = pressed ? 0.96 : active ? 1.04 : 1.0;
        st.hoverScale[r] = damped(st.hoverScale[r], goal, 20.0, dt);
    }

    state = st;

    uint at = glyphs.write(status, 0, text("Swatch "));
    Text sn = Text(); sn.append(st.swatch + 1);
    at = glyphs.write(status, at, sn);
    at = glyphs.write(status, at, text("  Preset "));
    Text pn = Text(); pn.append(st.preset + 1);
    at = glyphs.write(status, at, pn);
    at = glyphs.write(status, at, text("  Speed "));
    Text sp = Text(); sp.append(uint(round(st.speed * 100)));
    glyphs.write(status, at, sp);
}

system backdrop after think once
{
    ItemVertex corner(uint n) => view[0].quad(item.corner(n), Rect(float2(0), view[0].size));
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge float4(0.08, 0.09, 0.12, 1) into frame;
    }
}

system panels after backdrop each r < Nodes
{
    ItemVertex corner(uint n)
    {
        ItemVertex v = item.corner(n);
        Rectangle box = laidBoxes[r];
        float2 world2 = worlds[r].world().place.apply(lerp(box.min, box.max, v.uv));
        v.position = view[0].target(world2);
        v.local = (v.uv - 0.5) * box.size();
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge panelLook(i) into frame;
    }
}

void paintSlider(inout colour c, float2 p, float2 size, float aa, float value, colour accent, Text title)
{
    float trackW = size.x - 22;
    float r = 5;
    c.paint(Box(float2(trackW, r * 2), r).moved(float2(0, 7)).filled(p, aa), colour(0.22, 0.25, 0.34));
    float fillW = max(trackW * value, r * 2);
    c.paint(Box(float2(fillW, r * 2), r).moved(float2((fillW - trackW) * 0.5, 7)).filled(p, aa), accent);
    float knobX = lerp(-trackW * 0.5 + r, trackW * 0.5 - r, value);
    c.paint(Circle(7.5).moved(float2(knobX, 7)).filled(p, aa), colours.white);
    c.paint(Label(title.sans(), 11).moved(float2(0, -11)).filled(p, aa), colours.white.withAlpha(0.85));
}

float4 panelLook(ItemInput i)
{
    if (copy == 2 || copy == 7 || copy == 13 || copy == 22)
        return colours.transparent;

    Rectangle box = laidBoxes[copy];
    float2 size = box.size();
    let w = worlds[copy].world();
    float2 treeP = w.place.apply(i.local + box.centre());
    if (!w.cut.keeps(treeP))
        return colours.transparent;

    State st = state;
    float aa = 1.0 / max(view[0].scale, 1e-3);
    colour accent = colours.oklch(0.75, 0.19, float(st.swatch) / float(Swatches));
    bool hov = takesInput[copy] != 0 && st.hovered == copy;

    if (copy == 21)
    {
        float viewH = laidBoxes[20].size().y;
        float contentH = max(laidBoxes[22].size().y, viewH);
        float maxScroll = max(contentH - viewH, 1.0);
        float thumbH = max(size.y * (viewH / contentH), 24.0);
        float thumbY = lerp(-size.y * 0.5 + thumbH * 0.5, size.y * 0.5 - thumbH * 0.5, saturate(st.scrollY / maxScroll));
        colour c = colours.transparent;
        c.paint(Box(size, size.x * 0.5).filled(i.local, aa), colour(0.14, 0.17, 0.23));
        c.paint(Box(float2(size.x - 4, thumbH), (size.x - 4) * 0.5).moved(float2(0, thumbY)).filled(i.local, aa),
            hov || st.dragging == 21 ? accent : colour(0.45, 0.52, 0.65));
        return c;
    }

    if (copy == 11)
    {
        colour c = colours.transparent;
        Measured frameBox = Box(size, 12).measured(i.local);
        c.paint(frameBox.filled(aa), colour(0.10, 0.11, 0.15));
        c.paint(frameBox.outlined(1.2, aa), colour(0.24, 0.28, 0.36));
        float spinAngle = st.spin != 0 ? time * (0.6 + st.speed * 3.0) : 0.0;
        uint sides = 3 + st.preset % 5;
        float radius = 22 + 8 * st.glow;
        c.paint(Polygon(sides, radius).rotated(spinAngle).haloed(i.local, 6 + st.glow * 18),
            accent.withAlpha(0.45 * st.glow), blend.add);
        c.paint(Polygon(sides, radius).rotated(spinAngle).filled(i.local, aa), accent);
        return c;
    }

    if (copy == 31)
    {
        colour c = colours.transparent;
        Measured badge = Box(size, 11).measured(i.local);
        c.paint(badge.filled(aa), accent);
        c.paint(Label(text("GPU").sans(), 11).filled(i.local, aa), colour(0.08, 0.08, 0.06));
        return c;
    }

    Measured shape = Box(size, copy == 0 ? 16 : copy == 20 ? 12 : 8).measured(i.local);
    colour fill = colour(0.16, 0.19, 0.25);
    if (copy == 0) fill = colour(0.13, 0.15, 0.20);
    else if (copy == 1 || copy == 6 || copy == 12) fill = colour(0.16, 0.19, 0.25);
    else if (copy == 3 || copy == 20) fill = colour(0.10, 0.12, 0.16);
    else if (copy == 4) fill = colour(0.19, 0.23, 0.32);
    else if (copy == 5) fill = colour(0.24, 0.28, 0.38);
    else if (copy == 8 || copy == 9) fill = colour(0.14, 0.16, 0.22);
    else if (copy == 10) fill = st.spin != 0 ? accent.tinted(colour(0.15, 0.18, 0.24), 0.35) : colour(0.20, 0.23, 0.30);
    else if (copy >= 14 && copy < 14 + Swatches) fill = colours.oklch(0.68, 0.18, float(copy - 14) / float(Swatches));
    else if (copy >= 23)
    {
        uint idx = copy - 23;
        fill = idx == st.preset ? accent.tinted(colour(0.12, 0.14, 0.18), 0.45) : colour(0.17, 0.20, 0.27);
    }

    if (hov)
        fill = fill.brightened(1.22);

    colour c = colours.transparent;
    c.paint(shape.filled(aa), fill);
    bool sel = (copy >= 14 && copy < 14 + Swatches && (copy - 14) == st.swatch)
            || (copy >= 23 && (copy - 23) == st.preset);
    colour rim = sel ? colours.white : hov ? colour(1.0, 0.86, 0.38) : fill.brightened(1.32);
    c.paint(shape.outlined(sel || hov ? 2 : 1.2, aa), rim);

    if (copy == 4)
        c.paint(Label(text("2D GPU UI STUDIO").sans(), 15).filled(i.local, aa), colours.white);
    else if (copy == 5)
        c.paint(Label(text("RESET").sans(), 13).filled(i.local, aa), colours.white);
    else if (copy == 8)
        paintSlider(c, i.local, size, aa, st.speed, accent, text("SPEED"));
    else if (copy == 9)
        paintSlider(c, i.local, size, aa, st.glow, accent, text("GLOW"));
    else if (copy == 10)
        c.paint(Label((st.spin != 0 ? text("SPIN: ON") : text("SPIN: OFF")).sans(), 13).filled(i.local, aa), colours.white);
    else if (copy >= 23)
    {
        uint idx = copy - 23;
        Text pt = text("SHAPE PRESET ");
        pt.append(idx + 1);
        c.paint(Label(pt.sans(), 13).filled(i.local, aa), colours.white);
    }
    return c.withAlpha(c.a * w.fade);
}

const uint StatusGlyphs = 40;

system statusBar after panels each k < StatusGlyphs
{
    ItemVertex corner(uint n)
    {
        Glyph g = glyphs.get(statusText, 0, k);
        Rectangle footer = laidBoxes[3];
        float2 world2 = worlds[3].world().place.apply(float2(-g.run.x * 0.5, -g.run.y * 0.5));
        return view[0].glyph(item.corner(n), g, k, world2);
    }
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge statusLook(i) into frame;
    }
}

float4 statusLook(ItemInput i)
{
    Glyph g = glyphs.get(statusText, 0, copy);
    colour accent = colours.oklch(0.84, 0.16, float(state.swatch) / float(Swatches));
    return float4(accent.rgb, view[0].ink(g, i.local));
}
