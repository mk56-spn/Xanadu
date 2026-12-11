module render.exposure.exposure;
use render.exposure.adapting;

// Slot: how the light is scaled before the tonemap (on top of the tonemap's own `exposure` in stops).

[Options("fixed|adapting")] [Default(1)] uniform uint exposureTechnique;

/// The scale; `adapted` is exposure_adapt.adapted.
float exposureScale(float* adapted)
{
    switch (exposureTechnique) {
    case 1u: return adapted[0] > 0.0 ? adapted[0] : 1.0;
    default: return 1.0;
    }
}
