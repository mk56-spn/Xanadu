// The rules, one thread a frame: you walk, jump and shoot; the mobs hunt you and shoot back. Every shot, mob and blast
// carries a light, which is the point: the more that is flying, the more the deferred lighting has to do.
//
// Click the view to take the mouse (Escape lets go): the mouse looks, WASD walk, Space jumps, left button fires.
// With the mouse free, right-drag or the arrows look. N rolls a new map, B turns to the next biome.

static const uint Shots = 48;
static const uint Flashes = 16;
static const float Height = 56;
static const float EyeHeight = 48;
static const float Half = 16;
static const float3 Spawn = float3(0, 0, 1080);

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
    uint maps;              // how many new maps N has rolled
    uint biomeTurns;        // how many times B turned the biome
    uint playing;           // the map and biome (map * 8 + biome) the mobs were placed for
    float burning;          // 1 while lava burns you, fading
    uint engaged;           // 1 once you've taken the mouse: until then the mobs only circle
};

struct Shot
{
    float3 at;
    float life;             // seconds left; 0 is spent
    float3 velocity;
    uint from;              // Yours, Bolt (a drone's) or Orb (a turret's)
};

static const uint Bolt = 0, Yours = 1, Orb = 2;

struct Flash
{
    float3 at;
    float age;              // 0..1, 1 is over
    float3 colour;
    float size;
};

Stored<Player> player;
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

void fire(inout Player p, float3 at, float3 velocity, uint from)
{
    uint k = p.nextShot++ % Shots;
    Shot s = { at, from == Orb ? 3.5 : 2.5, velocity, from };
    shots[k] = s;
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

void walk(inout Player p, bool menuActive)
{
    // Looking: the held mouse, else right-drag, and the arrows (paused while the Arena Menu is open).
    if (!menuActive && !view[0].over(menuRect(16u)) && view[0].grabbed(Rect(float2(0), view[0].size)))
        hold.take();
    float2 moved = cursor.captured ? cursor.moved : (!menuActive && cursor.held(buttons.right) && !cursor.pressed(buttons.right)) ? cursor.at - p.cursor : float2(0);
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
    fire(p, from, eye.ahead * 1300 + p.velocity * 0.3, Yours);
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
            blast(p, s.at, s.from == Yours ? float3(1, 0.7, 0.3) : s.from == Orb ? float3(0.7, 0.3, 1) : float3(1, 0.2, 0.3), 1);
            s.life = 0;
        }
        else if (s.from == Yours)
        {
            if (hitMob(p, s.at))
                s.life = 0;
        }
        else if (distance(middleOf(p), s.at) < (s.from == Orb ? 36 : 30))
        {
            s.life = 0;
            hurtPlayer(p, s.from == Orb ? 12 : 9, s.velocity * 0.15);
            blast(p, s.at, float3(1, 0.15, 0.2), 0.8);
        }
        shots[k] = s;
    }
}

/// Rides whatever moving box the feet are on, and climbs out of one that rose into them.
void ride(inout Player p)
{
    float3 lo = p.at - float3(Half - 1, 1, Half - 1), hi = p.at + float3(Half - 1, 1, Half - 1);
    uint b = under(lo, hi);
    if (p.grounded != 0 && b < MostBoxes)
        p.at += boxes[b].moved;
    float3 bodyLo = p.at - float3(Half, Height, Half), bodyHi = p.at + float3(Half, -0.5, Half);
    if (overlaps(bodyLo, bodyHi))
    {
        float top = landing(bodyLo, bodyHi);
        if (p.at.y - top < 48)
            p.at.y = top;
    }
    // Magma burns hard; toxic sewer sludge corrodes if you wade in it.
    b = under(lo, hi);
    if (p.grounded != 0 && b < MostBoxes && (boxes[b].look == Magma || boxes[b].look == Sludge))
    {
        p.health -= (boxes[b].look == Magma ? 40 : 18) * dt;
        p.burning = 1;
        p.hurt = max(p.hurt, 0.4);
    }
}

void respawn(inout Player p)
{
    p.health = 100;
    p.at = Spawn;
    p.velocity = float3(0);
    p.yaw = PI;
    p.pitch = 0;
}

[Pass(1, groups: 1)]
void play(uint i)
{
    Player p = player;
    if (p.started == 0)
    {
        p.started = 1;
        p.cursor = cursor.at;
        p.playing = 0xFFFFFFFFu;
    }
    float step = min(dt, 0.05);
    dt = step;

    // A new map or biome (layout already built it this frame): start over on it.
    uint playing = mapSeed() * 8 + biomeNow();
    if (p.playing != playing)
    {
        p.playing = playing;
        respawn(p);
        for (uint k = 0; k < Mobs; k++)
            respawnMob(p, k);
        for (uint k = 0; k < Shots; k++)
            shots[k].life = 0;
    }
    // Picked up next frame, once layout has laid the new one out.
    if (cursor.captured)
        p.engaged = 1;
    armed = p.engaged != 0;
    bool menuActive = handleMenu(p);
    if (!menuActive)
    {
        if (keyboard.pressed(KeyCode.N))
            p.maps += 1;
        if (keyboard.pressed(KeyCode.B))
            p.biomeTurns += 1;
    }

    ride(p);
    walk(p, menuActive);
    if (!menuActive)
        shoot(p);
    fly(p);
    hunt(p);

    for (uint k = 0; k < Flashes; k++)
        flashes[k].age = min(flashes[k].age + dt * 1.6, 1);
    p.hurt = max(p.hurt - dt * 2, 0);
    p.burning = max(p.burning - dt * 3, 0);

    if (p.health <= 0 || p.at.y > 400)
    {
        p.deaths += 1;
        p.frags = 0;
        respawn(p);
    }
    player = p;
}
