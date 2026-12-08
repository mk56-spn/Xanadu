// ui.screen: a game's own units on its item. `[Screen(960, 540)] inbox Screen view;` lets the host fit that space
// in the item; every place below is in its units, the pointer too:
//
//     Screen s = view[0];
//     if (s.clicked(button)) ...                                  // in a system
//     ItemVertex corner(uint n) => view[0].quad(item.corner(n), button);
module screen;
import xanadu.stage;
import ui.rect;
import ui.input;
import ui.glyphs;

public struct Screen
{
    /// @hidden
    public float2 origin;
    /// Target pixels a unit.
    public float scale;
    float unused;
    public float2 size;
    float2 unused2;

    /// One target pixel in these units (for `shape.filled(s.aa)` / `shape.outlined(..., s.aa)`).
    public property float aa => 1.0 / max(scale, 1e-3);
    /// This screen's whole box, from (0, 0) to `size`.
    public property Rect rect => Rect(float2(0), size);

    /// The pointer, and where the last press went down.
    public property float2 at { get { return inside(cursor.at); } }
    public property float2 pressedAt { get { return inside(cursor.pressedAt); } }
    /// The left button: down now, and this frame's edges.
    public property bool held { get { return cursor.held(buttons.left); } }
    public property bool pressed { get { return cursor.pressed(buttons.left); } }
    public property bool released { get { return cursor.released(buttons.left); } }

    /// A place on the target in these units, and back.
    public float2 inside(float2 onTarget) => (onTarget - origin) / scale;
    public float2 target(float2 p) => origin + p * scale;

    public bool over(Rect r) => r.holds(at);
    /// Pressed on it this frame.
    public bool grabbed(Rect r) => pressed && r.holds(pressedAt);
    /// Let go on it after pressing on it.
    public bool clicked(Rect r) => released && over(r) && r.holds(pressedAt);

    /// A draw's corner on `r`; `v.local` is the corner's place from r's top left.
    public ItemVertex quad(ItemVertex v, Rect r)
    {
        v.local = v.uv * r.size;
        v.position = target(r.topLeft + v.local);
        return v;
    }

    /// A draw's corner on `r`; `v.local` is the corner's place from r's centre (for Box/Label shapes).
    public ItemVertex panel(ItemVertex v, Rect r)
    {
        v.local = (v.uv - 0.5) * r.size;
        v.position = target(r.topLeft + v.uv * r.size);
        return v;
    }

    /// A draw's corner put at `p` in these units (a laid row's corner, turned or not); `v.local` is its place from the
    /// centre of a box `size` big (for Box/Label shapes).
    public ItemVertex placed(ItemVertex v, float2 p, float2 size)
    {
        v.local = (v.uv - 0.5) * size;
        v.position = target(p);
        return v;
    }

    /// A draw's corner on glyph `g`, copy `nth` of its string, the string's top left at `at`.
    public ItemVertex glyph(ItemVertex v, Glyph g, uint nth, float2 at)
    {
        v.local = v.uv * g.size;
        v.position = nth < g.count ? target(at + g.at + v.local) : float2(-16);
        return v;
    }

    /// How much of the pixel a box of `size`, corners rounded by `radius`, covers at `local` from its top left.
    public float box(float2 local, float2 size, float radius)
    {
        float2 d = abs(local - size * 0.5) - size * 0.5 + radius;
        return saturate(0.5 - (length(max(d, float2(0))) + min(max(d.x, d.y), 0.0) - radius) * scale);
    }

    /// How much of the pixel a letter covers at `local` from its glyph's top left.
    public float ink(Glyph g, float2 local) => saturate(0.5 - glyphs.distance(g, local) * scale);
};
