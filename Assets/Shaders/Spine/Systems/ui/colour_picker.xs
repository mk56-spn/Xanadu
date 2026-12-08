module ui.colour_picker;
use look;

// A colour picker's two faces. The hue bar runs red at the top, round the wheel, red again at the bottom; the square
// runs saturation left to right and value bottom to top, at its `hue`. Looks: Fragments/ui/colour_picker.frag.xs.
public tag HueBar;

public component SaturationValue {
    /// The hue the square shows (0..1 round the wheel).
    float hue;
}
