// The fight, as the arena had it: you shoot, and at night the creatures come out of the dark and hunt you. Every
// shot, creature and blast carries a light, so a fight at night lights the fields up round you.

static const uint Shots = 48;
static const uint Flashes = 16;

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

[Size(Shots)] List<Shot> shots;
[Size(Flashes)] List<Flash> flashes;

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

void shoot(inout Player p)
{
    p.cooldown -= dt;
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
        if (solidAt(s.at) || s.life <= 0)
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

void playFight(inout Player p, bool menuActive)
{
    armed = p.engaged != 0 && lampsLit() > 0.5;
    if (!menuActive)
        shoot(p);
    fly(p);
    hunt(p);
    for (uint k = 0; k < Flashes; k++)
        flashes[k].age = min(flashes[k].age + dt * 1.6, 1);
}
