module learn.synthwave_stage;
use look;
import xanadu.colours;

// A synthwave level background, built in six steps from xanadu.looks: sky,
// stars, sun, the glowing floor, mountains, then a pulse on every beat.
// Change a step's numbers and watch only that panel and the ones after it move.
// Its look: Fragments/learn/synthwave_stage.frag.xs.
public component SynthwaveStage {
    float4 neon = colours.hotPink;
    float horizon = 0.12;
    float speed = 1;
}
