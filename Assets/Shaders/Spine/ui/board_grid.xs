module ui.board_grid;
use engine.item;

// A board's backing: its colour, with a small square dot at every grid point, worked out per pixel from where the
// board is panned and zoomed to, so a still or moving grid costs no drawing on the CPU at any zoom.
public component BoardGrid {
    /// The backing's colour, and the dots' (their alpha is how strongly they show over it).
    float4 backing;
    float4 dot;
    /// The board's box, in the pixels the rect is drawn in.
    float2 area = float2(1, 1);
    /// The board point at the box's top-left corner, and pixels per board unit.
    float2 pan;
    float zoom = 1;
    /// Board units between two grid points.
    float step = 50;
}

/// Half a dot's size, in pixels.
public const float BoardDotHalf = 1;

system board_grid_look
    each fragment px of entity e (in BoardGrid g)
{
    float2 board = g.pan + px.uv * g.area / g.zoom;
    // Pixels from here to the nearest grid point.
    float2 off = (frac(board / g.step + 0.5) - 0.5) * g.step * g.zoom;
    float on = all(abs(off) <= BoardDotHalf) ? g.dot.a : 0.0;
    merge float4(lerp(g.backing.rgb, g.dot.rgb, on), g.backing.a) into e.target with blend mix;
}
