module game.rainbow;
use engine.item;
import xanadu.art;

// Cycles the item's hue over time, independent of its own colour: the item's picture (a bindless texture) with its
// colours turned round the wheel.
public component Rainbow {
    /// Turns of the wheel a second.
    float speed = 1;
    /// The item's picture, as a bindless texture index (0: none, white).
    uint picture;
}

system rainbow_look
    each fragment px of entity e (in Rainbow r)
{
    colour c = r.picture != 0u ? sampleTexture(r.picture, px.uv) : float4(1.0);
    c.rgb *= colours.hue(saw(time * r.speed)).rgb;
    merge c into e.target with blend mix;
}
