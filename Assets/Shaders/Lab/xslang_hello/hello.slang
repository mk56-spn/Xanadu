// xslang
// A hundred balls bouncing round the screen: the whole program (Docs/xslang/README.md).
// Every line is your function over rows, or a named piece of hardware. Nothing happens off the page.

// ─── Data: what exists ──────────────────────────────────────────────────────

component Position { float2 at; }        // a column: one float2 per entity
component Velocity { float2 v; }         // another column
component Colour   { float3 rgb; }
tag Ball;                                // one bit per entity

resource Frame frame;                    // time, dt, size: the host writes it each frame
image screen : float4 = window;          // the picture: the one thing the host hands us

// ─── Across the line: what the CPU, the I/O processor, sends in and takes out ─

inbox Key { uint code; uint down; float at; }         // a row for each key pressed or let go this frame
outbox Bounce { uint ball; float speed; float at; }   // a row for each wall hit: what would make a sound

const float SIZE = 48;                   // a ball's width, pixels
const uint BALLS = 100;

// ─── When: groups run in this order ─────────────────────────────────────────

group Init once;                         // the first frame only
group Input;                             // every frame: what the keys did
group Sim;                               // every frame
group Draw after Sim;                    // every frame, after Sim

// ─── Init: make the balls ───────────────────────────────────────────────────

// Your function, once per ball to make, all at once (a thread each).
system makeBalls in Init
    each i < BALLS
{
    Entity e = spawn Ball;                                   // waits for the end of Init
    if (e is none)
        return;
    add Position(hash2(i) * frame.size) to e;
    add Velocity((hash2(i + 100) - 0.5) * 600) to e;
    add Colour(0.35 + 0.65 * hash3(i + 200)) to e;
}

// ─── Input: a key press throws in ten more ──────────────────────────────────

// Your function, once per Key row the host wrote this frame.
system press in Input
    each Key k
{
    if (k.down == 0)
        return;
    uint seed = k.code * 7919 + uint(k.at * 1000);
    float2 from = hash2(seed) * frame.size;
    for (uint n = 0; n < 10; n++)
    {
        Entity e = spawn Ball;
        if (e is none)
            return;
        add Position(from) to e;
        add Velocity((hash2(seed + n * 3 + 1) - 0.5) * 900) to e;
        add Colour(0.35 + 0.65 * hash3(seed + n * 5 + 2)) to e;
    }
}

// ─── Sim: move them ─────────────────────────────────────────────────────────

// Your function, once per ball: it reads and writes the ball's own columns.
system move in Sim
    each entity e (inout Position p, inout Velocity v) with Ball
{
    p.at += v.v * frame.dt;
    bool hit = false;
    if (p.at.x < 0 || p.at.x > frame.size.x) { v.v.x = -v.v.x; hit = true; }
    if (p.at.y < 0 || p.at.y > frame.size.y) { v.v.y = -v.v.y; hit = true; }
    p.at = clamp(p.at, float2(0, 0), frame.size);
    if (hit)
        emit Bounce(e, length(v.v), frame.time);       // appended; the host reads it back frames later
}

// ─── Draw: put them on screen ───────────────────────────────────────────────

// Your function, once per pixel of the screen: the background.
system clear in Draw
    each pixel px in screen
{
    float2 uv = float2(px.xy) / frame.size;
    px.value = float4(0.04, 0.05, 0.09 + 0.06 * uv.y, 1);
}

// What a corner carries. `position` is what the rasterizer needs;
// everything else is blended across the triangle for you.
struct Corner
{
    float4 position;    // where the corner lands: -1..1 across the screen
    float2 uv;          // 0..1 across the ball's square
}

float4 toScreen(float2 px, float2 size)
{
    return float4(px.x / size.x * 2 - 1, 1 - px.y / size.y * 2, 0, 1);
}

// Your function, once per ball. Inside it, the whole pipeline with nothing hidden.
system drawBalls in Draw after clear
    each entity e (in Position p, in Colour c) with Ball
{
    // ① YOUR FUNCTION, once per corner (4 a ball, all at once): "the vertex shader".
    Corner corner(uint k)
    {
        float2 u = float2(k & 1, k >> 1);                     // (0,0) (1,0) (0,1) (1,1)
        Corner made;
        made.position = toScreen(p.at + (u - 0.5) * SIZE, frame.size);
        made.uv = u;
        return made;
    }

    // ② HARDWARE, the rasterizer: 4 corners as a strip are 2 triangles. It finds every pixel
    //    they cover and makes one fragment row a pixel: a Corner blended across its triangle.
    raster 4 corners of corner as strip

    // ③ YOUR FUNCTION, once per fragment row: "the fragment shader".
    each fragment Corner f
    {
        float d = length(f.uv - 0.5) * 2;
        if (d > 1)
            discard;                                          // outside the circle: no row
        float rim = smoothstep(1, 0.8, d);

        // ④ HARDWARE, the merger: lays it over the screen, in draw order.
        merge float4(c.rgb * (0.6 + 0.4 * (1 - d)), rim) into screen;
    }
}
