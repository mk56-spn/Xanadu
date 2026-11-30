// A run toggle's face (UI/Ecs/Ui/UiRunToggle.cs): a play triangle while stopped, two pause bars while running, the
// one melting into the other through their distances. Its ink is the rect's colour.
import xanadu;

/// 1 running (bars), 0 stopped (triangle): where the face is heading.
[Default(1)] uniform float running;
/// When `running` last changed, on the shaders' clock (`time`); the face starts from the other state there.
[Default(-10)] uniform float changedAt;

/// Seconds a change takes.
static const float MORPH = 0.24;

float4 shade(ItemInput i, Canvas canvas)
{
    float h = min(canvas.size.x, canvas.size.y) * 0.5;
    float t = lerp(1 - running, running, ease.inOutCubic(saturate((time - changedAt) / MORPH)));
    // Halfway it gives a little, so the change reads as one shape turning into the other.
    float2 p = (i.uv - 0.5) * canvas.size / (1 - 0.12 * sin(t * 3.14159));

    // Play: pointing right, its centroid in the middle.
    float play = Triangle(h * 0.62).local(float2(p.y, -p.x));
    // Pause: two rounded bars.
    float2 bar = float2(abs(p.x) - h * 0.34, p.y);
    float pause = Box(float2(h * 0.36, h * 1.3), h * 0.06).local(bar);

    float d = lerp(play, pause, t);
    return float4(i.colour.rgb, i.colour.a * sdf.filled(d));
}
