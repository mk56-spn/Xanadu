// The rules, one thread a frame: you walk, jump and shoot; drones hunt you and shoot back. Every shot, drone and blast
// carries a light, which is the point: the more that is flying, the more the deferred lighting has to do.
//
// Click the view to take the mouse (Escape lets go): the mouse looks, WASD walk, Space jumps, left button fires.
// With the mouse free, right-drag or the arrows look.

static const uint Drones = 8;
static const uint Shots = 48;
static const uint Flashes = 16;
static const float Height = 56;
static const float EyeHeight = 48;
static const float Half = 16;
static const float3 Spawn = float3(0, 0, 620);

struct Player
{
    float3 at;              // feet
    float yaw;
    float3 velocity;
    float pitch;
    float2 cursor;          // last frame's pointer
    float cooldown;
    float health;
    uint frags;
    uint deaths;
    uint grounded;
    uint started;
    float hurt;             // 1 when hit, fading
    uint nextShot;
    uint nextFlash;
    uint rolls;
};

struct Drone
{
    float3 at;
    float hp;
    float3 velocity;
    float reload;
    float respawn;
    uint alive;
    float hue;
    float pad;
};

struct Shot
{
    float3 at;
    float life;             // seconds left; 0 is spent
    float3 velocity;
    uint mine;
};

struct Flash
{
    float3 at;
    float age;              // 0..1, 1 is over
    float3 colour;
    float size;
};

Stored<Player> player;
[Size(Drones)] List<Drone> drones;
[Size(Shots)] List<Shot> shots;
[Size(Flashes)] List<Flash> flashes;
[Reported] Stored<PointerHold> hold;
[Screen(1920, 1080)] List<Screen> view;

/// The player's eye on a box `box` pixels in size.
Eye eyeOn(float2 box)
{
    Player p = player;
    return Eye(p.at - float3(0, EyeHeight, 0), p.yaw, p.pitch, Eye.lens(box.y, 1.2));
}

float3 middleOf(Player p) => p.at - float3(0, Height * 0.5, 0);

float roll(inout Player p) => random(float3(float(p.rolls++), time, 7.31));

void blast(inout Player p, float3 at, float3 colour, float size)
{
    uint k = p.nextFlash++ % Flashes;
    Flash f = { at, 0, colour, size };
    flashes[k] = f;
}

void fire(inout Player p, float3 at, float3 velocity, uint mine)
{
    uint k = p.nextShot++ % Shots;
    Shot s = { at, 2.5, velocity, mine };
    shots[k] = s;
}

void respawnDrone(inout Player p, uint k)
{
    Drone d;
    float a = roll(p) * TAU;
    d.at = float3(cos(a) * 560, -220 - roll(p) * 120, sin(a) * 560);
    d.velocity = float3(0);
    d.hp = 3;
    d.reload = 1.5 + roll(p) * 2;
    d.respawn = 0;
    d.alive = 1;
    d.hue = 0.95 + roll(p) * 0.12;
    d.pad = 0;
    drones[k] = d;
}

/// Moves the feet by `step` along one axis, stepping up onto ledges no taller than a stair.
float3 slide(float3 at, float3 step, bool grounded, out bool blocked)
{
    float3 to = at + step;
    float3 size = float3(Half, Height, Half);
    blocked = overlaps(to - float3(size.x, size.y, size.z), to + float3(size.x, 0, size.z));
    if (!blocked)
        return to;
    float3 up = to - float3(0, 26, 0);
    if (grounded && !overlaps(up - float3(size.x, size.y, size.z), up + float3(size.x, 0, size.z)))
    {
        blocked = false;
        return up;
    }
    return at;
}

void walk(inout Player p)
{
    // Looking: the held mouse, else right-drag, and the arrows.
    if (view[0].grabbed(Rect(float2(0), view[0].size)))
        hold.take();
    if (keyboard.pressed(KeyCode.Escape))
        hold.release();
    float2 moved = cursor.captured ? cursor.moved : cursor.held(buttons.right) && !cursor.pressed(buttons.right) ? cursor.at - p.cursor : float2(0);
    p.yaw += moved.x * 0.0025;
    p.pitch += moved.y * 0.0025;
    p.cursor = cursor.at;
    p.yaw += ((keyboard.held(KeyCode.Right) ? 1 : 0) - (keyboard.held(KeyCode.Left) ? 1 : 0)) * 2.4 * dt;
    p.pitch += ((keyboard.held(KeyCode.Down) ? 1 : 0) - (keyboard.held(KeyCode.Up) ? 1 : 0)) * 1.6 * dt;
    p.pitch = clamp(p.pitch, -1.4, 1.4);

    // Walking: quick on the ground, a little steering in the air.
    Eye eye = eyeOn(float2(1));
    eye.yaw = p.yaw;
    float ahead = (keyboard.held(KeyCode.W) ? 1 : 0) - (keyboard.held(KeyCode.S) ? 1 : 0);
    float side = (keyboard.held(KeyCode.D) ? 1 : 0) - (keyboard.held(KeyCode.A) ? 1 : 0);
    float3 wish = eye.forward * ahead + eye.right * side;
    wish = dot(wish, wish) > 0 ? normalize(wish) * 340 : float3(0);
    float grip = p.grounded != 0 ? 12 : 2;
    p.velocity.xz = lerp(p.velocity.xz, wish.xz, 1 - exp(-grip * dt));

    if (p.grounded != 0 && keyboard.held(KeyCode.Space))
        p.velocity.y = -470;
    p.velocity.y = min(p.velocity.y + 1500 * dt, 1400);

    bool blocked;
    p.at = slide(p.at, float3(p.velocity.x * dt, 0, 0), p.grounded != 0, blocked);
    if (blocked)
        p.velocity.x = 0;
    p.at = slide(p.at, float3(0, 0, p.velocity.z * dt), p.grounded != 0, blocked);
    if (blocked)
        p.velocity.z = 0;

    float3 to = p.at + float3(0, p.velocity.y * dt, 0);
    float3 lo = to - float3(Half, Height, Half), hi = to + float3(Half, 0, Half);
    if (overlaps(lo, hi))
    {
        to.y = p.velocity.y > 0 ? landing(lo, hi) : bump(lo, hi) + Height;
        p.velocity.y = 0;
    }
    p.at = to;
    p.grounded = overlaps(p.at - float3(Half - 1, 1, Half - 1), p.at + float3(Half - 1, 1, Half - 1)) ? 1 : 0;
}

void shoot(inout Player p)
{
    p.cooldown -= dt;
    // The click that takes the mouse doesn't fire.
    if (!cursor.captured || !cursor.held(buttons.left) || p.cooldown > 0)
        return;
    p.cooldown = 0.14;
    Eye eye = eyeOn(float2(1));
    float3 from = eye.position + eye.right * 10 + float3(0, 8, 0) + eye.ahead * 16;
    fire(p, from, eye.ahead * 1300 + p.velocity * 0.3, 1);
}

void fly(inout Player p)
{
    for (uint k = 0; k < Shots; k++)
    {
        Shot s = shots[k];
        if (s.life <= 0)
            continue;
        s.life -= dt;
        s.at += s.velocity * dt;
        if (solid(s.at) || s.life <= 0)
        {
            blast(p, s.at, s.mine != 0 ? float3(1, 0.7, 0.3) : float3(1, 0.2, 0.3), 1);
            s.life = 0;
        }
        else if (s.mine != 0)
        {
            for (uint d = 0; d < Drones; d++)
            {
                Drone drone = drones[d];
                if (drone.alive == 0 || distance(drone.at, s.at) > 30)
                    continue;
                s.life = 0;
                drone.hp -= 1;
                blast(p, s.at, float3(1, 0.8, 0.4), 0.7);
                if (drone.hp <= 0)
                {
                    drone.alive = 0;
                    drone.respawn = 2.5;
                    p.frags += 1;
                    blast(p, drone.at, float3(1, 0.45, 0.15), 2.2);
                }
                drones[d] = drone;
                break;
            }
        }
        else if (distance(middleOf(p), s.at) < 30)
        {
            s.life = 0;
            p.health -= 9;
            p.hurt = 1;
            blast(p, s.at, float3(1, 0.15, 0.2), 0.8);
        }
        shots[k] = s;
    }
}

void hunt(inout Player p)
{
    float3 eye = p.at - float3(0, EyeHeight, 0);
    for (uint k = 0; k < Drones; k++)
    {
        Drone d = drones[k];
        if (d.alive == 0)
        {
            d.respawn -= dt;
            drones[k] = d;
            if (d.respawn <= 0)
                respawnDrone(p, k);
            continue;
        }
        float phase = time * 0.6 + k * 1.7;
        float3 goal = eye + float3(sin(phase) * 260, -110 + sin(phase * 1.3) * 60, cos(phase * 0.8) * 260);
        d.velocity += normalize(goal - d.at + 1e-3) * 420 * dt;
        float speed = length(d.velocity);
        if (speed > 240)
            d.velocity *= 240 / speed;
        d.at = pushedOut(d.at + d.velocity * dt, 26);
        d.at = clamp(d.at, float3(-Inside + 30, Ceiling + 30, -Inside + 30), float3(Inside - 30, -30, Inside - 30));

        d.reload -= dt;
        if (d.reload <= 0 && distance(d.at, eye) < 1300)
        {
            d.reload = 1.6 + roll(p) * 1.8;
            float3 aim = eye - float3(0, -8, 0) + p.velocity * 0.25 - d.at;
            fire(p, d.at + normalize(aim) * 30, normalize(aim) * 560, 0);
        }
        drones[k] = d;
    }
}

[Pass(1, groups: 1)]
void play(uint i)
{
    Player p = player;
    if (p.started == 0)
    {
        p.started = 1;
        p.at = Spawn;
        p.yaw = PI;
        p.health = 100;
        p.cursor = cursor.at;
        for (uint k = 0; k < Drones; k++)
            respawnDrone(p, k);
    }
    float step = min(dt, 0.05);
    dt = step;

    walk(p);
    shoot(p);
    fly(p);
    hunt(p);

    for (uint k = 0; k < Flashes; k++)
        flashes[k].age = min(flashes[k].age + dt * 1.6, 1);
    p.hurt = max(p.hurt - dt * 2, 0);

    if (p.health <= 0 || p.at.y > 400)
    {
        p.deaths += 1;
        p.frags = 0;
        p.health = 100;
        p.at = Spawn;
        p.velocity = float3(0);
        p.yaw = PI;
        p.pitch = 0;
    }
    player = p;
}
