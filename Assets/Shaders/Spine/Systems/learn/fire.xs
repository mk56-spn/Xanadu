module learn.fire;
use look;

// A flame, built in six steps: noise that rises, shaped by a tapering mask and
// coloured by temperature (xanadu.noise, colours.inferno, tonemap).
// Its look: Fragments/learn/fire.frag.xs.
public component Fire {
    float heat = 1;
}
