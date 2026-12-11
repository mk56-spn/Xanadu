module render.shafts.shafts;
use render.surfaces;
use render.shafts.radial;

// Slot: light through the air towards the sun, added to the frame.

[Options("none|radial")] [Default(1)] uniform uint shaftsTechnique;

float3 shaftsAt(float2 screenUv)
{
    switch (shaftsTechnique) {
    case 1u: return sampleSurface(frameShafts.claim(), screenUv).rgb;
    default: return float3(0.0, 0.0, 0.0);
    }
}
