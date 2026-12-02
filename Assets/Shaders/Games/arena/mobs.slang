// What hunts you, four kinds, all keeping time with the music:
//
//   drones   hover round you and fire on their beat;
//   hoppers  leap at you on every other beat and bite when they land on you;
//   turrets  sit on the map's tops and loose a three-shot fan on every bar;
//   bombers  dive straight at you and burst, quick and frail; their glow beats.
//
// Every mob carries a light and is drawn as a hull round it, so a fight is also a light show.

static const uint Mobs = 12;
static const uint Drone = 0, Hopper = 1, Turret = 2, Bomber = 3;

struct Mob
{
    float3 at;
    float hp;
    float3 velocity;
    float reload;           // seconds before it may strike again
    float respawn;          // seconds before a dead one comes back
    uint alive;
    uint kind;
    float hue;
    float3 home;            // a turret's perch
    float beatSeen;         // the last whole beat it acted on
};

[Size(Mobs)] List<Mob> mobs;

/// Whether they strike yet: not before you've taken the mouse.
static bool armed = false;

/// Which kind slot `k` holds: four drones, four hoppers, two turrets and two bombers.
uint kindOf(uint k) => uint[6](Drone, Hopper, Drone, Bomber, Hopper, Turret)[k % 6];

/// How big each kind is, how many hits it takes, and its hull's stretch (x, y, z).
float sizeOf(uint kind) => float4(22, 18, 26, 13)[kind];
float toughness(uint kind) => float4(3, 4, 8, 1)[kind];
float3 stretchOf(uint kind) => float3[4](float3(1), float3(1.25, 0.7, 1.25), float3(0.9, 1.5, 0.9), float3(1))[kind];

/// The hue each kind glows: drones pink-red, hoppers acid green, turrets violet, bombers orange.
float hueOf(uint kind) => float4(0.98, 0.38, 0.8, 0.12)[kind];

/// A ledge, block or column top to perch a turret on: any box past the walls that isn't moving.
float3 perch(inout Player p)
{
    for (uint tries = 0; tries < 8; tries++)
    {
        uint b = FirstPiece + uint(roll(p) * float(MostBoxes - FirstPiece));
        Slab box = boxes[b];
        if (box.look != Gone && box.moves == 0 && box.look != Bark && box.lo.y > -300)
            return float3((box.lo.x + box.hi.x) * 0.5, box.lo.y - sizeOf(Turret) * 1.5, (box.lo.z + box.hi.z) * 0.5);
    }
    return float3(0, -sizeOf(Turret) * 1.5 - 80, 0);
}

void respawnMob(inout Player p, uint k)
{
    Mob m;
    m.kind = kindOf(k);
    float a = roll(p) * TAU;
    float2 ring = float2(cos(a), sin(a));
    m.at = m.kind == Drone ? float3(ring.x * 560, -220 - roll(p) * 120, ring.y * 560)
        : m.kind == Hopper ? float3(ring.x * 480, -200, ring.y * 480)
        : m.kind == Bomber ? float3(ring.x * 650, -340, ring.y * 650)
        : perch(p);
    m.home = m.at;
    m.velocity = float3(0);
    m.hp = toughness(m.kind);
    m.reload = 1;
    m.respawn = 0;
    m.alive = 1;
    m.hue = hueOf(m.kind) + (roll(p) - 0.5) * 0.06;
    m.beatSeen = floor(beat);
    mobs[k] = m;
}

void hurtPlayer(inout Player p, float amount, float3 push)
{
    p.health -= amount;
    p.hurt = 1;
    p.velocity += push;
}

/// Shot at `at` hitting a mob: true when one was there.
bool hitMob(inout Player p, float3 at)
{
    for (uint k = 0; k < Mobs; k++)
    {
        Mob m = mobs[k];
        if (m.alive == 0 || distance(m.at, at) > sizeOf(m.kind) * 1.2 + 8)
            continue;
        m.hp -= 1;
        blast(p, at, float3(1, 0.8, 0.4), 0.7);
        if (m.hp <= 0)
        {
            m.alive = 0;
            m.respawn = 2.5 + roll(p) * 2;
            p.frags += 1;
            blast(p, m.at, colours.oklch(0.75, 0.2, frac(m.hue)).rgb * 1.2, m.kind == Turret ? 3 : 2.2);
        }
        mobs[k] = m;
        return true;
    }
    return false;
}

void droneStep(inout Player p, inout Mob d, uint k, float3 eye, bool onBeat)
{
    float phase = time * 0.6 + k * 1.7;
    float3 goal = eye + float3(sin(phase) * 260, -110 + sin(phase * 1.3) * 60, cos(phase * 0.8) * 260);
    d.velocity += normalize(goal - d.at + 1e-3) * 420 * dt;
    float speed = length(d.velocity);
    if (speed > 240)
        d.velocity *= 240 / speed;
    d.at = pushedOut(d.at + d.velocity * dt, 26);
    // Each drone keeps its own beat of four.
    if (armed && onBeat && uint(floor(beat) + k) % 4 == 0 && distance(d.at, eye) < 1300)
    {
        float3 aim = eye + float3(0, 8, 0) + p.velocity * 0.25 - d.at;
        fire(p, d.at + normalize(aim) * 30, normalize(aim) * 560, 0);
    }
}

void hopperStep(inout Player p, inout Mob h, uint k, float3 eye, bool onBeat)
{
    h.velocity.y = min(h.velocity.y + 1500 * dt, 1400);
    float3 wanted = h.at + h.velocity * dt;
    float r = sizeOf(Hopper);
    h.at = pushedOut(wanted, r);
    bool grounded = h.at.y < wanted.y - 0.01;
    if (grounded)
    {
        h.velocity.y = 0;
        h.velocity.xz *= exp(-10 * dt);
    }
    // Leaps on every other beat, the pairs taking turns.
    if (grounded && onBeat && uint(floor(beat) + k) % 2 == 0)
    {
        // Until you're in, they roam a ring of their own.
        float3 goal = armed ? eye : float3(sin(time * 0.3 + k) * 520, 0, cos(time * 0.3 + k) * 520);
        float3 to = goal - h.at;
        float2 flat = normalize(to.xz + 1e-3);
        h.velocity = float3(flat.x * 300, -440 - roll(p) * 120, flat.y * 300);
    }
    if (armed && h.reload <= 0 && distance(h.at, middleOf(p)) < r + 26)
    {
        h.reload = 0.6;
        float2 away = normalize(middleOf(p).xz - h.at.xz + 1e-3);
        hurtPlayer(p, 14, float3(away.x * 380, -220, away.y * 380));
        h.velocity = float3(-away.x * 200, -260, -away.y * 200);
        blast(p, h.at, float3(0.6, 1, 0.3), 0.6);
    }
}

void turretStep(inout Player p, inout Mob t, uint k, float3 eye, bool onBeat)
{
    t.at = t.home + float3(0, sin(time * 3 + k) * 3, 0);
    // A fan of three on each bar, the two turrets a half bar apart.
    if (armed && onBeat && uint(floor(beat) + k * 2) % 4 == 0 && distance(t.at, eye) < 1500)
    {
        float3 aim = normalize(eye + float3(0, 6, 0) - t.at);
        float3 side = normalize(cross(aim, float3(0, 1, 0)) + 1e-4);
        for (int s = -1; s <= 1; s++)
        {
            float3 way = normalize(aim + side * s * 0.12);
            fire(p, t.at + way * 34, way * 430, 2);
        }
    }
}

void bomberStep(inout Player p, inout Mob b, uint k, float3 eye)
{
    float3 to = middleOf(p) - b.at;
    if (!armed)
        to = float3(sin(time * 0.7 + k) * 500, -300, cos(time * 0.5 + k) * 500) - b.at;
    b.velocity += normalize(to + 1e-3) * 700 * dt;
    float speed = length(b.velocity);
    if (speed > 330)
        b.velocity *= 330 / speed;
    b.at = pushedOut(b.at + b.velocity * dt, 16);
    if (armed && length(to) < 44)
    {
        float2 away = normalize(-to.xz + 1e-3);
        hurtPlayer(p, 26, float3(away.x * 500, -320, away.y * 500));
        b.alive = 0;
        b.respawn = 3 + roll(p) * 3;
        blast(p, b.at, float3(1, 0.55, 0.15), 3);
    }
}

void hunt(inout Player p)
{
    float3 eye = p.at - float3(0, EyeHeight, 0);
    bool onBeat = false;
    for (uint k = 0; k < Mobs; k++)
    {
        Mob m = mobs[k];
        if (m.alive == 0)
        {
            m.respawn -= dt;
            mobs[k] = m;
            if (m.respawn <= 0)
                respawnMob(p, k);
            continue;
        }
        // A beat it hasn't acted on yet; the clock jumping back counts too.
        onBeat = floor(beat) != m.beatSeen;
        m.beatSeen = floor(beat);
        m.reload -= dt;
        switch (m.kind)
        {
            case Drone: droneStep(p, m, k, eye, onBeat); break;
            case Hopper: hopperStep(p, m, k, eye, onBeat); break;
            case Turret: turretStep(p, m, k, eye, onBeat); break;
            default: bomberStep(p, m, k, eye); break;
        }
        m.at = clamp(m.at, float3(-Inside + 30, Ceiling + 30, -Inside + 30), float3(Inside - 30, -10, Inside - 30));
        mobs[k] = m;
    }
}
