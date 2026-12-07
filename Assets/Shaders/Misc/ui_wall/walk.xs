// You: a pair of eyes walking the floor of the plaza, starting in its middle with the towers round you (plaza.xs;
// y is down and the floor is y = 0).
//
// Click the view (not a control) to take the mouse (Escape lets go): the mouse looks, WASD walk, Shift runs, Space jumps and gravity
// brings you back to the floor. With the mouse free, right-drag or the arrows look.

const float EyeHeight = 300;
const float Gravity = 3000;       // pixels a second a second, down
const float JumpSpeed = 1900;     // pixels a second, up: about 600 pixels high

resource Walker walker;
outbox PointerHold hold;
[Screen(1920, 1080)] inbox Screen view;

/// How wide the view is, top to bottom, in radians.
[Default(1.1)] uniform float fov;
/// How fast you walk, in pixels a second.
[Default(700)] uniform float pace;

Eye eyeOn(float2 box) => walker.eye(box, fov);

system walk once
{
    Walker w = walker;
    w.start(float3(0, -EyeHeight, 0), 0, -0.1);
    w.step(pace, EyeHeight, Gravity, JumpSpeed, 5.0, sliding());
    walker = w;
}
