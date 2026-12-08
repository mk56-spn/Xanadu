module ui.window_icon.frag;
use ui.window_icon;
import xanadu.art;

system window_icon_look
    each fragment px of entity e (with WindowIcon)
{
    ItemInput i = itemInput(px);
    let s = Star(3, 28).scaled(beats.bounce() / 2).rotated(time * 3).moved(float2(1, 0)).measured();
    colour c = colours.transparent;
    c.paint(s.haloed(6), colours.red);
    c.paint(s.filled(), colours.pink);
    merge c into e.target with blend mix;
}
