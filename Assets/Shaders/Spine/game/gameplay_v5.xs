module game.gameplay_v5;
use engine.item;
use engine.sound;
use engine.input;
import xanadu.art;

// Gameplay v5 isolation test:
//   - Empty stage, no platforms, no directional input, no death.
//   - Character hovers cleanly in the center of the screen (detached Worldless orbs + 3 retracted 2-bone IK arms).
//   - Free-floating notes spawn around the character synced to 夏のミラージュ (124 BPM); hitting S / Space / D
//     whips the matching 2-bone IK arm out to the note on impact, then retracts cleanly.
//
// Controls (click preview to focus, R to restart):
//   Actions (3): S = Arm 0 (Cyan), Space = Arm 1 (Gold), D = Arm 2 (Magenta)

// The song comes from data: Assets/ShaderData/game/song.xsd names it in the song catalog.
pool Buffer songPickV5[1] { type: MusicTrack, rows: 1, file: "game/song" };

[Default(124.0)] uniform float bpm;
[Default(0.20)] uniform float audioOffset;
[Default(1.55)] uniform float zoom;

const float V5DesignHeight = 1080.0;
const float V5MusicVolume = 0.80;
const float HitWindow = 0.16;
const float ApproachTime = 1.05;

const uint ActArm0 = 0u;
const uint ActArm1 = 1u;
const uint ActArm2 = 2u;
const uint V5ActRestart = 3u;

public tag V5Backdrop;
public tag V5NoteTag;
public tag V5PlayerTag;

/// A free-floating note around the hovering character.
public component V5Note {
    float2 at;       // world position relative to stage center (0, 0)
    float hitBeat;
    uint arm;        // 0 = S (Cyan), 1 = Space (Gold), 2 = D (Magenta)
    uint state;      // 0 = live, 1 = hit, 2 = missed
    float pop;       // 0..1 hit/miss fade
}

/// Hovering character state (no directional movement yet).
public component V5Player {
    float2 at;
    float hoverPhase;
    float4 armFlash;   // xyz = per-arm hit flash (0..1)
    float2 armTarget0;
    float2 armTarget1;
    float2 armTarget2;
    uint hits;
    uint misses;
}

float v5Scale() { return (screenSize.y / V5DesignHeight) * max(zoom, 0.5); }

float2 worldToScreen(float2 worldPos)
{
    return screenSize * 0.5 + worldPos * v5Scale();
}

colour armColour(uint idx)
{
    if (idx == 0u) return colour(0.24, 0.92, 1.00); // S: Cyan
    if (idx == 1u) return colour(1.00, 0.80, 0.24); // Space: Gold
    return colour(0.98, 0.34, 0.74);                // D: Magenta
}

/// Analytical 2-bone IK elbow joint from `root` to `target` with bone lengths `l1`, `l2`.
float2 solve2BoneIk(float2 root, float2 target, float l1, float l2, float bendSign)
{
    float2 delta = target - root;
    float d = max(length(delta), 1e-4);
    float maxReach = max(l1 + l2 - 0.5, 1e-3);
    float minReach = abs(l1 - l2) + 0.5;
    float clamped = clamp(d, minReach, maxReach);
    float2 dir = delta / d;
    float2 perp = float2(-dir.y, dir.x);
    float cosA = clamp((l1 * l1 + clamped * clamped - l2 * l2) / max(2.0 * l1 * clamped, 1e-4), -1.0, 1.0);
    float sinA = sqrt(max(0.0, 1.0 - cosA * cosA));
    return root + dir * (l1 * cosA) + perp * (bendSign * l1 * sinA);
}

/// One thread: spawns empty stage, hovering player, chill notes around center, and 3 action binds.
system gameplay_v5_start
    after sound_begin
    once
{
    list uint state[4];  // 0 started, 1 bg+1, 2 player+1, 3 resetFlag
    list float clock[2]; // 0 songTime: the music's own clock

    if (state[0] == 0u) {
        let bg = spawn;
        add V5Backdrop to bg;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to bg;
        add Target(FinalFrame) to bg;
        add DrawOrder(0u) to bg;

        // Spawn 48 chill notes floating in clean arcs around the hovering character (beats 4..92).
        for (uint i = 0u; i < 48u; i++) {
            // Beats 4..60 every 2 beats, then beats 62..92 every 1 beat.
            float b = i < 29u ? (4.0 + float(i) * 2.0) : (62.0 + float(i - 29u) * 1.0);
            uint arm = i % 3u;
            // Place notes in a readable semi-circle/halo around the character (radius ~170..230).
            float baseAng = arm == 0u ? -2.35 : (arm == 1u ? -1.57 : -0.78);
            float jitter = sin(float(i) * 1.35) * 0.35;
            float ang = baseAng + jitter;
            float rad = 185.0 + cos(float(i) * 0.9) * 35.0;
            float2 pos = float2(cos(ang), sin(ang)) * rad;

            let n = spawn;
            add V5NoteTag to n;
            add V5Note(at: pos, hitBeat: b, arm: arm, state: 0u, pop: 0.0) to n;
            add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to n;
            add Target(FinalFrame) to n;
            add DrawOrder(1u) to n;
        }

        let player = spawn;
        add V5PlayerTag to player;
        add V5Player(
            at: float2(0.0, 0.0),
            hoverPhase: 0.0,
            armFlash: float4(0.0, 0.0, 0.0, 0.0),
            armTarget0: float2(0.0, 0.0),
            armTarget1: float2(0.0, 0.0),
            armTarget2: float2(0.0, 0.0),
            hits: 0u,
            misses: 0u
        ) to player;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to player;
        add Target(FinalFrame) to player;
        add DrawOrder(2u) to player;

        let b0 = spawn; add Bind(action: ActArm0, key: KeyS) to b0;
        let b1 = spawn; add Bind(action: ActArm1, key: KeySpace) to b1;
        let b2 = spawn; add Bind(action: ActArm2, key: KeyD) to b2;
        let b3 = spawn; add Bind(action: V5ActRestart, key: KeyR) to b3;

        musicPlaySong(songPickV5[0], V5MusicVolume);
        clock[0] = 0.0;
        state[0] = 1u;
        state[1] = bg.id + 1u;
        state[2] = player.id + 1u;
        state[3] = 0u;
        return;
    }

    clock[0] = musicTime();
    state[3] = 0u;

    uint input = input_ingest.state[0];
    if (input != 0u && has<Actions>(input - 1u)) {
        Actions a = get<Actions>(input - 1u);
        if (actionPressed(a, V5ActRestart)) {
            clock[0] = 0.0;
            state[3] = 1u;
            musicPlaySong(songPickV5[0], V5MusicVolume);
            uint pid = state[2] - 1u;
            at<V5Player>(pid)->armFlash = float4(0.0, 0.0, 0.0, 0.0);
            at<V5Player>(pid)->hits = 0u;
            at<V5Player>(pid)->misses = 0u;
        }
    }

    at<DrawRect>(state[1] - 1u)->rect = float4(0.0, 0.0, screenSize.x, screenSize.y);
}

/// Pure hover update (no directional input yet).
system gameplay_v5_player_sim
    after gameplay_v5_start, input_actions
    each entity e (inout V5Player p) with V5PlayerTag
{
    float step = min(dt, 0.05);
    p.hoverPhase += step * 2.4;
    p.at = float2(0.0, sin(p.hoverPhase) * 10.0);
    p.armFlash = max(p.armFlash - float4(step * 4.2, step * 4.2, step * 4.2, step * 4.2), float4(0.0, 0.0, 0.0, 0.0));
}

/// Evaluates free-floating notes and extends the matching arm only on an actual hit.
system gameplay_v5_notes
    after gameplay_v5_player_sim
    each entity e (inout V5Note n, inout DrawRect r) with V5NoteTag
{
    if (gameplay_v5_start.state[3] != 0u) {
        n.state = 0u;
        n.pop = 0.0;
    }

    float songTime = gameplay_v5_start.clock[0] - audioOffset;
    float bps = max(bpm, 30.0) / 60.0;
    float curBeat = songTime * bps;
    float timeToHit = (n.hitBeat - curBeat) / bps;

    uint pid = gameplay_v5_start.state[2] - 1u;

    bool pressed = false;
    uint input = input_ingest.state[0];
    if (input != 0u && has<Actions>(input - 1u)) {
        Actions a = get<Actions>(input - 1u);
        if (n.arm == 0u) pressed = actionPressed(a, ActArm0);
        else if (n.arm == 1u) pressed = actionPressed(a, ActArm1);
        else pressed = actionPressed(a, ActArm2);
    }

    if (n.state == 0u) {
        if (timeToHit < -HitWindow) {
            n.state = 2u;
            n.pop = 1.0;
        } else if (pressed && abs(timeToHit) <= HitWindow) {
            n.state = 1u;
            n.pop = 1.0;
            if (n.arm == 0u) {
                at<V5Player>(pid)->armFlash.x = 1.0;
                at<V5Player>(pid)->armTarget0 = n.at;
            } else if (n.arm == 1u) {
                at<V5Player>(pid)->armFlash.y = 1.0;
                at<V5Player>(pid)->armTarget1 = n.at;
            } else {
                at<V5Player>(pid)->armFlash.z = 1.0;
                at<V5Player>(pid)->armTarget2 = n.at;
            }
        }
    } else {
        n.pop = max(n.pop - min(dt, 0.05) * 3.8, 0.0);
    }

    float k = v5Scale();
    float reach = 110.0 * k;
    float2 scr = worldToScreen(n.at);
    if ((n.state != 0u && n.pop <= 0.01) || timeToHit > ApproachTime * 1.8) {
        r.rect = float4(0.0, 0.0, 0.0, 0.0);
    } else {
        r.rect = float4(scr - reach, float2(2.0 * reach, 2.0 * reach));
    }
}

/// Updates the player's DrawRect after note hits are resolved.
system gameplay_v5_player_rect
    after gameplay_v5_notes
    each entity e (in V5Player p, inout DrawRect r) with V5PlayerTag
{
    float k = v5Scale();
    bool anyExtend = (p.armFlash.x > 0.02 || p.armFlash.y > 0.02 || p.armFlash.z > 0.02);
    float reach = (anyExtend ? 340.0 : 120.0) * k;
    float2 scr = worldToScreen(p.at);
    r.rect = float4(scr - reach, float2(2.0 * reach, 2.0 * reach));
}

/// Empty dark greybox backdrop.
system gameplay_v5_backdrop_look
    each fragment px of entity e with V5Backdrop
{
    colour c = colour(0.14, 0.14, 0.14);
    merge c into e.target with blend mix;
}

/// Plain free-floating note: flat coloured circle + thin approach ring.
system gameplay_v5_note_look
    each fragment px of entity e (in V5Note n) with V5NoteTag
{
    ItemInput i = itemInput(px);
    float k = v5Scale();
    float bps = max(bpm, 30.0) / 60.0;
    float curBeat = (gameplay_v5_start.clock[0] - audioOffset) * bps;
    float timeToHit = (n.hitBeat - curBeat) / bps;

    colour ac = armColour(n.arm);
    colour c = colours.transparent;

    if (n.state == 0u) {
        float vis = saturate(1.25 - timeToHit / (ApproachTime * 1.5));
        if (vis > 0.02) {
            if (timeToHit > 0.0 && timeToHit <= ApproachTime * 1.35) {
                float t = saturate(timeToHit / ApproachTime);
                float appR = (14.0 + t * 54.0) * k;
                c.paint(Circle(appR).stroked(2.0 * k), ac.withAlpha(0.8));
            }
            c.paint(Circle(12.0 * k).stroked(2.5 * k), ac.withAlpha(vis));
            c.paint(Circle(5.0 * k), ac.withAlpha(vis));
        }
    } else if (n.pop > 0.01) {
        colour pc = n.state == 1u ? ac : colour(0.85, 0.15, 0.15);
        float pr = (14.0 + (1.0 - n.pop) * 34.0) * k;
        c.paint(Circle(pr).stroked(2.0 * k), pc.withAlpha(n.pop));
    }

    merge c into e.target with blend mix;
}

/// Hovering Worldless character: detached floating limb-end circles + 3 retracted 2-bone IK arms extending only on hits.
system gameplay_v5_player_look
    each fragment px of entity e (in V5Player p) with V5PlayerTag
{
    ItemInput i = itemInput(px);
    float k = v5Scale();
    float h = p.hoverPhase;

    float2 center = float2(0.0, -4.0) * k;
    float2 head = float2(0.0, -34.0 + sin(h + 0.4) * 2.0) * k;
    float2 handL = float2(-24.0, -6.0 + sin(h - 0.5) * 3.5) * k;
    float2 handR = float2(24.0, -6.0 + sin(h + 0.5) * 3.5) * k;
    float2 footL = float2(-12.0, 30.0 + sin(h - 0.9) * 4.0) * k;
    float2 footR = float2(12.0, 30.0 + sin(h - 0.2) * 4.0) * k;

    colour c = colours.transparent;

    float tAnim = gameplay_v5_start.clock[0];
    for (uint a = 0u; a < 3u; a++) {
        float flash = a == 0u ? p.armFlash.x : (a == 1u ? p.armFlash.y : p.armFlash.z);
        colour ac = armColour(a);

        float2 root = center + float2((float(a) - 1.0) * 10.0, -4.0) * k;
        float bendSign = a == 0u ? -1.0 : (a == 2u ? 1.0 : -1.0);

        float sway = sin(tAnim * 2.8 + float(a) * 2.1) * 4.0;
        float2 rest = (a == 0u
            ? float2(-42.0, -28.0 + sway)
            : (a == 1u ? float2(0.0, -56.0 - sway) : float2(42.0, -28.0 + sway))) * k;

        float2 target = rest;
        float l1 = 30.0 * k;
        float l2 = 34.0 * k;
        float thick = 3.0 * k;

        if (flash > 0.02) {
            float2 worldTarget = a == 0u ? p.armTarget0 : (a == 1u ? p.armTarget1 : p.armTarget2);
            float2 hitPos = (worldTarget - p.at) * k;
            float ext = saturate(flash * 1.4);
            target = lerp(rest, hitPos, ext);
            float dist = length(target - root);
            float bone = max(dist * 0.5 * 1.12, 30.0 * k);
            l1 = bone * 0.95;
            l2 = bone * 1.05;
            thick = (3.0 + 3.5 * flash) * k;
        }

        float2 elbow = solve2BoneIk(root, target, l1, l2, bendSign);
        c.paint(TaperedLine(root, elbow, thick, thick * 0.75), ac);
        c.paint(TaperedLine(elbow, target, thick * 0.75, 2.0 * k), ac);
        c.paint(Circle(3.5 * k).moved(elbow), ac);
        c.paint(Circle((4.5 + 3.0 * flash) * k).moved(target), ac);
    }

    c.paint(Circle(6.5 * k).moved(head), colours.white);
    c.paint(Circle(4.8 * k).moved(handL), colour(0.88, 0.88, 0.88));
    c.paint(Circle(4.8 * k).moved(handR), colour(0.88, 0.88, 0.88));
    c.paint(Circle(4.5 * k).moved(footL), colour(0.80, 0.80, 0.80));
    c.paint(Circle(4.5 * k).moved(footR), colour(0.80, 0.80, 0.80));

    merge c into e.target with blend mix;
}
