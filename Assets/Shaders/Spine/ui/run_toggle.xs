module ui.run_toggle;
use engine.item;
import xanadu.art;

// A run toggle's face (UI/Ecs/Ui/UiRunToggle.cs): a play triangle while stopped, two pause bars while running, the one
// melting into the other through their distances. Its ink is the item's colour (Modulate).
public component RunToggle {
    /// 1 running (bars), 0 stopped (triangle): where the face is heading.
    float running = 1;
    /// When `running` last changed, on the shaders' clock (`time`); the face starts from the other state there.
    float changedAt = -10;
}

/// Seconds a change takes.
public const float RunToggleMorph = 0.24;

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
