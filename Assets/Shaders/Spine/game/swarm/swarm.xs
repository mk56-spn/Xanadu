module game.swarm.swarm;
use engine.input;
use engine.sound;
import xanadu.art;

// SWARM: a twin-stick arena survival game, all of it on the Spine, as a test of the GPU ECS. WASD or the arrows fly the
// ship, the pointer aims and it fires on its own, Space dashes (unhurt while it lasts), the right button lets off a
// nova. On a pad: the left stick flies, the right stick aims, A dashes, B or the right shoulder lets off a nova. Foes pour in from the edges ever faster, in three kinds; each one killed drops a gem, and gems level the guns up.
// R starts again; after a death, so does a press of Space or a click.
//
// What it tests: thousands of entities spawned and despawned a frame from many systems at once (foes, bolts, sparks,
// gems), kinds as tags on shared components, a spatial grid built every frame in system lists with atomics, damage
// handed from one query to another through the grid, input from the host through engine.input, and a draw per entity.
//
// The game is played in a 1920x1080 field, letterboxed into the target. This file: what things are and the run. The
// rest of game/swarm/: the grid, the ship, bolts, foes, gems, sparks, the spawner, each thing's draw rect, the floor
// and the HUD, each with its look. play.xs uses them all: open it with ./run.sh shaders --open=Spine/game/swarm/play
// (click the preview to give it the keys).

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

/// What the player does: an action a bit (engine.input). The keys, buttons and pad for each are rows of the binds file
/// (Assets/ShaderData/game/swarm/binds.xsd), a Bind entity each: the stick from WASD, the arrows and the left stick,
/// the second stick (aim) from the right stick, dash on Space, Left Shift or A, nova on E, the right button, B or the
/// right shoulder, restart on R or Start, again (after a death) on Space, a click or A.
public const uint SwarmDash = 0u;
public const uint SwarmNova = 1u;
public const uint SwarmRestart = 2u;
public const uint SwarmAgain = 3u;

pool Buffer swarmBinds[1] { type: Bind, rows: 32, file: "game/swarm/binds" };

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
    after input_actions, sound_begin
    once
{
    // 0 started, 1 ship id + 1, 2 floor id + 1, 3 HUD id + 1, 4 score, 5 experience, 6 level, 7 phase (0 playing,
    // 1 dead, 2 clearing), 8 best, 9 kills, 10 the ship's hurt this frame (hundredths), 11 foes alive this frame,
    // 12 spawns so far
    list uint state[16];
    list float clock[4];   // seconds survived, foes owed, seconds dead

    if (state[0] == 0u) {
        for (uint i = 0u; i < swarmBinds.rows; i++) {
            Bind row = swarmBinds[i];
            if (!bindWorks(row)) continue;
            let bind = spawn;
            add Bind(action: row.action, key: row.key, buttons: row.buttons, push: row.push, padButtons: row.padButtons, padAxis: row.padAxis) to bind;
        }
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
    if (input != 0u && has<Actions>(input - 1u)) {
        Actions a = get<Actions>(input - 1u);
        again = actionPressed(a, SwarmRestart);
        if (state[7] == 1u && clock[2] > 0.8)
            again = again || actionPressed(a, SwarmAgain);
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

static const float SwarmGlow = 0.55;

/// The field point under this pixel.
float2 swarmField(SpineFragmentInput px)
{
    float3 view = swarmView();
    return (px.screenUv * screenSize - view.xy) / view.z;
}
