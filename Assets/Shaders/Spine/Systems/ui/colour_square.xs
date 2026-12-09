module ui.colour_square;
use look;

// A colour picker's square: saturation left to right, value bottom to top, at its `hue`.
// Look: Fragments/ui/colour_square.frag.xs.
public component ColourSquare {
    /// The hue the square shows (0..1 round the wheel).
    float hue;
}
