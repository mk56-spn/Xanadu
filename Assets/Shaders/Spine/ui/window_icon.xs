module ui.window_icon;
import xanadu.art;

// The window's live icon: a luminous Xanadu emblem, a three-pointed star bouncing on the beat and turning, haloed in
// red. Drawn onto the 64-pixel Surface the host reads back for the OS window icon.
public tag WindowIcon;

system window_icon_look
    each fragment px of entity e with WindowIcon
{
    ItemInput i = itemInput(px);
    let s = Star(3, 28).scaled(beats.bounce() / 2).rotated(time * 3).moved(float2(1, 0)).measured();
    colour c = colours.transparent;
    c.paint(s.haloed(6), colours.red);
    c.paint(s.filled(), colours.pink);
    merge c into e.target with blend mix;
}
