// ui.walk: first-person walking and looking on top of xanadu.space's Eye and ui.input (WASD to move, Shift to run,
// Space to jump with gravity back to the floor at y = 0; mouse-look when captured or on right-drag, arrows too).
//
//     resource Walker walker;
//     system walk once
//     {
//         Walker w = walker;
//         w.start(float3(0, -300, 0), 0, -0.1);
//         w.step(700, 300);
//         walker = w;
//     }
module walk;
import xanadu.stage;
import xanadu.space;
import ui.input;

/// First-person eyes walking a floor at y = 0 (y is down).
public struct Walker
{
    public float3 at;           // the eye
    public float yaw;
    public float2 lastCursor;   // last frame's pointer
    public float pitch;
    public uint started;
    public float fall;          // vertical speed, pixels a second (negative: rising)

    /// Places the walker once, on its first frame.
    [mutating]
    public void start(float3 origin, float startYaw = 0.0, float startPitch = 0.0)
    {
        if (started != 0)
            return;
        at = origin;
        yaw = startYaw;
        pitch = startPitch;
        lastCursor = cursor.at;
        fall = 0.0;
        started = 1;
    }

    /// Steps look, WASD movement, sprint, jump and gravity for this frame. Set `lockLook` while dragging a 3D control.
    [mutating]
    public void step(float pace, float eyeHeight, float gravity = 3000.0, float jumpSpeed = 1900.0,
        float sprint = 5.0, bool lockLook = false, float lookSpeed = 0.0025)
    {
        float2 moved = lockLook ? float2(0.0)
            : cursor.captured ? cursor.moved
            : cursor.held(buttons.right) && !cursor.pressed(buttons.right) ? cursor.at - lastCursor : float2(0.0);
        lastCursor = cursor.at;
        yaw += moved.x * lookSpeed + keyboard.axis(KeyCode.Right, KeyCode.Left) * 2.0 * dt;
        pitch += moved.y * lookSpeed + keyboard.axis(KeyCode.Down, KeyCode.Up) * 1.4 * dt;
        pitch = clamp(pitch, -1.45, 1.45);

        Eye view = Eye(at, yaw, pitch, 1.0);
        float3 direction = view.forward * keyboard.axis(KeyCode.W, KeyCode.S)
            + view.right * keyboard.axis(KeyCode.D, KeyCode.A);
        if (dot(direction, direction) > 0.0)
            at += normalize(direction) * pace * (keyboard.shift ? sprint : 1.0) * dt;

        bool grounded = at.y >= -eyeHeight - 0.5;
        if (grounded && keyboard.held(KeyCode.Space))
            fall = -jumpSpeed;
        fall += gravity * dt;
        at.y += fall * dt;
        if (at.y >= -eyeHeight)
        {
            at.y = -eyeHeight;
            fall = 0.0;
        }
    }

    /// The first-person eye for a view `box` pixels big, `fov` radians tall.
    public Eye eye(float2 box, float fov = 1.1) => Eye(at, yaw, pitch, Eye.lens(box.y, fov));
};
