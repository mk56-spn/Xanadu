// Hit flash layer: animated rim and fill pulse for attacks, charges, and impacts.
import xanadu;

[Default(0.6)] uniform float flash_amount;
[Default(8)] uniform float flash_speed;
[Default(0.2)] uniform float flash_rim;
[Colour] [Default(1, 0.95, 0.8, 1)] uniform float4 flash_colour;

float4 shade(ItemInput i)
{
    float pulse = flash_speed > 0.01 ? (0.5 + 0.5 * sin(time * flash_speed)) : 1.0;
    float2 centered = i.uv * 2.0 - 1.0;
    float rim = smoothstep(1.0 - max(flash_rim, 0.02), 1.0, saturate(length(centered)));
    float mixAmt = saturate(flash_amount * (0.45 + 0.55 * pulse) + rim * flash_amount * 0.6);
    return float4(lerp(i.colour.rgb, flash_colour.rgb, mixAmt), i.colour.a);
}
