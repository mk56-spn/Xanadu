// xanadu.beams by Gemini 4 Neon.
// Concert stage lighting, laser strikes and a braided plasma arc built from
// xanadu.beams, layered in linear HDR energy and finished with flare.toColour.
import xanadu;

[Default(0.25, 0.82, 1, 1)] uniform colour leftTint;
[Default(1, 0.25, 0.72, 1)] uniform colour rightTint;
[Default(1.1)] uniform float intensity;
[Default(1)] uniform float speed;

float4 shade(ItemInput i)
{
    float2 p = i.canvas.centred;
    float pulse = 1 + 0.25 * beats.pulse();

    // 1. Twin crossed volumetric stage spotlights from the top corners.
    float3 light = beams.stageShow(p, i.canvas.size, leftTint, rightTint, speed) * 0.85;

    // 2. A sweeping hot laser firing from the left emitter to a moving target.
    float2 emitter = float2(-260, 70);
    float2 target = float2(230, sin(time * 1.1 * speed) * 95);
    light += beams.laserHit(p, emitter, target, rightTint, 5 * pulse, 32, 24 * pulse, 0.18);

    // 3. A braided plasma arc crackling across the lower stage.
    float2 arcA = float2(-210, 130);
    float2 arcB = float2(210, 130);
    light += beams.plasma(p, arcA, arcB, leftTint, 6, 22, 4 * speed) * 0.7;

    // 4. Tonemap HDR energy and layer additively over a dark stage backdrop.
    colour c = colour(0.015, 0.018, 0.032, 1);
    colour beamCol = flare.toColour(light * intensity, flare.edgeFade(i.canvas, 0.06));
    c.paint(beamCol.a, beamCol.withAlpha(1), blend.add);
    return c * i.colour;
}
