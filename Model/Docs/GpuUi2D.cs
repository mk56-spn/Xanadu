namespace Xanadu.Model.Docs;

/// <summary>"How to make 2D UI on the GPU": from a single Rect on a Screen to a live laid-out, scrollable GPU UI studio in ten steps.</summary>
internal static class GpuUi2D
{
    private const string Folder = "Assets/DocShaders/ui_2d/";

    public static DocPage Page { get; } = new DocPage("2D UI", "How to make 2D UI on the GPU")
        .Text(
            "You can build an entire 2D interface right inside a shader using the ui module—no C# layout pass, no widget " +
            "toolkit, just buffers and draws. ui.screen maps a design space onto your item, ui.input reads the mouse and " +
            "keyboard, ui.glyphs shapes real fonts on the host, and ui.layout lays out trees of stacks, grids, scroll " +
            "viewports and anchored badges on the GPU.\n\n" +
            "Each step opens in the editor below. Click, drag, scroll and press Space or R inside the preview to try each " +
            "control live. RESET puts the step back, and nothing is saved.")
        .Walkthrough(
            new DocStep(
                "A screen and a box. [Screen(960, 540)] inbox Screen view gives your shader a fixed 16:9 coordinate space " +
                "scaled to whatever size the item is drawn at. s.quad() places a Rect's corners and s.box() gives smooth " +
                "rounded coverage. Change radius in VALUES or edit Card's coordinates.",
                Folder + "1_a_screen"),
            new DocStep(
                "Hovering and clicking. Screen tracks the pointer in your design units: s.over() tests hover, s.held checks " +
                "the button, and s.clicked() fires on a completed click inside the rect. A resource keeps the click count " +
                "and flash across frames, updated by a once system before panels draws.",
                Folder + "2_hover_and_click"),
            new DocStep(
                "Words on buttons. [Words(\"CLICK ME\", \"RESET\", 22, bold)] inbox Glyph labels asks the host to shape " +
                "strings with HarfBuzz kerning and distance fields. A second draw after panels places each glyph with " +
                "glyphs.get() and s.glyph(), then shades crisp letters with s.ink().",
                Folder + "3_words"),
            new DocStep(
                "Live GPU text and keys. An outbox uint array holds character codes written on the GPU with glyphs.write() " +
                "and Text.append(); [Typeset(readout, 32, bold)] hands the shaped glyphs back a frame or two later. " +
                "Click the preview and press Space to click or R to reset.",
                Folder + "4_live_words"),
            new DocStep(
                "Sliders, dragging and toggles. s.grabbed(track) latches which slider was pressed so fast mouse drags stay " +
                "locked even if the pointer leaves the track. track.fraction(s.at).x turns the pointer position into 0..1 " +
                "along the bar. Drag Hue, Chroma and Roundness or flip Pulse.",
                Folder + "5_sliders_and_drag"),
            new DocStep(
                "A GPU layout tree. Import ui.layout and declare the rows as one block: block LayoutRows tree[Nodes, Levels]. " +
                "setup fills each row's size, Container and parent, then tree.shape() works out the levels; prep calls " +
                "tree.prep(r), and layOut calls tree.layOut() on one 512-thread workgroup. Watch the " +
                "middle row breathe and push the bottom card down automatically.",
                Folder + "6_a_layout_tree"),
            new DocStep(
                "Rows, grids and flex. Nest horizontal and vertical stacks alongside Container.grid(3, ...), stretch " +
                "children across with AlignStretch, and hand out spare room with Flex.grows(). Change flexGrow in VALUES " +
                "or swap the grid's columns from 3 to 2.",
                Folder + "7_rows_grids_and_flex"),
            new DocStep(
                "Hit-testing a laid-out tree. Mark interactive rows with tree.takesInput[r] = 1, then walk back-to-front with " +
                "tree.holds(r, s.at) to find the topmost control under the pointer—through transforms and clips. " +
                "tree.along() turns the pointer into the Roundness slider's value; click COMPACT to watch the tree reflow.",
                Folder + "8_tree_hit_testing"),
            new DocStep(
                "Scrolling and clipping. Set tree.clips[vp] = 1 and tree.scrolls[vp] = { 1, scrollY } on a fixed viewport holding " +
                "one auto-height column: layout slides child 0 vertically and stores the cut in tree.worlds[r].world().cut. " +
                "Roll the mouse wheel over the list or drag the bar; clipped-out rows ignore hits automatically.",
                Folder + "9_scroll_and_clip"),
            new DocStep(
                "A living 2D GPU studio. Everything comes together: an anchored GPU badge outside the stack (ignoresLayout " +
                "and Anchor), damped hover scales in tweenPoses, spinning selection turns, the 3x2 grid, the scrollable " +
                "preset list, and a live [Typeset] footer bar.",
                Folder + "10_living_2d_ui"))
        .Text(
            "That is the whole 2D GPU UI stack: Screen and Rect for hand-placed HUDs, or a LayoutRows block when you " +
            "want containers, grids, flex and scrolling. See Games/cards for a full game built on " +
            "ui, or switch to the 3D UI page next to put these same trees into 3D space.");
}
