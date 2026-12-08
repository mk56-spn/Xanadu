namespace Xanadu.Model.Docs;

/// <summary>"How to make 3D UI on the GPU": placing laid-out UI trees in 3D space with ui.spatial and ui.walk in ten steps.</summary>
internal static class GpuUi3D
{
    private const string Folder = "Assets/DocShaders/ui_3d/";

    public static DocPage Page { get; } = new DocPage("3D UI", "How to make 3D UI on the GPU")
        .Text(
            "Every ui.layout tree lives in its own 2D tree space, so the same rows can stand upright as kiosks, tilt " +
            "overhead like signs, or lie flat on the floor. ui.spatial bridges 2D UI and 3D space: UiPlane maps panels " +
            "into world coordinates and meshlets, Aim casts pointer rays, Pick resolves nearest hits across GPU threads, " +
            "and QuadPages culls visible panels into indirect mesh draws.\n\n" +
            "Click empty floor or sky to capture the mouse and walk with WASD, Shift to run, Space to jump, and Escape " +
            "to release—or right-drag to look around while keeping the pointer free to click controls directly. RESET " +
            "puts each step back.")
        .Walkthrough(
            new DocStep(
                "Quick start with sensible defaults. Import ui.kit and ui.kit3d, declare block Ui, block WalkRig and " +
                "block SpatialUi, build your controls and place a panel with stage.upright(), then call stage.run(rig, ui, view) " +
                "after build for walking, 3D ray picking, depth-buffered panels, sky, floor and crosshair—or call ui.layout(), " +
                "rig.walk(), rig.pick(), stage.draw() and stage.compose() separately to replace any step with your own system. The steps below unpack every layer.",
                Folder + "0_quick_start"),
            new DocStep(
                "A panel in space. UiPlane.upright turns 2D panel points into 3D world positions with toWorld(). One " +
                "meshlet places four corners through an Eye using m.seen(), writes a [Depth] image and world points, " +
                "and compose blends the panel cleanly over a perspective floor grid. Scrub orbit in VALUES.",
                Folder + "1_a_panel_in_space"),
            new DocStep(
                "Walking around. Import ui.walk and keep a resource Walker plus an outbox PointerHold. w.start() sets " +
                "your starting eye and w.step() integrates WASD, sprint, jumping, mouse-look and right-drag every frame, " +
                "while a 2D HUD strip on frame shows the controls.",
                Folder + "2_walking_around"),
            new DocStep(
                "A layout tree on the plane. Lay out a nested 3-level LayoutRows tree with tree.run(), then turn every row " +
                "into a 3D quad with plane.rowQuad() at a depth offset per nesting level. Testing wallDepth keeps front " +
                "controls cleanly ahead of containers—walk sideways or raise rise in VALUES to see the parallax.",
                Folder + "3_a_tree_on_the_plane"),
            new DocStep(
                "Aiming a 3D ray. Aim.fromScreen(view, eye) builds a world ray from the pointer (or screen centre when mouse " +
                "is captured), and rowHitDistance() intersects it against each row's 3D plane and laid box. Point over " +
                "controls to light them up and watch the crosshair turn gold.",
                Folder + "4_aiming_a_ray"),
            new DocStep(
                "Pressing and dragging in 3D. Grab holds the active control row and passes lockLook to Walker.step() so " +
                "dragging a slider in captured mode moves the aim dot instead of turning your head. sliderFraction() maps " +
                "the 3D ray crossing into 0..1 to tune Hue and Glow, click presses, or flip toggles.",
                Folder + "5_pressing_in_3d"),
            new DocStep(
                "Tilted and flat panels. One Ui block holds three independent panels placed into 3D space with " +
                "stage.upright(), stage.tilted() (negative tip tilts the desk toward you), and stage.flat() on the floor. " +
                "Aim and interact across all three.",
                Folder + "6_tilted_and_flat_panels"),
            new DocStep(
                "Atomic picking across a room. With 12 panels around you, each thread tests one panel's bounding slab with " +
                "hitsSlab() and gathers hits into block Gathered<uint> hitPanels. Only intersected panels run two parallel " +
                "passes on block Pick: pick.test() records the nearest distance with InterlockedMin, then pick.claim() picks the winning row.",
                Folder + "7_atomic_picking"),
            new DocStep(
                "Frustum culling and QuadPages. Declare block QuadPages wallPages[Looks, Nodes, MostPages] to hold each " +
                "material's rows and visible 32-quad pages. Every frame, placePanels tests plane.visibleTo() and packs visible " +
                "rows via wallPages.emit(). Indirect mesh draws launch only surviving pages—turn around and watch PAGES drop.",
                Folder + "8_culling_and_pages"),
            new DocStep(
                "Layered 3D materials. Group rows by material in block QuadPages so each blend gets its own indirect mesh draw " +
                "against wallDepth: opaque backing boxes first (out wallDepth), then frosted mix buttons, glowing " +
                "premultiplied meters, and additive captions (in wallDepth) over distance-hazed sky.",
                Folder + "9_layered_materials"),
            new DocStep(
                "A complete 3D GPU UI plaza in under 70 lines. Declare block Ui ui[256], block WalkRig rig and " +
                "block SpatialUi stage[24], build 24 panels in a loop, and call stage.run(rig, ui, view) after build. " +
                "Use the tilted master desk in front of you—RISE, BREATHE, TINT and SPIN—to drive all 24 panels live.",
                Folder + "10_spatial_arcade"))
        .Text(
            "Every piece here scales straight up: Misc/ui_wall runs this exact architecture—ui.layout, ui.spatial, " +
            "ui.walk, QuadPages, Pick and compute boxShade—across up to a million UI rows at once on the GPU.");
}
