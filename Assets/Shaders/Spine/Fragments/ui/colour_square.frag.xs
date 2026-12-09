module ui.colour_square.frag;
use ui.colour_square;
import xanadu.art;

system colour_square_look
    each fragment px of entity e (in ColourSquare s)
{
    merge colours.hsv(s.hue, px.uv.x, 1.0 - px.uv.y) into e.target with blend mix;
}
