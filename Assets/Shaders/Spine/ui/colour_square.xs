module ui.colour_square;
use engine.item;
import xanadu.art;

// A colour picker's square: saturation left to right, value bottom to top, at its `hue`.
public component ColourSquare {
    /// The hue the square shows (0..1 round the wheel).
    float hue;
}

system colour_square_look
    each fragment px of entity e (in ColourSquare s)
{
    merge colours.hsv(s.hue, px.uv.x, 1.0 - px.uv.y) into e.target with blend mix;
}
