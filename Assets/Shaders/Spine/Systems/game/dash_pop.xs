module game.dash_pop;
use look;

// A hit dash's pop, in screen pixels round its middle: its bar flashing white, stretching out and thinning, with two
// sparks racing out along it. The drawer sizes the quad to hold them and sets the numbers each frame.
public component DashPop {
    /// The bar's width and height, how far out the sparks are, their radius (pixels).
    float4 shape = float4(150, 10, 80, 10);
    /// How faded it is (1 fresh, 0 gone).
    float fade = 1;
}
