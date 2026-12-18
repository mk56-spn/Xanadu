module render.layers.tint;
import xanadu.art;

/// Tint layer: multiplies the colour by `colour`, then washes it toward `flash` by the flash's alpha (a hit, a
/// highlight).
public component Tint {
    float4 colour = float4(1, 1, 1, 1);
    float4 flash = float4(1, 1, 1, 0);
}

public float4 tintLayer(float4 c, ItemInput i, Tint t)
{
    return (c * t.colour).tinted(t.flash, saturate(t.flash.a));
}
