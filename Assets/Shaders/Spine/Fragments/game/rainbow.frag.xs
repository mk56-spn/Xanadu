module game.rainbow.frag;
use game.rainbow;
import xanadu.art;

system rainbow_look
    each fragment px of entity e (in Rainbow r)
{
    colour c = r.picture != 0u ? sampleTexture(r.picture, px.uv) : float4(1.0);
    c.rgb *= colours.hue(saw(time * r.speed)).rgb;
    merge c into e.target with blend mix;
}
