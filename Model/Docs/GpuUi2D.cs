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
                "Quick start with sensible defaults. Import ui.kit and declare block Ui ui[24] alongside a Screen. Describe " +
                "panels, rows, columns, grids, buttons, toggles, sliders and swatches inside build, then call ui.run(view) " +
                "after build to run default layout, pointer interaction and widget painting—or call ui.layout(), ui.interact(view) " +
                "and ui.draw(view) individually when you want to override or extend one stage. The remaining steps unpack how it works under the hood.",
                Folder + "0_quick_start"),
            new DocStep(
                "A screen and a box. [Screen(960, 540)] inbox Screen view gives your shader a fixed 16:9 coordinate space " +
                "scaled to whatever size the item is drawn at. view.quad() places a Rect's corners and view.box() gives smooth " +
                "rounded coverage. Change radius in VALUES or edit Card's coordinates.",
                Folder + "1_a_screen"),
            new DocStep(
                "Hovering and clicking. Screen tracks the pointer in your design units: view.over() tests hover, view.held checks " +
                "the button, and view.clicked() fires on a completed click inside the rect. A resource keeps the click count " +
                "and flash across frames, updated by a once system before panels draws.",
                Folder + "2_hover_and_click"),
            new DocStep(
                "Words on buttons. [Words(\"CLICK ME\", \"RESET\", 22, bold)] inbox Glyph labels asks the host to shape " +
                "strings with HarfBuzz kerning and distance fields. A second draw after panels places each glyph with " +
                "glyphs.get() and view.glyph(), then shades crisp letters with view.ink().",
                Folder + "3_words"),
            new DocStep(
                "Live GPU text and keys. An outbox uint array holds character codes written on the GPU with glyphs.writer() " +
                "and .appended(); [Typeset(readout, 32, bold)] hands the shaped glyphs back a frame or two later. " +
                "Click the preview and press Space to click or R to reset.",
                Folder + "4_live_words"),
            new DocStep(
                "Sliders, dragging and toggles. view.grabbed(track) latches which slider was pressed so fast mouse drags stay " +
                "locked even if the pointer leaves the track. track.fraction(view.at).x turns the pointer position into 0..1 " +
                "along the bar. Drag Hue, Chroma and Roundness or flip Pulse.",
                Folder + "5_sliders_and_drag"),
            new DocStep(
                "A GPU layout tree. Import ui.layout and declare the rows as one block: block LayoutRows tree[Nodes, Levels]. " +
                "setup sets each row's size with tree.size(), Container and parent, then calls tree.shape(); one line, " +
                "tree.run() after setup, packs inputs and lays out every row on the GPU. Watch the middle row breathe and " +
                "push the bottom card down automatically.",
                Folder + "6_a_layout_tree"),
            new DocStep(
                "Rows, grids and flex. Nest horizontal and vertical stacks alongside Container.grid(3, ...), stretch " +
                "children across with AlignStretch, and hand out spare room with tree.flex(). Change flexGrow in VALUES " +
                "or swap the grid's columns from 3 to 2.",
                Folder + "7_rows_grids_and_flex"),
            new DocStep(
                "Hit-testing a laid-out tree. Mark interactive rows with tree.takesInput[r] = 1, then call " +
                "tree.pick(view.at) to find the topmost control under the pointer—through transforms and clips. " +
                "tree.along() turns the pointer into the Roundness slider's value; click COMPACT to watch the tree reflow.",
                Folder + "8_tree_hit_testing"),
            new DocStep(
                "Scrolling and clipping. Set tree.clips[vp] = 1 and tree.scrolls[vp] = Scroll.vertical(scrollY) on a fixed " +
                "viewport holding one auto-height column: layout slides child 0 vertically and tree.keeps(r, i.local) clips " +
                "descendants during drawing. Roll the mouse wheel over the list or drag the bar (tree.fraction().y); " +
                "clipped-out rows ignore hits automatically.",
                Folder + "9_scroll_and_clip"),
            new DocStep(
                "A living 2D GPU studio. Combines ui.kit panels, rows, columns, a 3x2 swatch grid, preset buttons, " +
                "sliders, toggles, and a custom GPU preview shader rendered straight into a ui.slot() using the live control values.",
                Folder + "10_living_2d_ui"))
        .Text(
            "That is the whole 2D GPU UI stack: Screen and Rect for hand-placed HUDs, or a LayoutRows block when you " +
            "want containers, grids, flex and scrolling. See Games/cards for a full game built on " +
            "ui, or switch to the 3D UI page next to put these same trees into 3D space.");
}
