module ui.run_toggle.frag;
use ui.run_toggle;
import xanadu.art;

system run_toggle_look
    each fragment px of entity e (in RunToggle r, in Modulate m)
{
    ItemInput i = itemInput(px, m.colour);
    float2 size = i.canvas.size;
    float h = min(size.x, size.y) * 0.5;
    float t = lerp(1 - r.running, r.running, ease.inOutCubic(saturate((time - r.changedAt) / RunToggleMorph)));
    // Halfway it gives a little, so the change reads as one shape turning into the other.
    float2 p = (i.uv - 0.5) * size / (1 - 0.12 * sin(t * PI));

    // Play: pointing right, its centroid in the middle.
    float play = Triangle(h * 0.62).local(float2(p.y, -p.x));
    // Pause: two rounded bars.
    float2 bar = float2(abs(p.x) - h * 0.34, p.y);
    float pause = Box(float2(h * 0.36, h * 1.3), h * 0.06).local(bar);

    float d = lerp(play, pause, t);
    merge float4(i.colour.rgb, i.colour.a * sdf.filled(d)) into e.target with blend mix;
}
