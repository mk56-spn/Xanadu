module engine.rich.kinetic;

// Perspective card tilt for rich text. Beat kick, karaoke and extrusion are now effect functions in engine.rich.effects.

/// The text as a card in 3D: pitch (about x, top away for +) and yaw (about y, right away for +), radians; the sway
/// added to each (amplitude, radians) at `rate` turns a second; the eye's distance (pixels); the point it turns
/// about (target pixels; (0, 0): its box's middle).
public component RichTilt {
    float2 angle;
    float2 sway;
    float rate = 0.25;
    float focal = 1400.0;
    float2 pivot;
}

/// `spot` (target pixels) on the tilted card, seen in perspective.
public float2 richTiltPlace(RichTilt t, float4 box, float2 spot)
{
    float2 pivot = any(t.pivot != float2(0.0, 0.0)) ? t.pivot : box.xy + box.zw * 0.5;
    float phase = 6.2831853 * t.rate * time;
    float2 ang = t.angle + t.sway * float2(sin(phase), sin(phase * 0.77 + 1.3));
    float3 p = float3(spot - pivot, 0.0);
    float cy = cos(ang.y), sy = sin(ang.y);
    p = float3(p.x * cy + p.z * sy, p.y, -p.x * sy + p.z * cy);
    float cx = cos(ang.x), sx = sin(ang.x);
    p = float3(p.x, p.y * cx - p.z * sx, p.y * sx + p.z * cx);
    float f = max(t.focal, 1.0);
    return pivot + p.xy * f / max(f - p.z, 1.0);
}
