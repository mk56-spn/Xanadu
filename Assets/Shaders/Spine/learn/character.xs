module learn.character;
using engine.anim as anim;
using engine.input;
using engine.text as text;

// engine.anim: the character of Docs/design.md. Running, she is a few floating orbs: core, head, hands, feet and three folded spider-arms. A strike or
// a dash snaps them into a full silhouette, and it dissolves again. A and D run, J, K and L strike with an arm each, Space dashes; left
// alone, she strikes on the beat by herself.
//
// Legs run on layer 0, the folded arms trail on layer 1, she nods to the song on layer 2, and a
// strike goes over them all on layer 3, only for what it names.

// Her parts, places in Skeleton.joints. 0 would be no part.
const uint Core = 1, Head = 2, HandL = 3, HandR = 4, FootL = 5, FootR = 6, ArmA = 7, ArmB = 8, ArmC = 9, Parts = 10;

const float Tempo = 120;            // beats a minute
const float FigureBox = 1500;       // the side of the square she is drawn in
const float Ground = 760;

/// Where an orb is, from her middle, in pixels with y down, and its radius.
component Joint { float2 at; float size; }
component Skeleton { float4 joints[10]; }
/// `full` is how much of the silhouette is out, 0 orbs only to 1. `run` is how fast she runs, `facing` 1 right and -1 left.
component Figure { float full; float run; float facing = 1; float lean; float nod; }
tag Status;
event Struck { uint arm; }

prefab Hero { Figure; Skeleton; anim.Player; DrawRect; DrawOrder(2); }
prefab Orb { Joint; anim.Part; }
prefab Screen { FillsTarget; DrawOrder(0); }
prefab Line : text.TextLine { Status; DrawRect(float4(40, 24, 1840, 40)); DrawOrder(3); }
singleton Background : Screen { }
singleton Show { float ran; float pace; uint strikes; float quiet = 9; }

// ── Her motions ──

motion Stand loop {
    Core Joint.at { 0: float2(0, 0); 1.2: float2(0, 7) : smooth; 2.4: float2(0, 0) : smooth; }
    Head Joint.at { 0: float2(8, -92); 1.3: float2(10, -84) : smooth; 2.4: float2(8, -92) : smooth; }
    HandL Joint.at { 0: float2(-50, 6); 1.4: float2(-54, 16) : smooth; 2.4: float2(-50, 6) : smooth; }
    HandR Joint.at { 0: float2(48, 10); 1.1: float2(52, 20) : smooth; 2.4: float2(48, 10) : smooth; }
    FootL Joint.at { 0: float2(-26, 122); }
    FootR Joint.at { 0: float2(30, 122); }
    Figure.lean { 0: 0; }
}

motion Run loop {
    Core Joint.at { 0: float2(8, 4); 0.15: float2(8, -8) : smooth; 0.3: float2(8, 4) : smooth; 0.45: float2(8, -8) : smooth; 0.6: float2(8, 4) : smooth; }
    Head Joint.at { 0: float2(34, -84); 0.18: float2(34, -96) : smooth; 0.3: float2(34, -84) : smooth; 0.48: float2(34, -96) : smooth; 0.6: float2(34, -84) : smooth; }
    HandL Joint.at { 0: float2(62, -14); 0.3: float2(-58, 18) : smooth; 0.6: float2(62, -14) : smooth; }
    HandR Joint.at { 0: float2(-58, 18); 0.3: float2(62, -14) : smooth; 0.6: float2(-58, 18) : smooth; }
    FootL Joint.at { 0: float2(-78, 84); 0.15: float2(-8, 58); 0.3: float2(74, 96); 0.4: float2(34, 122); 0.6: float2(-78, 84); }
    FootR Joint.at { 0: float2(74, 96); 0.1: float2(34, 122); 0.3: float2(-78, 84); 0.45: float2(-8, 58); 0.6: float2(74, 96); }
    Figure.lean { 0: 0.12; }
}

/// The spider-arms at rest: three small orbs that trail round her.
motion Trail loop {
    ArmA Joint.at { 0: float2(-88, -60); 1: float2(-104, -34) : smooth; 2: float2(-84, -12) : smooth; 3: float2(-88, -60) : smooth; }
    ArmB Joint.at { 0: float2(-112, 0); 1: float2(-94, 34) : smooth; 2: float2(-120, 26) : smooth; 3: float2(-112, 0) : smooth; }
    ArmC Joint.at { 0: float2(-74, 50); 1: float2(-60, -80) : smooth; 2: float2(-70, -92) : smooth; 3: float2(-74, 50) : smooth; }
}

/// On the song: down on the beat, up between.
motion Nod loop beats { Figure.nod { 0: 1; 0.7: 0 : out; 1: 1 : in; } }

// A strike: a frame of drawing back, out to the full in a twentieth of a second, held, and folded away again.
motion StrikeA {
    Figure.full { 0: 0; 0.03: 1; 0.24: 1; 0.4: 0 : smooth; }
    ArmA Joint.at { 0: float2(-120, -80); 0.05: float2(330, -190) : out; 0.24: float2(318, -178); 0.4: float2(-88, -60) : smooth; }
    HandR Joint.at { 0: float2(-40, -60); 0.05: float2(96, -70) : out; 0.24: float2(92, -66); 0.4: float2(48, 10) : smooth; }
    at 0.05: cmd.Emit(Struck(0));
}
motion StrikeB {
    Figure.full { 0: 0; 0.03: 1; 0.24: 1; 0.4: 0 : smooth; }
    ArmB Joint.at { 0: float2(-150, 0); 0.05: float2(385, -30) : out; 0.24: float2(370, -28); 0.4: float2(-112, 0) : smooth; }
    HandL Joint.at { 0: float2(-80, -20); 0.05: float2(104, -20) : out; 0.24: float2(100, -18); 0.4: float2(-50, 6) : smooth; }
    at 0.05: cmd.Emit(Struck(1));
}
motion StrikeC {
    Figure.full { 0: 0; 0.03: 1; 0.24: 1; 0.4: 0 : smooth; }
    ArmC Joint.at { 0: float2(-110, 70); 0.05: float2(325, 62) : out; 0.24: float2(314, 58); 0.4: float2(-74, 50) : smooth; }
    HandR Joint.at { 0: float2(-40, 60); 0.05: float2(90, 40) : out; 0.24: float2(86, 38); 0.4: float2(48, 10) : smooth; }
    at 0.05: cmd.Emit(Struck(2));
}

/// Stretched out along the way she goes.
motion Dash {
    Figure.full { 0: 0; 0.04: 1; 0.32: 1; 0.5: 0 : smooth; }
    Figure.lean { 0: 0.2; 0.06: 0.55 : out; 0.32: 0.5; 0.5: 0.12 : smooth; }
    Head Joint.at { 0: float2(20, -80); 0.06: float2(66, -74) : out; 0.32: float2(64, -74); 0.5: float2(34, -84) : smooth; }
    HandL Joint.at { 0: float2(0, 0); 0.06: float2(-120, -36) : out; 0.32: float2(-116, -30); 0.5: float2(-50, 6) : smooth; }
    HandR Joint.at { 0: float2(40, 0); 0.06: float2(-96, 30) : out; 0.32: float2(-92, 32); 0.5: float2(48, 10) : smooth; }
    FootL Joint.at { 0: float2(-26, 100); 0.06: float2(-150, 96) : out; 0.32: float2(-146, 98); 0.5: float2(-26, 122) : smooth; }
    FootR Joint.at { 0: float2(30, 100); 0.06: float2(-60, 128) : out; 0.32: float2(-64, 126); 0.5: float2(30, 122) : smooth; }
}

// ── The game ──

void Start() { Build(); }

void Build()
{
    static const float sizes[10] = { 0, 20, 17, 11, 11, 12, 12, 7, 7, 7 };
    cmd.Spawn(Line);
    Entity hero = cmd.Spawn(Hero, DrawRect(float4(960 - FigureBox / 2, Ground - 122 * 1.7 - FigureBox / 2, FigureBox, FigureBox)));
    for (uint i = 1; i < Parts; i++) cmd.SpawnChild(hero, Orb, anim.Part(i), Joint(float2(0, 0), sizes[i]));
}

void Frame()
{
    KeepTime();
    Choose();
    anim.Play();
    Hear();
    GatherJoints();
    ReadPace();
    MoveGround();
    WriteStatus();
    text.Layout();
}

void KeepTime()
{
    anim.Beat.now = time * Tempo / 60;
    bool any = keyHeld(KeyA) || keyHeld(KeyD) || keyPressed(KeyJ) || keyPressed(KeyK) || keyPressed(KeyL) || keyPressed(KeySpace);
    Show.quiet = any ? 0 : Show.quiet + dt;
}

/// The state machine: which motion each layer should play. go does nothing when it is playing already.
void Choose(ref anim.Player p, ref Figure f)
{
    bool alone = Show.quiet > 4;
    uint beat = uint(anim.Beat.now);
    bool onBeat = alone && beat != uint(anim.Beat.before);
    float way = alone ? (beat % 16 < 12 ? 1 : 0) : keyHeld(KeyD) ? 1 : keyHeld(KeyA) ? -1 : 0;
    if (way != 0) f.facing = way;
    f.run = lerp(f.run, abs(way), 1 - exp(-dt * 12));

    anim.go(p, way != 0 ? Run : Stand, 0.2);
    anim.go(p, Trail, 0, 1);
    anim.go(p, Nod, 0, 2);

    if (keyPressed(KeyJ) || (onBeat && beat % 8 == 4)) anim.play(p, StrikeA, 0.02, 3);
    if (keyPressed(KeyK) || (onBeat && beat % 8 == 5)) anim.play(p, StrikeB, 0.02, 3);
    if (keyPressed(KeyL) || (onBeat && beat % 8 == 6)) anim.play(p, StrikeC, 0.02, 3);
    if (keyPressed(KeySpace) || (onBeat && beat % 8 == 1)) anim.play(p, Dash, 0.03, 3);
}

void Hear(Struck s) { Show.strikes++; }

/// Every orb's place into her Skeleton, which is what is drawn.
void GatherJoints(in anim.Part p, in Joint j) { at<Skeleton>(p.player.id)->joints[p.name] = float4(j.at, j.size, 0); }

void ReadPace(in Figure f, in anim.Player p) { Show.pace = f.facing * f.run * (anim.isPlaying(p, Dash, 3) ? 1500 : 520); }
void MoveGround() { Show.ran += dt * Show.pace; }

void WriteStatus(ref text.Text t, Status)
{
    text.textClear(t);
    text.textAdd(t, "A D RUN   J K L STRIKE   SPACE DASH   STRIKES ");
    text.textAdd(t, Show.strikes);
}

// ── Looks ──

colour BackgroundLook(Background, Pixel px)
{
    float2 p = px.uv * float2(1920, 1080);
    float3 c = lerp(float3(0.035, 0.04, 0.075), float3(0.10, 0.08, 0.15), saturate(p.y / Ground));
    float x = p.x + Show.ran;
    if (p.y > Ground) {
        float down = p.y - Ground;
        c = float3(0.02, 0.022, 0.04) + 0.25 * exp(-down * 0.25);
        c += 0.05 * step(frac((x + down * 0.6) / 180), 0.5) * exp(-down * 0.012);
    }
    else {
        // Far pillars, slower the further away.
        float far = frac((p.x + Show.ran * 0.25) / 420), near_ = frac((p.x + Show.ran * 0.5) / 760);
        c += 0.018 * step(abs(far - 0.5), 0.09) + 0.03 * step(abs(near_ - 0.4), 0.05);
    }
    return float4(c, 1);
}

/// How far p is from a limb that goes from `a`, `ra` wide, to a point `rb` wide at `b`.
float limb(float2 p, float2 a, float2 b, float ra, float rb)
{
    float2 along = b - a;
    float h = saturate(dot(p - a, along) / max(dot(along, along), 1e-3));
    return length(p - a - along * h) - lerp(ra, rb, h);
}

/// A limb with a joint in it, bent to one side, and only as far out as `full`.
float bent(float2 p, float2 a, float2 b, float bend, float ra, float rb, float full)
{
    b = lerp(a, b, full);
    float2 along = b - a, side = float2(-along.y, along.x);
    float2 middle = a + along * 0.5 + side * bend;
    return min(limb(p, a, middle, ra, (ra + rb) * 0.55), limb(p, middle, b, (ra + rb) * 0.5, rb));
}

colour HeroLook(in Figure f, in Skeleton s, in DrawRect r, Pixel px)
{
    float2 p = (px.uv - 0.5) * FigureBox / 1.7;
    p.x *= f.facing;
    // She leans from her feet up and nods with her whole body.
    p.y -= f.nod * 3;
    float c = cos(f.lean), n = sin(f.lean);
    p = float2(c * p.x + n * p.y, c * p.y - n * p.x);

    float2 core = s.joints[Core].xy, head = s.joints[Head].xy;
    float2 shoulder = lerp(core, head, 0.55), hip = core + float2(0, 18);
    float d = 1e6, full = f.full;
    float glow = 0;
    for (uint i = 1; i < Parts; i++) {
        float far = length(p - s.joints[i].xy) - s.joints[i].z * lerp(1, i > Head ? 0.08 : 0.6, full);
        d = min(d, far);
        glow += exp(-max(far, 0) * 0.09) * s.joints[i].z / 20;
    }
    if (full > 0.001) {
        float body = min(limb(p, hip, shoulder, 10, 15), limb(p, shoulder, head, 9, 6));
        body = min(body, bent(p, shoulder, s.joints[HandL].xy, -0.16, 8, 1, full));
        body = min(body, bent(p, shoulder, s.joints[HandR].xy, 0.16, 8, 1, full));
        body = min(body, bent(p, hip, s.joints[FootL].xy, -0.14, 10, 1, full));
        body = min(body, bent(p, hip, s.joints[FootR].xy, -0.14, 10, 1, full));
        // The spider-arms come out of her back, long and thin, with a high elbow.
        float2 back = shoulder + float2(-12, 4);
        body = min(body, bent(p, back, s.joints[ArmA].xy, -0.22, 6, 0.5, full));
        body = min(body, bent(p, back, s.joints[ArmB].xy, -0.2, 6, 0.5, full));
        body = min(body, bent(p, back, s.joints[ArmC].xy, 0.2, 6, 0.5, full));
        // It grows out of nothing: thin at first.
        d = min(d, body + (1 - full) * 22);
    }
    float sharp = 1.7 * r.rect.z / FigureBox;
    float cover = saturate(0.5 - d * sharp);
    float3 paint = lerp(float3(0.78, 0.9, 1), float3(1, 0.97, 0.92), full);
    float rim = saturate(1 + d * 0.16);
    paint = lerp(paint, float3(0.35, 0.62, 1), rim * lerp(0.55, 0.25, full));
    float halo = glow * 0.16 + exp(-max(d, 0) * 0.05) * 0.35 * full;
    return float4(lerp(float3(0.3, 0.55, 1), paint, cover), max(cover, saturate(halo)));
}
