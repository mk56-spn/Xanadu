module learn.beat_hit;
use look;

// A screen effect for a hit, built in six steps: what's behind, pushed by a
// shockwave, split into colour fringes, flashed and darkened at the edges
// (xanadu.filter). In a level, run it from the beat (frac(beat)); the preview
// has no song, so here it hits every two seconds.
// Its look: Fragments/learn/beat_hit.frag.xs.
public tag BeatHit;
