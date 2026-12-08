module ui.board_grid.frag;
use ui.board_grid;

system board_grid_look
    each fragment px of entity e (in BoardGrid g)
{
    float2 board = g.pan + px.uv * g.area / g.zoom;
    // Pixels from here to the nearest grid point.
    float2 off = (frac(board / g.step + 0.5) - 0.5) * g.step * g.zoom;
    float on = all(abs(off) <= BoardDotHalf) ? g.dot.a : 0.0;
    merge float4(lerp(g.backing.rgb, g.dot.rgb, on), g.backing.a) into e.target with blend mix;
}
