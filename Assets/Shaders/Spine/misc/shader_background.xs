module misc.shader_background;
use engine.item;
import xanadu.art;

public tag ShaderBackdrop;

float4 shaderBackgroundShade(Canvas canvas)
{
    colour c = colours.darkGray;

    c.paint(Checker(20), colours.gray);
    c.brighten(0.3);
    c.paint(Box(canvas.size).outlined(2), colours.gray);

    return c;
}

system shader_background_look
    each fragment px of entity e with ShaderBackdrop
{
    ItemInput i = itemInput(px);
    merge shaderBackgroundShade(i.canvas) into e.target with blend mix;
}
