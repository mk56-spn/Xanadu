// ui.kit3d: sensible default 3D GPU UI systems built on ui.kit, ui.spatial and ui.walk.
// Declare `block Ui ui[16];`, `block WalkRig rig;` and `block SpatialUi stage[1];`, describe your UI in
// `system build once`, place each panel with `stage.upright(...)` / `stage.tilted(...)` / `stage.flat(...)`,
// then call `stage.run(rig, ui, view) after build;` (or call `ui.layout()`, `rig.walk()`, `rig.pick(...)`,
// `stage.draw(...)`, `stage.compose(...)` individually to swap any stage for your own XSlang system).
module kit3d;
import xanadu.math;
import xanadu.stage;
import xanadu.store;
import xanadu.colour;
import xanadu.colours;
import xanadu.shape;
import xanadu.prims;
import xanadu.pattern;
import xanadu.blend;
import xanadu.paint;
import xanadu.space;
import xanadu.march;
import xanadu.mesh;
__exported import ui.rect;
__exported import ui.input;
__exported import ui.screen;
__exported import ui.layout;
__exported import ui.spatial;
__exported import ui.walk;
__exported import ui.kit;

public static const uint PlaceUpright = 0;
public static const uint PlaceTilted = 1;
public static const uint PlaceFlat = 2;

/// Stored placement recipe for one 3D UI panel; turned into a live `UiPlane` after layout runs.
public struct PanelPlacement
{
    public uint kind;
    public uint root;
    public float scale;
    public float tip;
    public float rise;
    public float3 at;
    public float3 facing;
};

/// Dual-target output for panel root backing cards (colour + world position).
public struct StageRootOut
{
    public float4 col;
    public float4 world;
};

/// First-person walking camera, mouse capture, 3D ray aim, grab state and atomic picker in one block.
[Block]
public struct WalkRig
{
    public Stored<Walker> walker;
    public Stored<Grab> grab;
    public Stored<Aim> aim;
    [Reported] public Stored<PointerHold> hold;
    public Pick pick;

    /// Sets the starting eye position and orientation once, on the first frame.
    public void spawn(float3 origin, float startYaw = 0.0, float startPitch = 0.0)
    {
        Walker w = walker;
        w.start(origin, startYaw, startPitch);
        walker = w;
    }

    /// The first-person eye for a viewport `box` pixels big.
    public Eye eye(float2 box, float fov = 1.0) => walker.eye(box, fov);

    /// World ray through pixel `at` in a viewport `box` pixels big.
    public Ray ray(float2 at, float2 box, float fov = 1.0) => walker.eye(box, fov).ray(at, box);

    /// Currently hovered row in the active UI tree, or `NoRow`.
    public uint hovered() => pick.row();
};

/// 3D UI stage owning panel placements and the offscreen colour, world, depth and composed images.
/// Every image (`stage.colour`, `stage.world`, `stage.depth`, `stage.shown`) is open for custom systems.
[Block(panels)]
public struct SpatialUi
{
    public uint panels;
    [Size(panels)] public List<PanelPlacement> placements;
    public Stored<uint> panelCount;
    public Image<float4> colour;
    [Precise] public Image<float4> world;
    [Depth] public Image<float> depth;
    public Image<float4> shown;

    /// Places panel `p` (whose UI root is `rootRow`) standing upright with its foot at `foot`, facing `facing`.
    public void upright(uint p, uint rootRow, float3 foot, float3 facing, float scale = 1.0, float rise = 10.0)
    {
        if (p >= panels)
            return;
        PanelPlacement pl;
        pl.kind = PlaceUpright;
        pl.root = rootRow;
        pl.scale = scale;
        pl.tip = 0.0;
        pl.rise = rise;
        pl.at = foot;
        pl.facing = normalize(facing);
        placements[p] = pl;
        if (p + 1 > panelCount)
            panelCount = p + 1;
    }

    /// Places panel `p` centred at `centre`, facing `facing`, tilted by `tip` radians.
    public void tilted(uint p, uint rootRow, float3 centre, float3 facing, float tip, float scale = 1.0, float rise = 10.0)
    {
        if (p >= panels)
            return;
        PanelPlacement pl;
        pl.kind = PlaceTilted;
        pl.root = rootRow;
        pl.scale = scale;
        pl.tip = tip;
        pl.rise = rise;
        pl.at = centre;
        pl.facing = normalize(facing);
        placements[p] = pl;
        if (p + 1 > panelCount)
            panelCount = p + 1;
    }

    /// Places panel `p` lying flat facing up, centred at `centre`, reading along `down`.
    public void flat(uint p, uint rootRow, float3 centre, float3 down, float scale = 1.0, float rise = 10.0)
    {
        if (p >= panels)
            return;
        PanelPlacement pl;
        pl.kind = PlaceFlat;
        pl.root = rootRow;
        pl.scale = scale;
        pl.tip = 0.0;
        pl.rise = rise;
        pl.at = centre;
        pl.facing = normalize(down);
        placements[p] = pl;
        if (p + 1 > panelCount)
            panelCount = p + 1;
    }

    /// Live `UiPlane` for panel `p` using the freshly laid-out size and top-left of its root row.
    public UiPlane plane(uint p, Ui ui)
    {
        PanelPlacement pl = placements[p];
        float2 sz = ui.tree.laidBoxes[pl.root].size();
        float2 tl = ui.tree.topLeft(pl.root);
        if (pl.kind == PlaceTilted)
            return UiPlane.tilted(pl.at, pl.facing, pl.tip, sz, pl.scale, tl);
        if (pl.kind == PlaceFlat)
            return UiPlane.flat(pl.at, pl.facing, sz, pl.scale, tl);
        return UiPlane.upright(pl.at, pl.facing, sz, pl.scale, tl);
    }

    /// Walks up `ui.tree.parents` to find which placed panel owns row `r`, and its nesting depth (0 = root).
    public bool locate(Ui ui, uint r, out uint panelIndex, out uint nesting)
    {
        uint cur = r;
        nesting = 0;
        for (uint step = 0; step < UiDefaultLevels + 1; step++)
        {
            uint parent = ui.tree.parents[cur];
            if (parent == NoParent)
                break;
            cur = parent;
            nesting += 1;
        }
        uint count = min(panelCount, panels);
        for (uint p = 0; p < count; p++)
        {
            if (placements[p].root == cur)
            {
                panelIndex = p;
                return true;
            }
        }
        panelIndex = 0;
        return false;
    }

    /// Places a 3D meshlet quad onto control `id` for a custom fragment shader (`each meshlet m (4 corners, 2 triangles) in stage.depth`).
    public MeshPart quad(MeshPart m, WalkRig rig, Ui ui, uint id, float2 boxSize) =>
        rowQuad(m, rig, ui, ui.rowOf(id), boxSize);

    /// Places a 3D meshlet quad onto raw row `r` for a custom fragment shader.
    public MeshPart rowQuad(MeshPart m, WalkRig rig, Ui ui, uint r, float2 boxSize)
    {
        uint p, depth;
        if (r == NoUiRow || !locate(ui, r, p, depth))
            return m;
        float offset = float(depth) * max(placements[p].rise, 0.5);
        return plane(p, ui).rowQuad(m, ui.tree, r, offset, rig.walker[0].eye(boxSize, 1.0));
    }
};

colour defaultSky(float3 way) => colour(0.14, 0.17, 0.23).tinted(colour(0.03, 0.04, 0.08), saturate(-way.y * 2.2));

colour defaultFloor(float3 p, float far, float focal)
{
    float pixel = far / focal;
    colour c = colour(0.05, 0.055, 0.075);
    c.paint(Grid(pixel * 1.5, 160).filled(p.xz, pixel) * saturate(1 - pixel * 6 / 160),
        colour(0.22, 0.28, 0.42), blend.add);
    return c;
}

// ---- Default library passes and schedules for `WalkRig` and `SpatialUi` -----------------------------------------------

public namespace kit3d
{
    /// Steps first-person walking and mouse-look, locking camera look while dragging a 3D slider.
    [Pass(1, over: 1)]
    public void walk(uint i, WalkRig rig)
    {
        Walker w = rig.walker[0];
        w.start(float3(0, -165, 0), 0.0, 0.03);
        w.step(550, 165, 2400, 1400, 3.5, rig.grab[0].holdingKind(UiSlider));
        rig.walker[0] = w;
    }

    /// Casts a 3D ray from the pointer (or captured crosshair), picks the nearest interactive row, and updates controls.
    [Pass(1, over: 1)]
    public void pick(uint i, WalkRig rig, Stored<Screen> viewBuf, SpatialUi stg, Ui ui)
    {
        Screen view = viewBuf[0];
        Grab g = rig.grab[0];
        float2 pixel = g.aimPixel(view, g.kind == UiSlider);
        Aim a = Aim.fromScreen(view, rig.walker[0].eye(view.size, 1.0), pixel);
        rig.aim[0] = a;

        UiState s = ui.st[0];
        s.clickedId = NoUiRow;

        float best = noHit();
        uint winner = NoRow;
        uint total = min(s.count, ui.n);
        for (uint r = 0; r < total; r++)
        {
            if (ui.tree.takesInput[r] == 0)
                continue;
            uint p, depth;
            if (!stg.locate(ui, r, p, depth))
                continue;
            UiPlane pl = stg.plane(p, ui);
            float d = rowHitDistance(ui.tree, r, pl, float(depth) * max(stg.placements[p].rise, 0.5), a.ray);
            if (d < best)
            {
                best = d;
                winner = r;
            }
        }
        rig.pick.picked[0] = asuint(best);
        rig.pick.picked[1] = winner;
        s.hovered = winner == NoRow ? NoUiRow : winner;

        if (g.active == 0 && Aim.pressed(view))
        {
            if (winner != NoRow)
            {
                UiWidget it = widgetOf(ui, winner);
                g.begin(winner, it.kind, a.pixel);
                if (it.control < ui.n)
                {
                    if (it.kind == UiButton || it.kind == UiSwatch)
                    {
                        ui.seeded[it.control] = 1;
                        ui.values[it.control] += 1.0;
                        s.clickedId = it.control;
                    }
                    else if (it.kind == UiToggle)
                    {
                        ui.seeded[it.control] = 1;
                        ui.values[it.control] = ui.values[it.control] > 0.5 ? 0.0 : 1.0;
                        s.clickedId = it.control;
                    }
                }
            }
            else if (!cursor.captured)
            {
                PointerHold h = rig.hold[0];
                h.take();
                rig.hold[0] = h;
            }
        }

        g.releaseIfUp();
        rig.grab[0] = g;
        s.dragging = g.active != 0 ? g.row : NoUiRow;
        s.pressed = s.dragging;
        syncInteractionTags(ui, s.hovered, s.dragging);

        if (g.holdingKind(UiSlider) && g.row < total)
        {
            uint p, depth;
            if (stg.locate(ui, g.row, p, depth))
            {
                float frac = 0;
                UiPlane pl = stg.plane(p, ui);
                if (sliderFraction(ui.tree, g.row, pl, float(depth) * max(stg.placements[p].rise, 0.5), a.ray, frac))
                {
                    uint id = widgetOf(ui, g.row).control;
                    if (id < ui.n)
                    {
                        ui.seeded[id] = 1;
                        ui.values[id] = frac;
                    }
                }
            }
        }

        ui.st[0] = s;
    }

    public uint2 rootCounts(SpatialUi stg, WalkRig rig, Ui ui) =>
        copy < min(stg.panelCount[0], stg.panels) ? uint2(4, 2) : uint2(0, 0);

    [MeshDraw(4, 2, shade: drawRootsLook, copies: stg.panels, counts: rootCounts)]
    public MeshPart drawRoots(MeshPart m, SpatialUi stg, WalkRig rig, Ui ui)
    {
        uint p = min(copy, stg.panels - 1);
        uint root = stg.placements[p].root;
        return stg.plane(p, ui).rowQuad(m, ui.tree, root, 0.0, rig.walker[0].eye(boxSize, 1.0));
    }

    public StageRootOut drawRootsLook(ItemInput i, SpatialUi stg, WalkRig rig, Ui ui)
    {
        uint p = min(copy, stg.panels - 1);
        uint root = stg.placements[p].root;
        float aa = quadAa(i.local);
        Measured card = Box(ui.tree.laidBoxes[root].size(), widgetOf(ui, root).radius).measured(i.local);
        colour c = colour(0.12, 0.14, 0.19);
        c.paint(Stripes(18).moved(float2(time * 8, 0)).filled(i.local, aa), colour(0.15, 0.18, 0.25));
        c.paint(card.outlined(2, aa), colour(0.32, 0.42, 0.62));
        StageRootOut o;
        o.col = c.withAlpha(card.filled(aa));
        o.world = float4(i.world, 1);
        return o;
    }

    public uint2 controlCounts(SpatialUi stg, WalkRig rig, Ui ui)
    {
        if (copy >= min(ui.st[0].count, ui.n))
            return uint2(0, 0);
        UiWidget w = widgetOf(ui, copy);
        if (ui.tree.parents[copy] == NoParent || w.kind == UiNone || (w.flags & UiFlagCustomDraw) != 0)
            return uint2(0, 0);
        return uint2(4, 2);
    }

    [MeshDraw(4, 2, shade: drawControlsLook, copies: ui.n, counts: controlCounts, blend: mix)]
    public MeshPart drawControls(MeshPart m, SpatialUi stg, WalkRig rig, Ui ui)
    {
        uint r = min(copy, ui.n - 1);
        uint p, depth;
        if (!stg.locate(ui, r, p, depth))
            return m;
        float offset = float(depth) * max(stg.placements[p].rise, 0.5);
        return stg.plane(p, ui).rowQuad(m, ui.tree, r, offset, rig.walker[0].eye(boxSize, 1.0));
    }

    public float4 drawControlsLook(ItemInput i, SpatialUi stg, WalkRig rig, Ui ui)
    {
        uint r = min(copy, ui.n - 1);
        float2 size = ui.tree.laidBoxes[r].size();
        float aa = quadAa(i.local);
        bool hov = r == rig.pick.row();
        bool held = rig.grab[0].holding(r);
        colour c = colours.transparent;
        paintWidget(c, ui, r, i.local, size, aa, hov, held);
        return c;
    }

    /// Default 3D panel draw: roots with hardware depth, then layered controls blended on top into `stage.colour`.
    [Schedule]
    public void draw(SpatialUi stg, WalkRig rig, Ui ui)
    {
        drawRoots(stg.colour, stg.world, depth: stg.depth, stg, rig, ui);
        drawControls(stg.colour, depth: stg.depth, stg, rig, ui);
    }

    /// Default 3D world compositor: perspective grid floor, sky, panel blend, and aim crosshair into `outShown`.
    [Pixels]
    public void composePixels(ItemInput i, Canvas canvas, SpatialUi stg, WalkRig rig, Stored<Screen> viewBuf,
        Image<float4> wallColour, Image<float4> wallWorld, Image<float4> outShown)
    {
        Eye eye = rig.walker[0].eye(canvas.size, 1.0);
        Ray ray = eye.ray(float2(group.pixel), canvas.size);
        float4 seen = wallWorld[group.pixel];
        float4 wall = wallColour[group.pixel];
        float far = ray.ground(0);

        colour c = far > 0 ? defaultFloor(ray.at(far), far, eye.focal) : defaultSky(ray.direction);
        if (seen.w > 0.5)
            c = c.tinted(colour(wall.rgb), saturate(wall.a));

        float2 fromAim = rig.aim[0].cursorOffset(float2(group.pixel), canvas.size, viewBuf[0].size);
        c.paint(Circle(6).filled(fromAim), colours.black);
        c.paint(Circle(4).filled(fromAim), rig.grab[0].active != 0 || rig.pick.row() != NoRow ? colour(1.0, 0.86, 0.35) : colours.white);
        outShown[group.pixel] = c;
    }

    [CoversBox]
    [Draw(shade: presentStageLook)]
    public ItemVertex presentStage(ItemVertex v, Image<float4> picture) => v;

    public float4 presentStageLook(ItemInput i, Image<float4> picture) => picture[group.pixel];

    /// Composes sky, floor, 3D panels and crosshair, and presents onto `frame`.
    [Schedule]
    public void compose(SpatialUi stg, WalkRig rig, Stored<Screen> view)
    {
        composePixels(stg, rig, view, stg.colour, stg.world, stg.shown);
        presentStage(frame, stg.shown);
    }

    /// Full 3D UI default pipeline in one call: entity flush, layout, walk, 3D ray picking, 3D draw, and world compose.
    [Schedule]
    public void run(SpatialUi stg, WalkRig rig, Ui ui, Stored<Screen> view)
    {
        kit.layout(ui);
        walk(rig);
        pick(rig, view, stg, ui);
        kit.syncWorld(ui);
        drawRoots(stg.colour, stg.world, depth: stg.depth, stg, rig, ui);
        drawControls(stg.colour, depth: stg.depth, stg, rig, ui);
        composePixels(stg, rig, view, stg.colour, stg.world, stg.shown);
        presentStage(frame, stg.shown);
    }
}
