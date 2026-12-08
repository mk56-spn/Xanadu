module ui.colour_picker.frag;
use ui.colour_picker;
import xanadu.art;

system hue_bar_look
    each fragment px of entity e (with HueBar)
{
    merge colours.hsv(px.uv.y, 1.0, 1.0) into e.target with blend mix;
}

system saturation_value_look
    each fragment px of entity e (in SaturationValue s)
{
    merge colours.hsv(s.hue, px.uv.x, 1.0 - px.uv.y) into e.target with blend mix;
}
