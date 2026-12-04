// You: a pair of eyes walking the floor of the plaza, starting in its middle with the towers round you (plaza.slang;
// y is down and the floor is y = 0).
//
// Click the view (not a control) to take the mouse (Escape lets go): the mouse looks, WASD walk, Shift runs, Space jumps and gravity
// brings you back to the floor. With the mouse free, right-drag or the arrows look.

static const float EyeHeight = 300;
static const float Gravity = 3000;       // pixels a second a second, down
static const float JumpSpeed = 1900;     // pixels a second, up: about 600 pixels high

struct Walker
{
    float3 at;              // the eye
    float yaw;
    float2 cursor;          // last frame's pointer
    float pitch;
    uint started;
    float fall;             // how fast it is falling, pixels a second (negative: rising)
};

Stored<Walker> walker;
[Reported] Stored<PointerHold> hold;
[Screen(1920, 1080)] List<Screen> view;

/// How wide the view is, top to bottom, in radians.
[Default(1.1)] uniform float fov;
/// How fast you walk, in pixels a second.
[Default(700)] uniform float pace;

Eye eyeOn(float2 box)
{
    Walker w = walker;
    return Eye(w.at, w.yaw, w.pitch, Eye.lens(box.y, fov));
}

float key(KeyCode k) => keyboard.held(k) ? 1 : 0;

[Pass(1, groups: 1)]
void walk(uint i)
{
    Walker w = walker;
    if (w.started == 0)
    {
        w.at = float3(0, -EyeHeight, 0);
        w.yaw = 0;
        w.pitch = -0.1;
        w.cursor = cursor.at;
        w.started = 1;
    }
    // A held slider takes the mouse's motion (touch.slang); a press on nothing takes the mouse.
    float2 moved = sliding() ? float2(0) : cursor.captured ? cursor.moved
        : cursor.held(buttons.right) && !cursor.pressed(buttons.right) ? cursor.at - w.cursor : float2(0);
    w.cursor = cursor.at;
    w.yaw += moved.x * 0.0025 + (key(KeyCode.Right) - key(KeyCode.Left)) * 2.0 * dt;
    w.pitch += moved.y * 0.0025 + (key(KeyCode.Down) - key(KeyCode.Up)) * 1.4 * dt;
    w.pitch = clamp(w.pitch, -1.45, 1.45);

    Eye eye = Eye(w.at, w.yaw, w.pitch, 1);
    float ahead = key(KeyCode.W) - key(KeyCode.S);
    float side = key(KeyCode.D) - key(KeyCode.A);
    float3 wish = eye.forward * ahead + eye.right * side;
    if (dot(wish, wish) > 0)
        w.at += normalize(wish) * pace * (keyboard.shift ? 5 : 1) * dt;
    // On the floor, Space jumps; off it, gravity pulls (y is down).
    bool grounded = w.at.y >= -EyeHeight - 0.5;
    if (grounded && keyboard.held(KeyCode.Space))
        w.fall = -JumpSpeed;
    w.fall += Gravity * dt;
    w.at.y += w.fall * dt;
    if (w.at.y >= -EyeHeight)
    {
        w.at.y = -EyeHeight;
        w.fall = 0;
    }
    walker = w;
}
