// Live low-FPS window icon shader: luminous animated Xanadu X emblem on a rounded obsidian tile.
import xanadu;


[Target(64)]
float4 shade(ItemInput i)
{

    let s  = Star(3, 28).scaled(beats.bounce() / 2 ).rotated(time * 3).moved(float2(1, 0)).measured();
    colour c = colours.transparent;
    
    c.paint(s.haloed(6), colours.red);
    c.paint(s.filled(), colours.pink);

    return c;
}
