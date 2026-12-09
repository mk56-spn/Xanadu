module game.swarm;
use engine.input;
use engine.sound;

// SWARM: a twin-stick arena survival game, all of it on the Spine, as a test of the GPU ECS. WASD or the arrows fly the
// ship, the pointer aims and it fires on its own, Space dashes (unhurt while it lasts), the right button lets off a
// nova. Foes pour in from the edges ever faster, in three kinds; each one killed drops a gem, and gems level the guns up.
// R starts again; after a death, so does a press of Space or a click.
//
// What it tests: thousands of entities spawned and despawned a frame from many systems at once (foes, bolts, sparks,
// gems), kinds as tags on shared components, a spatial grid built every frame in system lists with atomics, damage
// handed from one query to another through the grid, input from the host through engine.input, and a draw per entity.
//
// The game is played in a 1920x1080 field, letterboxed into the target. This file: what things are, the run, the grid
// and the ship; game/swarm_field.xs: bolts, foes, gems, sparks, the spawner and the draws. Looks:
// Fragments/game/swarm.frag.xs.
// Open it with ./run.sh shaders --open=Spine/Fragments/game/swarm.frag (click the preview to give it the keys).

public const float SwarmWidth = 1920.0;
public const float SwarmHeight = 1080.0;
public const float SwarmCellSize = 32.0;
public const uint SwarmColumns = 60u;
public const uint SwarmRows = 34u;
public const uint SwarmCells = 2040u;          // SwarmColumns * SwarmRows
public const uint SwarmPerCell = 16u;          // foes a cell holds; more than that in one cell go unseen for a frame
public const uint SwarmNoSlot = 0xFFFFFFFFu;
public const uint SwarmMostFoes = 6000u;

/// Foes a second at the start, and how many more each second after.
[Default(1.5)] uniform float spawnRate;
[Default(0.12)] uniform float spawnGrowth;
/// Every seed brings other foes from other places.
[Default(1)] uniform uint seed;

/// What a thing is: one tag a kind.
public tag SwarmHero;
public tag SwarmFoe;
public tag Grunt;
public tag Runner;
public tag Brute;
public tag Bolt;
public tag Spark;
public tag Gem;
public tag SwarmFloor;
public tag SwarmHud;

/// Where it is and how fast it goes (field units, a second).
public component Motion {
    float2 at;
    float2 vel;
}

/// How big it is round its middle (field units).
public component Radius {
    float r;
}

/// Its health now and at most, and seconds since it was last hurt.
public component Health {
    float hp;
    float most;
    float hurt;
}

/// How long it has been and how long it lasts (seconds).
public component Life {
    float age;
    float span;
}

public component Tint {
    float4 colour;
}

/// How fast it chases, what it does to what it touches (a foe: health a second; a bolt: health a hit), and what it is
/// worth (a foe: its gem; a gem: its experience).
public component Stats {
    float speed;
    float bite;
    float worth;
}

/// A foe's place in this frame's grid (SwarmNoSlot: none).
public component Bucket {
    uint slot;
}

/// The ship's guns and dash: where it aims (a direction), seconds until it fires and until the nova is ready, seconds
/// of dash left and until the next.
public component Pilot {
    float2 aim;
    float fire;
    float nova;
    float dash;
    float dashCool;
}

/// What the HUD shows: health and experience shares, level, whether dead; score, best, kills, seconds survived; the
/// pointer in the field, the dash's and the nova's readiness (0..1).
public component Hud {
    float4 bars;
    float4 counts;
    float4 aim;
}

uint swarmHash(uint a, uint b, uint c)
{
    uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA77u ^ (c + 0x165667B1u) * 0xC2B2AE3Du;
    h ^= h >> 15u; h *= 0x2C1B3C6Du; h ^= h >> 12u; h *= 0x297A2D39u; h ^= h >> 15u;
    return h;
}

/// A number in [0, 1) rolled from the seed, a thing and a salt.
public float swarmRoll(uint thing, uint salt) { return float(swarmHash(seed + 7u, thing, salt) & 0xFFFFFFu) / 16777216.0; }

/// The field in the target: its top-left corner (pixels) and pixels a field unit, letterboxed to keep 16:9.
public float3 swarmView()
{
    float k = min(screenSize.x / SwarmWidth, screenSize.y / SwarmHeight);
    return float3((screenSize - float2(SwarmWidth, SwarmHeight) * k) * 0.5, k);
}

public uint2 swarmCellAt(float2 at)
{
    int2 c = int2(floor(at / SwarmCellSize));
    return uint2(clamp(c, int2(0, 0), int2(int(SwarmColumns) - 1, int(SwarmRows) - 1)));
}

/// Experience the next level takes.
public float swarmNeed(uint level) { return 6.0 + float(level) * 5.0; }

// ── The run ─────────────────────────────────────────────────────────────────────────────────────────────────────────

/// One thread. The first frame makes the floor, the HUD and the ship. Then each frame: the clock and levels while
/// playing; after a death, a restart on R, Space or a click; R restarts any time. A restart clears the field: every
/// foe, bolt, gem and spark goes the frame after (phase 2).
system swarm_start
    after input_ingest, sound_begin
    once
{
    // 0 started, 1 ship id + 1, 2 floor id + 1, 3 HUD id + 1, 4 score, 5 experience, 6 level, 7 phase (0 playing,
    // 1 dead, 2 clearing), 8 best, 9 kills, 10 the ship's hurt this frame (hundredths), 11 foes alive this frame,
    // 12 spawns so far
    list uint state[16];
    list float clock[4];   // seconds survived, foes owed, seconds dead

    if (state[0] == 0u) {
        let floor = spawn;
        add SwarmFloor to floor;
        add DrawRect(rect: float4(0.0, 0.0, screenSize)) to floor;
        add Target(FinalFrame) to floor;
        add DrawOrder(0u) to floor;
        let hud = spawn;
        add SwarmHud to hud;
        add Hud() to hud;
        add DrawRect(rect: float4(0.0, 0.0, screenSize)) to hud;
        add Target(FinalFrame) to hud;
        add DrawOrder(9u) to hud;
        let ship = spawn;
        add SwarmHero to ship;
        add Motion(at: float2(SwarmWidth, SwarmHeight) * 0.5, vel: float2(0.0, 0.0)) to ship;
        add Radius(18.0) to ship;
        add Health(hp: 100.0, most: 100.0, hurt: 9.0) to ship;
        add Pilot(aim: float2(1.0, 0.0), fire: 0.0, nova: 0.0, dash: 0.0, dashCool: 0.0) to ship;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to ship;
        add Target(FinalFrame) to ship;
        add DrawOrder(5u) to ship;
        state[0] = 1u;
        state[1] = ship.id + 1u;
        state[2] = floor.id + 1u;
        state[3] = hud.id + 1u;
        state[6] = 1u;
        return;
    }

    state[11] = 0u;
    if (state[7] == 2u) state[7] = 0u;

    bool again = false;
    uint input = input_ingest.state[0];
    if (input != 0u && has<KeyBits>(input - 1u)) {
        KeyBits k = get<KeyBits>(input - 1u);
        again = keyPressed(k, KeyR);
        if (state[7] == 1u && clock[2] > 0.8)
            again = again || keyPressed(k, KeySpace) || (get<Pointer>(input - 1u).pressed & 1u) != 0u;
    }

    if (again) {
        uint ship = state[1] - 1u;
        state[4] = 0u; state[5] = 0u; state[6] = 1u; state[7] = 2u; state[9] = 0u; state[10] = 0u;
        clock[0] = 0.0; clock[1] = 0.0; clock[2] = 0.0;
        at<Motion>(ship)->at = float2(SwarmWidth, SwarmHeight) * 0.5;
        at<Motion>(ship)->vel = float2(0.0, 0.0);
        at<Health>(ship)->hp = at<Health>(ship)->most;
        at<Health>(ship)->hurt = 9.0;
        at<Pilot>(ship)->fire = 0.0;
        at<Pilot>(ship)->nova = 0.0;
        at<Pilot>(ship)->dash = 0.0;
        at<Pilot>(ship)->dashCool = 0.0;
        return;
    }

    if (state[7] == 1u) {
        clock[2] += dt;
        return;
    }

    clock[0] += dt;
    float xp = float(state[5]);
    while (xp >= swarmNeed(state[6])) {
        xp -= swarmNeed(state[6]);
        state[6]++;
        soundPlay(SoundSelect, 1.0, 1.8);
        Health* h = at<Health>(state[1] - 1u);
        h->hp = min(h->most, h->hp + 20.0);
    }
    state[5] = uint(xp);
}

// ── The grid ────────────────────────────────────────────────────────────────────────────────────────────────────────

/// A thread a cell: empty it.
system swarm_grid_clear
    after swarm_start
    each c < SwarmCells
{
    list uint fill[SwarmCells];
    fill[c] = 0u;
}

/// A thread a foe: counted, and filed in its cell with its place, size and id, its hits this frame zeroed.
system swarm_grid_fill
    after swarm_grid_clear
    each entity e (in Motion m, in Radius r, inout Bucket b) with SwarmFoe
{
    list float4 foes[32640];   // SwarmCells * SwarmPerCell: x, y, radius, id (as bits)
    list uint hits[32640];     // damage dealt to it this frame

    InterlockedAdd(swarm_start.state[11], 1u);
    uint2 cell = swarmCellAt(m.at);
    uint c = cell.y * SwarmColumns + cell.x;
    uint slot;
    InterlockedAdd(swarm_grid_clear.fill[c], 1u, slot);
    if (slot >= SwarmPerCell) {
        b.slot = SwarmNoSlot;
        return;
    }
    uint i = c * SwarmPerCell + slot;
    foes[i] = float4(m.at, r.r, asfloat(e.id));
    hits[i] = 0u;
    b.slot = i;
}

// ── The ship ────────────────────────────────────────────────────────────────────────────────────────────────────────

/// The ship: flown by the stick, dashing on Space, hurt by what touched it last frame, firing at the pointer on its own
/// (more bolts, faster, with each level) and letting off a ring of them on the right button.
system swarm_ship
    after swarm_grid_fill
    each entity e (inout Motion m, inout Health h, inout Pilot p, in Radius r) with SwarmHero
{
    h.hurt += dt;
    uint taken = swarm_start.state[10];
    swarm_start.state[10] = 0u;
    if (swarm_start.state[7] != 0u) {
        m.vel = float2(0.0, 0.0);
        return;
    }

    float2 stick = float2(0.0, 0.0);
    float2 pointer = m.at + p.aim;
    bool nova = false, dash = false;
    uint input = input_ingest.state[0];
    if (input != 0u && has<KeyBits>(input - 1u)) {
        KeyBits k = get<KeyBits>(input - 1u);
        Pointer ptr = get<Pointer>(input - 1u);
        float3 view = swarmView();
        stick = keyStick(k);
        pointer = (ptr.at - view.xy) / max(view.z, 1e-4);
        nova = (ptr.held & 2u) != 0u || keyHeld(k, KeyE);
        dash = keyPressed(k, KeySpace) || keyPressed(k, KeyLeftShift);
    }

    // Flying, and dashing.
    p.dash = max(p.dash - dt, 0.0);
    p.dashCool = max(p.dashCool - dt, 0.0);
    if (dash && p.dashCool <= 0.0) {
        float2 along = length(stick) > 0.1 ? normalize(stick) : (length(m.vel) > 1.0 ? normalize(m.vel) : normalize(p.aim));
        m.vel = along * 1700.0;
        soundPlay(SoundDown, 0.6, 1.4);
        p.dash = 0.16;
        p.dashCool = 0.9;
    }
    if (p.dash <= 0.0)
        m.vel += (stick * 460.0 - m.vel) * min(1.0, 14.0 * dt);
    m.at = clamp(m.at + m.vel * dt, float2(r.r, r.r), float2(SwarmWidth, SwarmHeight) - r.r);

    // Hurt, unless dashing; a little health back each second.
    if (taken > 0u && p.dash <= 0.0) {
        if (h.hurt > 0.25) soundPlay(SoundError, 0.5, 1.0);
        h.hp -= float(taken) * 0.01;
        h.hurt = 0.0;
    }
    h.hp = min(h.most, h.hp + 1.0 * dt);
    if (h.hp <= 0.0) {
        h.hp = 0.0;
        swarm_start.state[7] = 1u;
        swarm_start.state[8] = max(swarm_start.state[8], swarm_start.state[4]);
        soundPlay(SoundBack, 1.0, 0.5);
        return;
    }

    // Aim, and fire.
    float2 toPointer = pointer - m.at;
    if (length(toPointer) > 4.0) p.aim = normalize(toPointer);
    uint level = swarm_start.state[6];
    float bite = 10.0 + 2.5 * float(level);
    p.fire -= dt;
    if (p.fire <= 0.0) {
        p.fire = max(0.05, 0.2 - 0.012 * float(level));
        uint shots = 1u + min(level, 13u) / 2u;
        soundPlay(SoundTick, 0.3, 1.7 + 0.3 * swarmRoll(e.id ^ swarm_start.state[12], frameIndex));
        float turn = atan2(p.aim.y, p.aim.x);
        for (uint s = 0u; s < shots; s++) {
            float a = turn + (float(s) - 0.5 * float(shots - 1u)) * 0.09;
            float2 d = float2(cos(a), sin(a));
            let b = spawn;
            add Bolt to b;
            add Motion(at: m.at + d * r.r, vel: d * 1250.0 + m.vel * 0.3) to b;
            add Radius(6.0) to b;
            add Life(age: 0.0, span: 1.0) to b;
            add Stats(speed: 0.0, bite: bite, worth: 0.0) to b;
            add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to b;
            add Target(FinalFrame) to b;
            add DrawOrder(4u) to b;
        }
    }
    p.nova = max(p.nova - dt, 0.0);
    if (nova && p.nova <= 0.0) {
        p.nova = 4.0;
        soundPlay(SoundUp, 0.9, 0.7);
        uint ring = 20u + 2u * min(level, 20u);
        for (uint s = 0u; s < ring; s++) {
            float a = 6.2831853 * float(s) / float(ring);
            float2 d = float2(cos(a), sin(a));
            let b = spawn;
            add Bolt to b;
            add Motion(at: m.at + d * r.r, vel: d * 900.0) to b;
            add Radius(7.0) to b;
            add Life(age: 0.0, span: 0.8) to b;
            add Stats(speed: 0.0, bite: bite * 2.0, worth: 0.0) to b;
            add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to b;
            add Target(FinalFrame) to b;
            add DrawOrder(4u) to b;
        }
    }
}
