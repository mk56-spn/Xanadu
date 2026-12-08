module game.rift_flare;
use look;

// The rift's release flare: a white column up and down the field in a blue spread, thinning fast. Drawn on a quad the
// drawer stretches over the column: the spread fills it, fading to nothing at its sides; the white core is its middle
// sixth. `bright` is how bright it still is (1 to 0).
public component RiftFlare {
    float bright = 1;
}
