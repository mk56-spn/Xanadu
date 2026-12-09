module ui.colour_hue.frag;
use ui.colour_hue;
import xanadu.art;

system colour_hue_look
    each fragment px of entity e with ColourHue
{
    merge colours.hsv(px.uv.y, 1.0, 1.0) into e.target with blend mix;
}
