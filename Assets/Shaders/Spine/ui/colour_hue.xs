module ui.colour_hue;
use engine.item;
import xanadu.art;

// A colour picker's hue bar: red at the top, round the wheel, red again at the bottom. It reads nothing but its tag.
public tag ColourHue;

system colour_hue_look
    each fragment px of entity e with ColourHue
{
    merge colours.hsv(px.uv.y, 1.0, 1.0) into e.target with blend mix;
}
