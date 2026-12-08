// ui.kit: sensible default GPU UI widgets and systems backed by real `xanadu.world` ECS entities.
// Every panel, row, button, toggle, slider, swatch and slot spawns a real `Entity` in `xanadu.world` carrying
// `UiWidget` + `UiLaid` components and `UiRoot` / `UiInteractive` / `UiHovered` / `UiPressed` / `UiSelected` tags,
// so any user ECS system or query can inspect or extend UI widgets directly.
//
// Declare `block Ui ui[24];` and `[Screen(960, 540)] inbox Screen view;`, describe your UI in `system build once`,
// then call `ui.run(view) after build;` (or call `ui.layout()`, `ui.interact(view)`, `ui.draw(view)` individually).
module kit;
import xanadu.math;
import xanadu.stage;
import xanadu.store;
import xanadu.world;
import xanadu.colour;
import xanadu.colours;
import xanadu.shape;
import xanadu.prims;
import xanadu.paint;
import xanadu.text;
__exported import ui.rect;
__exported import ui.input;
__exported import ui.screen;
__exported import ui.layout;

public static const uint NoUiRow = 0xFFFFFFFF;
public static const uint UiDefaultLevels = 6;
static const uint WorldCapacity = 65536;

// Widget kinds stored in `UiWidget.kind`.
public static const uint UiNone = 0;
public static const uint UiPanel = 1;
public static const uint UiLabel = 2;
public static const uint UiButton = 3;
public static const uint UiToggle = 4;
public static const uint UiSlider = 5;
public static const uint UiSwatch = 6;
public static const uint UiSlot = 7;

// Per-widget flags in `UiWidget.flags`.
public static const uint UiFlagSelected = 1;
public static const uint UiFlagOutlined = 2;
public static const uint UiFlagCustomFill = 4;
public static const uint UiFlagCustomDraw = 8;

// ---- Real `xanadu.world` ECS components and tags for every UI entity -------------------------------------------------

/// Widget identity and visual properties carried by every UI entity in `xanadu.world`.
[Component]
public struct UiWidget : IComponent
{
    public uint kind;
    public uint control;
    public uint row;
    public uint flags;
    public float radius;
    public float fontSize;
    public float4 fill;

    public static uint id() => 0x55490001u;
};

/// Laid-out geometry carried by every UI entity in `xanadu.world`, refreshed after layout runs.
[Component]
public struct UiLaid : IComponent
{
    public float2 size;
    public float2 origin;
    public float fade;
    public uint row;

    public static uint id() => 0x55490002u;
};

/// Tag on root UI panel entities.
[Tag] public struct UiRoot : ITag { public static uint id() => 0x55490101u; };
/// Tag on interactive UI control entities (buttons, toggles, sliders, swatches).
[Tag] public struct UiInteractive : ITag { public static uint id() => 0x55490102u; };
/// Tag on the UI entity currently under the 2D pointer or 3D ray.
[Tag] public struct UiHovered : ITag { public static uint id() => 0x55490103u; };
/// Tag on the UI entity currently pressed or dragged.
[Tag] public struct UiPressed : ITag { public static uint id() => 0x55490104u; };
/// Tag on selected UI entities (such as the active swatch).
[Tag] public struct UiSelected : ITag { public static uint id() => 0x55490105u; };

/// Persistent interaction and theme state inside `block Ui`.
public struct UiState
{
    public uint count;
    public uint prevCount;
    public uint hovered;
    public uint dragging;
    public uint pressed;
    public uint clickedId;
    public uint started;
    public uint borders;
    public float4 accent;
    public float4 backdrop;
};

/// A GPU UI tree backed by real `xanadu.world` entities, with default layout, pointer interaction, and widget painting.
/// Every underlying entity (`ui.entities[r]`, `ui.entity(r)`) and column (`ui.tree`, `ui.values`) is open to custom systems.
[UsesWorld]
[Block(n)]
public struct Ui
{
    public uint n;
    public LayoutRows(n, UiDefaultLevels) tree;
    [Size(n)] public List<Entity> entities;
    [Size(n)] public List<Text> captions;
    [Size(n)] public List<float> values;
    [Size(n)] public List<uint> seeded;
    [Size(n)] public List<float> hoverScale;
    [Size(n)] public List<uint> controlRow;
    public Stored<UiState> st;

    /// The live `xanadu.world` entity backing row `row`, or `Entity.none()`.
    public Entity entity(uint row) => row < n ? entities[row] : Entity.none();

    /// Clears rows for a fresh frame, keeping live `xanadu.world` entities and persistent control values.
    public void begin(colour accent) => begin(accent, colour(0.08, 0.09, 0.12), true);

    /// Clears rows for a fresh frame with custom accent, backdrop and global border visibility.
    public void begin(colour accent, colour backdrop, bool borders = true)
    {
        UiState s = st;
        if (s.started == 0)
        {
            s.started = 1;
            s.hovered = NoUiRow;
            s.dragging = NoUiRow;
            s.pressed = NoUiRow;
            s.clickedId = NoUiRow;
            s.prevCount = 0;
            for (uint r = 0; r < n; r++)
            {
                hoverScale[r] = 1.0;
                entities[r] = Entity.none();
            }
        }
        else
        {
            s.prevCount = s.count;
        }
        s.count = 0;
        s.accent = accent;
        s.backdrop = backdrop;
        s.borders = borders ? 1u : 0u;
        st = s;

        for (uint r = 0; r < n; r++)
        {
            tree.clear(r);
            captions[r] = Text();
            controlRow[r] = NoUiRow;
        }
    }

    /// Finishes the frame's tree: despawns removed UI entities, applies damped hover scales and computes layout levels.
    public void end()
    {
        UiState s = st;
        uint total = min(s.count, n);
        uint prev = min(s.prevCount, n);
        var w = WorldReach.get();
        for (uint r = total; r < prev; r++)
        {
            Entity dead = entities[r];
            if (w.alive(dead))
                w.despawn(dead);
            entities[r] = Entity.none();
        }
        for (uint r = 0; r < total; r++)
            tree.tweenPoses[r] = TweenPose.scaled(hoverScale[r]);
        tree.shape();
    }

    /// Resets every control back to its declared default value on the next frame.
    public void reset()
    {
        for (uint k = 0; k < n; k++)
        {
            seeded[k] = 0;
            values[k] = 0;
        }
    }

    /// Reads control `id`'s persistent value (pure read-only, safe in fragment/pixel shaders), falling back until seeded.
    public float value(uint id, float fallback = 0.0) => id < n && seeded[id] != 0 ? values[id] : fallback;

    /// Seeds control `id` once with `fallback`, returning its current persistent value.
    float seed(uint id, float fallback)
    {
        if (id >= n)
            return fallback;
        if (seeded[id] == 0)
        {
            seeded[id] = 1;
            values[id] = fallback;
        }
        return values[id];
    }

    /// Persistent boolean state for toggle `id`, seeded once with `fallback`.
    public bool toggled(uint id, bool fallback = false) => value(id, fallback ? 1.0 : 0.0) > 0.5;

    /// Total click count recorded for button `id`.
    public uint clicks(uint id) => id < n ? uint(round(max(values[id], 0.0))) : 0u;

    /// Whether button or swatch `id` was clicked on the previous interaction step.
    public bool clicked(uint id) => st.clickedId == id;

    /// Sets persistent value for control `id` directly.
    public void setValue(uint id, float v)
    {
        if (id < n)
        {
            seeded[id] = 1;
            values[id] = v;
        }
    }

    /// Laid-out size of row `r` (available from the frame's layout onward).
    public float2 size(uint r) => tree.laidBoxes[r].size();

    /// Laid-out corner `uv` (0..1) of row `r` in tree space.
    public float2 corner(uint r, float2 uv) => tree.corner(r, uv);

    /// Row index of the most recently added widget, or `NoUiRow` before any widget is added.
    public uint lastRow() => st.count > 0 ? st.count - 1 : NoUiRow;

    /// Row index for control `id`, or `NoUiRow` if not present this frame.
    public uint rowOf(uint id) => id < n ? controlRow[id] : NoUiRow;

    /// Laid-out size of control `id` (or `float2(0)` if not present).
    public float2 sizeOf(uint id) { uint r = rowOf(id); return r != NoUiRow ? tree.laidBoxes[r].size() : float2(0); }

    /// Whether control `id` is currently hovered by the 2D pointer or 3D ray.
    public bool hovered(uint id) { uint r = rowOf(id); return r != NoUiRow && st.hovered == r; }

    /// Whether control `id` is currently pressed or dragged.
    public bool pressed(uint id) { uint r = rowOf(id); return r != NoUiRow && st.pressed == r; }

    /// Places a 2D quad vertex `v` (`item.corner(k)`) onto control `id`'s laid-out rect for custom fragment drawing.
    public ItemVertex quad(Screen view, ItemVertex v, uint id) => rowQuad(view, v, rowOf(id));

    /// Places a 2D quad vertex `v` (`item.corner(k)`) onto raw row `r`'s laid-out rect (e.g., from `ui.slot()`).
    public ItemVertex rowQuad(Screen view, ItemVertex v, uint r)
    {
        if (r == NoUiRow || r >= st.count)
        {
            v.position = float2(-16);
            return v;
        }
        return view.placed(v, tree.corner(r, v.uv), tree.laidBoxes[r].size());
    }

    /// Allocates or updates the real `xanadu.world` entity for the next row under `parent` (`NoParent` for a root).
    uint alloc(uint parent, uint kind, uint id, float2 sz, float flexGrow, float radius, colour fill, bool customFill,
        Text caption, float fontSize, bool takesInput, uint extraFlags = 0)
    {
        UiState s = st;
        uint r = min(s.count, n - 1);
        if (s.count < n)
            s.count += 1;
        st = s;

        tree.parents[r] = parent;
        if (flexGrow > 0)
            tree.flex(r, sz, flexGrow);
        else
            tree.size(r, sz);
        tree.takesInput[r] = takesInput ? 1u : 0u;
        captions[r] = caption;
        if (id < n)
            controlRow[id] = r;

        var w = WorldReach.get();
        Entity e = entities[r];
        bool fresh = !w.alive(e);
        if (fresh)
        {
            e = w.spawn();
            entities[r] = e;
        }

        UiWidget widget;
        widget.kind = kind;
        widget.control = id;
        widget.row = r;
        widget.flags = extraFlags | (customFill ? UiFlagCustomFill : 0u);
        widget.radius = radius;
        widget.fontSize = fontSize;
        widget.fill = fill;
        w.set(e, widget);

        if (fresh)
        {
            UiLaid laid;
            laid.size = sz;
            laid.origin = float2(0);
            laid.fade = 1.0;
            laid.row = r;
            w.set(e, laid);
            if (parent == NoParent) w.tag<UiRoot>(e);
            if (takesInput) w.tag<UiInteractive>(e);
            if ((extraFlags & UiFlagSelected) != 0) w.tag<UiSelected>(e);
        }
        else
        {
            bool wantRoot = parent == NoParent;
            if (wantRoot != w.tagged<UiRoot>(e)) { if (wantRoot) w.tag<UiRoot>(e); else w.untag<UiRoot>(e); }
            if (takesInput != w.tagged<UiInteractive>(e)) { if (takesInput) w.tag<UiInteractive>(e); else w.untag<UiInteractive>(e); }
            bool wantSel = (extraFlags & UiFlagSelected) != 0;
            if (wantSel != w.tagged<UiSelected>(e)) { if (wantSel) w.tag<UiSelected>(e); else w.untag<UiSelected>(e); }
        }
        return r;
    }

    /// Root panel placed at `centre` of `sz`, stacking children vertically.
    public uint panel(float2 centre, float2 sz, float pad = 16, float gap = 12, float radius = 16)
    {
        uint r = alloc(NoParent, UiPanel, NoUiRow, sz, 0, radius, colour(0.13, 0.15, 0.20), true, Text(), 0, false, UiFlagOutlined);
        tree.positions[r] = centre;
        tree.containers[r] = Container.fixedStack(Vertical, AlignStart, AlignStretch, pad, gap);
        return r;
    }

    /// Fixed-height horizontal row container inside `parent`.
    public uint row(uint parent, float height = 46, float pad = 0, float gap = 10, bool visible = false)
    {
        uint r = alloc(parent, visible ? UiPanel : UiNone, NoUiRow, float2(200, height), 0, 10,
            colour(0.16, 0.19, 0.25), visible, Text(), 0, false);
        tree.containers[r] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, pad, gap);
        return r;
    }

    /// Flexible horizontal row container inside `parent` that grows to fill spare height.
    public uint flexRow(uint parent, float flexGrow = 1, float pad = 0, float gap = 10, bool visible = false)
    {
        uint r = alloc(parent, visible ? UiPanel : UiNone, NoUiRow, float2(200, 120), flexGrow, 10,
            colour(0.16, 0.19, 0.25), visible, Text(), 0, false);
        tree.containers[r] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, pad, gap);
        return r;
    }

    /// Fixed-width vertical column container inside `parent`.
    public uint column(uint parent, float width = 220, float pad = 12, float gap = 10, bool visible = true)
    {
        uint r = alloc(parent, visible ? UiPanel : UiNone, NoUiRow, float2(width, 200), 0, 10,
            colour(0.16, 0.19, 0.25), visible, Text(), 0, false);
        tree.containers[r] = Container.fixedStack(Vertical, AlignStart, AlignStretch, pad, gap);
        return r;
    }

    /// Flexible vertical column container inside `parent` that grows to fill spare width.
    public uint flexColumn(uint parent, float flexGrow = 1, float pad = 12, float gap = 10, bool visible = true)
    {
        uint r = alloc(parent, visible ? UiPanel : UiNone, NoUiRow, float2(200, 200), flexGrow, 10,
            colour(0.16, 0.19, 0.25), visible, Text(), 0, false);
        tree.containers[r] = Container.fixedStack(Vertical, AlignStart, AlignStretch, pad, gap);
        return r;
    }

    /// Grid container inside `parent` with `columns` columns.
    public uint grid(uint parent, uint columns, float flexGrow = 1, float pad = 12, float gap = 10, bool visible = true)
    {
        uint r = alloc(parent, visible ? UiPanel : UiNone, NoUiRow, float2(300, 200), flexGrow, 10,
            colour(0.16, 0.19, 0.25), visible, Text(), 0, false);
        tree.containers[r] = Container.grid(columns, AlignCenter, pad, gap, gap, AlignCenter);
        return r;
    }

    /// Text label bar inside `parent`.
    public uint label(uint parent, Text caption, float height = 38, float flexGrow = 0, float fontSize = 15) =>
        alloc(parent, UiLabel, NoUiRow, float2(180, height), flexGrow, 8, colour(0, 0, 0, 0), false, caption, fontSize, false);

    /// Text label bar inside `parent` with a custom text/accent tint.
    public uint label(uint parent, Text caption, float height, float flexGrow, float fontSize, colour tint) =>
        alloc(parent, UiLabel, NoUiRow, float2(180, height), flexGrow, 8, tint, tint.a > 0, caption, fontSize, false);

    /// Clickable button inside `parent`; returns true on the frame after a completed click.
    public bool button(uint parent, uint id, Text caption, float width = 120, float height = 40, float flexGrow = 0)
    {
        alloc(parent, UiButton, id, float2(width, height), flexGrow, 8, colour(0, 0, 0, 0), false, caption, 14, true);
        return clicked(id);
    }

    /// Clickable button inside `parent` with a custom tint; returns true on the frame after a completed click.
    public bool button(uint parent, uint id, Text caption, float width, float height, colour tint, float flexGrow = 0)
    {
        alloc(parent, UiButton, id, float2(width, height), flexGrow, 8, tint, tint.a > 0, caption, 14, true);
        return clicked(id);
    }

    /// Clickable button whose visuals are drawn by your own custom fragment system (skipped by default draw).
    public bool customButton(uint parent, uint id, float width = 120, float height = 40, float flexGrow = 0)
    {
        alloc(parent, UiButton, id, float2(width, height), flexGrow, 8, colour(0, 0, 0, 0), false, Text(), 0, true, UiFlagCustomDraw);
        return clicked(id);
    }

    /// Interactive on/off toggle inside `parent`; returns its current boolean state.
    public bool toggle(uint parent, uint id, Text caption, bool fallback = false, float height = 42, float flexGrow = 0)
    {
        bool on = seed(id, fallback ? 1.0 : 0.0) > 0.5;
        alloc(parent, UiToggle, id, float2(180, height), flexGrow, 8, colour(0.16, 0.19, 0.25), false, caption, 13, true);
        return on;
    }

    /// Interactive horizontal 0..1 slider inside `parent`; returns its current value.
    public float slider(uint parent, uint id, Text caption, float fallback = 0.5, float height = 48, float flexGrow = 0)
    {
        float v = seed(id, fallback);
        alloc(parent, UiSlider, id, float2(180, height), flexGrow, 8, colour(0.13, 0.15, 0.21), false, caption, 11, true);
        return v;
    }

    /// Clickable colour swatch tile inside `parent`; returns true when clicked.
    public bool swatch(uint parent, uint id, colour swatchCol, bool selected = false, float radius = 12) =>
        swatch(parent, id, swatchCol, selected, radius, float2(140, 108));

    /// Clickable colour swatch tile of custom size `sz` inside `parent`; returns true when clicked.
    public bool swatch(uint parent, uint id, colour swatchCol, bool selected, float radius, float2 sz)
    {
        uint f = selected ? UiFlagSelected : 0u;
        alloc(parent, UiSwatch, id, sz, 0, radius, swatchCol, true, Text(), 0, true, f);
        return clicked(id);
    }

    /// Dark framed slot inside `parent`, returning its row index so a custom shader can draw inside it.
    public uint slot(uint parent, float height = 100, float flexGrow = 1, float radius = 12)
    {
        return alloc(parent, UiSlot, NoUiRow, float2(180, height), flexGrow, radius, colour(0.10, 0.11, 0.15), true, Text(), 0, false, UiFlagOutlined);
    }
};

/// Reads the live `UiWidget` component for row `r` from `xanadu.world`.
public UiWidget widgetOf(Ui ui, uint r)
{
    var w = WorldReach.get();
    Entity e = ui.entities[r];
    if (w.has<UiWidget>(e))
        return w.get<UiWidget>(e);
    return (UiWidget)0;
}

/// Syncs `UiHovered` and `UiPressed` ECS tags across all live UI entities (only records commands when tags change).
public void syncInteractionTags(Ui ui, uint hoveredRow, uint pressedRow)
{
    var w = WorldReach.get();
    uint total = min(ui.st[0].count, ui.n);
    for (uint r = 0; r < total; r++)
    {
        Entity e = ui.entities[r];
        if (!w.alive(e))
            continue;
        bool wantHov = r == hoveredRow;
        if (wantHov != w.tagged<UiHovered>(e))
        {
            if (wantHov) w.tag<UiHovered>(e); else w.untag<UiHovered>(e);
        }
        bool wantPress = r == pressedRow;
        if (wantPress != w.tagged<UiPressed>(e))
        {
            if (wantPress) w.tag<UiPressed>(e); else w.untag<UiPressed>(e);
        }
    }
}

/// Paints one default `Ui` row `r` from its `xanadu.world` `UiWidget` component at quad-local `p` into `c`.
public void paintWidget(inout colour c, Ui ui, uint r, float2 p, float2 size, float aa, bool hov, bool held)
{
    UiWidget it = widgetOf(ui, r);
    if (it.kind == UiNone)
        return;
    Text caption = ui.captions[r];
    UiState s = ui.st[0];
    colour accent = colour(s.accent.rgb, 1);
    Measured shape = Box(size, it.radius).measured(p);
    bool selected = (it.flags & UiFlagSelected) != 0;
    bool customFill = (it.flags & UiFlagCustomFill) != 0;
    bool showBorder = hov || held || selected || s.borders != 0 || (it.flags & UiFlagOutlined) != 0;

    if (it.kind == UiSlider)
    {
        float v = it.control < ui.n ? saturate(ui.values[it.control]) : 0.5;
        c.paint(shape.filled(aa), colour(0.12, 0.14, 0.20));
        if (showBorder)
            c.paint(shape.outlined(hov || held ? 2.2 : 1.2, aa), hov || held ? colour(1.0, 0.88, 0.40) : colour(0.26, 0.30, 0.40));
        float trackW = max(size.x - 24, 16);
        float rad = 5.5;
        c.paint(Box(float2(trackW, rad * 2), rad).moved(float2(0, 8)).filled(p, aa), colour(0.22, 0.26, 0.34));
        float fillW = max(trackW * v, rad * 2);
        c.paint(Box(float2(fillW, rad * 2), rad).moved(float2((fillW - trackW) * 0.5, 8)).filled(p, aa), accent);
        float knobX = lerp(-trackW * 0.5 + rad, trackW * 0.5 - rad, v);
        c.paint(Circle(held ? 9.0 : 7.8).moved(float2(knobX, 8)).filled(p, aa), colours.white);
        if (caption.count > 0)
            c.paint(Label(caption.sans(), it.fontSize).moved(float2(0, -10)).filled(p, aa), colours.white.withAlpha(0.85));
        return;
    }

    if (it.kind == UiToggle)
    {
        bool on = it.control < ui.n && ui.values[it.control] > 0.5;
        colour bg = on ? accent.tinted(colour(0.14, 0.17, 0.23), 0.72) : colour(0.16, 0.19, 0.25);
        if (hov)
            bg = bg.brightened(1.18);
        c.paint(shape.filled(aa), bg);
        if (showBorder)
            c.paint(shape.outlined(hov ? 2.2 : 1.2, aa), hov ? colour(1.0, 0.88, 0.40) : bg.brightened(1.35));
        float2 pill = float2(44, 22);
        float pillX = size.x * 0.5 - 32;
        c.paint(Box(pill, 11).moved(float2(pillX, 0)).filled(p, aa), on ? accent : colour(0.24, 0.27, 0.35));
        c.paint(Circle(8).moved(float2(pillX + (on ? 10 : -10), 0)).filled(p, aa), colours.white);
        if (caption.count > 0)
            c.paint(Label(caption.sans(), it.fontSize).moved(float2(-22, 0)).filled(p, aa), colours.white);
        return;
    }

    colour fill = it.kind == UiSwatch ? colour(it.fill.rgb, 1)
                : it.kind == UiLabel && customFill ? colour(it.fill.rgb, 1).tinted(colour(0.11, 0.13, 0.18), 0.78)
                : it.kind == UiButton && customFill ? colour(it.fill.rgb, 1).tinted(colour(0.12, 0.14, 0.18), 0.35)
                : customFill          ? colour(it.fill)
                : it.kind == UiButton ? accent.tinted(colour(0.14, 0.17, 0.24), 0.45)
                : it.kind == UiLabel  ? colour(0.17, 0.21, 0.29)
                                      : colour(0.14, 0.16, 0.22);
    if (held)
        fill = fill.brightened(0.82);
    else if (hov)
        fill = fill.brightened(1.20);

    c.paint(shape.filled(aa), fill);
    if (showBorder)
    {
        colour rim = selected ? colours.white : hov ? colour(1.0, 0.86, 0.38) : fill.brightened(1.38);
        c.paint(shape.outlined(selected || hov ? 2.4 : 1.3, aa), rim);
    }

    if (caption.count > 0)
    {
        colour ink = (it.kind == UiLabel && customFill) ? colour(it.fill.rgb, 1).brightened(1.35) : colours.white;
        c.paint(Label(caption.sans(), it.fontSize).filled(p, aa), ink);
    }
}

// ---- Default library passes and schedules for `block Ui` --------------------------------------------------------------

public namespace kit
{
    [Pass(over: WorldCapacity)] public void worldResolve(uint i, Ui ui) => WorldReach.get().resolve(i);
    [Pass(over: WorldCapacity)] public void worldSeat(uint i, Ui ui) => WorldReach.get().seat(i);
    [Pass(1, over: 1)]          public void worldLayOut(uint i, Ui ui) => WorldReach.get().layOut();
    [Pass(over: WorldCapacity)] public void worldMove(uint i, Ui ui) => WorldReach.get().move(i);
    [Pass(1, over: 1)]          public void worldMoved(uint i, Ui ui) => WorldReach.get().moved();

    /// Flushes any pending UI entity spawns, despawns or tag changes into `xanadu.world` (no-op when unchanged).
    [Schedule]
    public void syncWorld(Ui ui)
    {
        worldResolve(ui);
        worldSeat(ui);
        worldLayOut(ui);
        worldMove(ui);
        worldMoved(ui);
    }

    [Pass(over: n)]
    public void prepAll(uint r, Ui ui) => ui.tree.prep(r);

    [Pass(512, groups: 1)]
    public void walkAll(uint thread, Ui ui) => ui.tree.layOut(thread);

    /// Writes each laid-out row's geometry back onto its `xanadu.world` entity's `UiLaid` component.
    [Pass(over: n)]
    public void syncLaid(uint r, Ui ui)
    {
        if (r >= ui.st[0].count)
            return;
        var w = WorldReach.get();
        Entity e = ui.entities[r];
        if (!w.alive(e))
            return;
        let lw = ui.tree.worlds[r].world();
        UiLaid laid;
        laid.size = ui.tree.laidBoxes[r].size();
        laid.origin = lw.place.origin;
        laid.fade = lw.fade;
        laid.row = r;
        w.set(e, laid);
    }

    /// Flushes UI entities into `xanadu.world`, lays out `ui.tree`, and syncs `UiLaid` onto every entity: `ui.layout();`.
    [Schedule]
    public void layout(Ui ui)
    {
        syncWorld(ui);
        prepAll(ui);
        walkAll(ui);
        syncLaid(ui);
    }

    /// Default 2D pointer interaction: updates hover/press/click/slider/toggle state and `UiHovered` / `UiPressed` ECS tags.
    [Pass(1, over: 1)]
    public void interactStep(uint i, Ui ui, Stored<Screen> viewBuf)
    {
        Screen view = viewBuf[0];
        UiState s = ui.st[0];
        s.clickedId = NoUiRow;

        uint total = min(s.count, ui.n);
        uint hit = NoUiRow;
        for (uint r = total; r-- > 0;)
        {
            if (ui.tree.takesInput[r] != 0 && ui.tree.holds(r, view.at))
            {
                hit = r;
                break;
            }
        }
        s.hovered = hit;

        if (view.pressed && hit != NoUiRow && widgetOf(ui, hit).kind == UiSlider)
            s.dragging = hit;

        if (s.dragging != NoUiRow)
        {
            uint d = s.dragging;
            uint id = widgetOf(ui, d).control;
            if (id < ui.n)
            {
                ui.seeded[id] = 1;
                ui.values[id] = ui.tree.along(d, view.at);
            }
            if (!view.held)
                s.dragging = NoUiRow;
        }

        if (view.released && hit != NoUiRow && ui.tree.holds(hit, view.pressedAt))
        {
            UiWidget it = widgetOf(ui, hit);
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

        uint pressedRow = s.dragging != NoUiRow ? s.dragging
            : (hit != NoUiRow && view.held && ui.tree.holds(hit, view.pressedAt)) ? hit : NoUiRow;
        s.pressed = pressedRow;
        syncInteractionTags(ui, hit, pressedRow);

        for (uint r = 0; r < total; r++)
        {
            bool active = ui.tree.takesInput[r] != 0 && s.hovered == r;
            bool pressed = active && view.held && ui.tree.holds(r, view.pressedAt);
            float goal = pressed ? 0.96 : active ? 1.04 : 1.0;
            ui.hoverScale[r] = damped(ui.hoverScale[r], goal, 20.0, dt);
        }

        ui.st[0] = s;
    }

    /// Default 2D interaction plus world tag sync: `ui.interact(view);`.
    [Schedule]
    public void interact(Ui ui, Stored<Screen> view)
    {
        interactStep(ui, view);
        syncWorld(ui);
    }

    [Draw(shade: drawBackdropLook)]
    public ItemVertex drawBackdrop(ItemVertex v, Ui ui, Stored<Screen> viewBuf) => viewBuf[0].quad(v, viewBuf[0].rect);

    public float4 drawBackdropLook(ItemInput i, Ui ui, Stored<Screen> viewBuf) => ui.st[0].backdrop;

    [Draw(shade: drawPanelsLook, copies: ui.n, blend: mix)]
    public ItemVertex drawPanels(ItemVertex v, Ui ui, Stored<Screen> viewBuf)
    {
        if (copy >= ui.st[0].count)
        {
            v.position = float2(-16);
            return v;
        }
        UiWidget w = widgetOf(ui, copy);
        if (w.kind == UiNone || (w.flags & UiFlagCustomDraw) != 0)
        {
            v.position = float2(-16);
            return v;
        }
        return viewBuf[0].placed(v, ui.tree.corner(copy, v.uv), ui.tree.laidBoxes[copy].size());
    }

    public float4 drawPanelsLook(ItemInput i, Ui ui, Stored<Screen> viewBuf)
    {
        uint r = copy;
        if (r >= ui.st[0].count || !ui.tree.keeps(r, i.local))
            return colours.transparent;
        UiWidget w = widgetOf(ui, r);
        if (w.kind == UiNone || (w.flags & UiFlagCustomDraw) != 0)
            return colours.transparent;
        Screen view = viewBuf[0];
        UiState s = ui.st[0];
        bool hov = ui.tree.takesInput[r] != 0 && s.hovered == r;
        bool held = s.dragging == r || (hov && view.held && ui.tree.holds(r, view.pressedAt));
        colour c = colours.transparent;
        paintWidget(c, ui, r, i.local, ui.tree.laidBoxes[r].size(), view.aa, hov, held);
        return c.withAlpha(c.a * ui.tree.worlds[r].world().fade);
    }

    /// Default 2D UI draw: backdrop + laid-out widget entities -> frame.
    [ReadOnly]
    [Schedule]
    public void draw(Ui ui, Stored<Screen> view)
    {
        drawBackdrop(frame, ui, view);
        drawPanels(frame, ui, view);
    }

    /// Full 2D UI default pipeline in one call: entity flush, layout, interaction, and draw.
    [Schedule]
    public void run(Ui ui, Stored<Screen> view)
    {
        layout(ui);
        interact(ui, view);
        drawBackdrop(frame, ui, view);
        drawPanels(frame, ui, view);
    }
}
