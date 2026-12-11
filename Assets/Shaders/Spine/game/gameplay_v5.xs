module game.gameplay_v5;
use engine.item;
import xanadu.art;

// Gameplay v5: the test bed for gameplay. For now a black square drifting around a white sky over a black floor.
// Nothing covers the whole target: the sky and the floor each draw over their own strip, and the square over a rect
// one pixel round itself that follows it. Places and sizes are 1920x1080 design pixels, made target pixels by the
// stage's scale.

/// Where the floor's top sits, and the square's side (design pixels).
const float FloorTop = 810.0;
const float Side = 100.0;

public tag GameplayV5Sky;
public tag GameplayV5Floor;

/// A thing moving on its own: its centre and velocity (design pixels, per second) and its side.
public component Drift {
    float2 at;
    float2 vel;
    float side;
}

/// Target pixels per design pixel.
float gameplayV5Scale() { return screenSize.y / 1080.0; }

/// One thread. The first frame makes the sky, the floor and the square; every frame the sky and floor take their
/// strips of the target at its current size.
system gameplay_v5_start
    once
{
    list uint state[4];   // 0 started, 1 sky id + 1, 2 floor id + 1
    if (state[0] == 0u) {
        let sky = spawn;
        add GameplayV5Sky to sky;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to sky;
        add Target(FinalFrame) to sky;
        add DrawOrder(0u) to sky;
        let floor = spawn;
        add GameplayV5Floor to floor;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to floor;
        add Target(FinalFrame) to floor;
        add DrawOrder(0u) to floor;
        let square = spawn;
        add Drift(at: float2(960.0, 400.0), vel: float2(420.0, 310.0), side: Side) to square;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to square;
        add Target(FinalFrame) to square;
        add DrawOrder(1u) to square;
        state[0] = 1u;
        state[1] = sky.id + 1u;
        state[2] = floor.id + 1u;
        return;
    }
    float top = FloorTop * gameplayV5Scale();
    at<DrawRect>(state[1] - 1u)->rect = float4(0.0, 0.0, screenSize.x, top);
    at<DrawRect>(state[2] - 1u)->rect = float4(0.0, top, screenSize.x, screenSize.y - top);
}

/// A thread a drifter: it moves, bounces off the screen's sides, its top and the floor, and its rect follows it.
system gameplay_v5_move
    after gameplay_v5_start
    each entity e (inout Drift d, inout DrawRect r)
{
    float half = d.side * 0.5;
    float2 lo = float2(half, half);
    float2 hi = float2(1920.0, FloorTop) - half;
    d.at += d.vel * dt;
    if (d.at.x < lo.x || d.at.x > hi.x) d.vel.x = -d.vel.x;
    if (d.at.y < lo.y || d.at.y > hi.y) d.vel.y = -d.vel.y;
    d.at = clamp(d.at, lo, hi);

    float k = gameplayV5Scale();
    float reach = half * k + 1.0;
    r.rect = float4(d.at * k - reach, float2(2.0 * reach, 2.0 * reach));
}

system gameplay_v5_sky
    each fragment px of entity e with GameplayV5Sky
{
    merge colours.white into e.target with blend mix;
}

system gameplay_v5_floor
    each fragment px of entity e with GameplayV5Floor
{
    merge colours.black into e.target with blend mix;
}

system gameplay_v5_square
    each fragment px of entity e (in Drift d)
{
    ItemInput i = itemInput(px);
    colour c = colours.transparent;
    c.paint(Box(float2(d.side * gameplayV5Scale())).filled(), colours.black);
    merge c into e.target with blend mix;
}
