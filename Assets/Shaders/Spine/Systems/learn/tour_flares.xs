module learn.tour_flares;
use look;

// Interactive cinematic lens flare built from xanadu.flare.
// The light orbits smoothly across the frame (or drag lightOffset in the editor)
// while hexagonal iris ghosts and a chromatic caustic arc track through the
// optical axis and the flare breathes on the beat.
// Its look: Fragments/learn/tour_flares.frag.xs.
public component TourFlares {
    float4 tint = float4(1, 0.72, 0.38, 1);
    float intensity = 1.2;
    float anamorphicAmount = 1;
    float ghostsAmount = 1;
    float2 lightOffset = float2(0, 0);
}
