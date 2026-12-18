module render.layers.smear_fade;
use render.layers.pose;
import xanadu.art;

/// Smear fade layer: streaks and fades the colour away behind the way it moves (the pose's speed, past a pixel a
/// second), else along `angle`.
public component SmearFade {
    float angle = 0;
    float fade = 0.75;
    float streaks = 6;
    float4 tint = float4(1, 0.85, 0.5, 1);
}

public float4 smearFadeLayer(float4 c, ItemInput i, SmearFade s, Pose p)
{
    float speed = length(p.speed);
    float2 dir = speed > 1.0 ? p.speed / speed : fromPolar(1.0, s.angle);
    float2 centred = i.uv - 0.5;
    float along = saturate(dot(centred, dir) + 0.5);
    float streak = 0.75 + 0.25 * sin(dot(centred, float2(-dir.y, dir.x)) * max(s.streaks, 1.0) * TAU);
    float alpha = pow(along, max(s.fade * 2.0, 0.1)) * streak;
    return float4(lerp(s.tint.rgb, c.rgb, along), c.a * saturate(alpha));
}
