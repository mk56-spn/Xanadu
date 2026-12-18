module render.layers.hit_flash;
import xanadu.art;

/// Hit flash layer: a rim and fill pulse for attacks, charges and impacts. `speed` pulses a second (0: steady).
public component HitFlash {
    float amount = 0.6;
    float speed = 8;
    float rim = 0.2;
    float4 colour = float4(1, 0.95, 0.8, 1);
}

public float4 hitFlashLayer(float4 c, ItemInput i, HitFlash f)
{
    float pulse = f.speed > 0.01 ? sin01(time * f.speed) : 1.0;
    float2 centred = i.uv * 2.0 - 1.0;
    float rim = smoothstep(1.0 - max(f.rim, 0.02), 1.0, saturate(length(centred)));
    float amount = saturate(f.amount * (0.45 + 0.55 * pulse) + rim * f.amount * 0.6);
    return c.tinted(f.colour, amount);
}
