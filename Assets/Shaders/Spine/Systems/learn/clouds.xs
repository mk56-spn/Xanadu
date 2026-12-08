module learn.clouds;
use look;

// A cloudy sky, built in six steps: from one layer of noise to drifting,
// lit clouds (xanadu.noise, xanadu.steps).
// Its look: Fragments/learn/clouds.frag.xs.
public component Clouds {
    float cover = 0.4;
    float wind = 20;
}
