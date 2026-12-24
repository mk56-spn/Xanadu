module engine.anim;

// Motions: values that change over time, written as keys, on one entity or on a tree of named parts.
//
//     const uint Wing = 1;
//     motion Fly loop {
//         Turned.angle { 0: 0; 2: 6.28; }                          // no part named: the entity that plays it
//         Wing place.Local.position { 0: up; 0.5: down : smooth; 1: up : out; }
//         at 0.5: cmd.Emit(Flap(self));                            // once each time round; self is the entity that plays it
//     }
//
//     Entity bird = cmd.Spawn(Bird, anim.Player);
//     cmd.SpawnChild(bird, Feather, anim.Part(Wing));
//     void Choose(ref anim.Player p, in Speed s) { anim.go(p, s.speed > 1 ? Fly : Sit, 0.2); }
//     void Frame() { Choose(); anim.Play(); place.Follow(); }
//
// - A key is `time: value : easing`. The easing is how the value comes to that key: linear when none is written, or smooth, in,
//   out, over (past it and back), snap (at the key, not before), or any function of yours from 0..1 to 0..1.
// - A motion lasts until its last key or mark. `motion Fly loop 4 {` makes it last 4, and a loop then goes from its last key
//   to its first in what is left. With `beats` after the name, its times are beats of the song: say where the song is with
//   Beat.now before anim.Play().
// - A player has four layers. A higher one goes over a lower one, only for the values its motion names: legs run on layer 0
//   while an arm strikes on layer 1. A motion that ends on a layer above 0 lets go by itself.
// - Changing motion never jumps, also in the middle of a change: the difference there is at that moment dies away over `blend`.
// - A value that no motion playing names stays as it is. So the motion on layer 0 should name whatever the others move.

public const uint Layers = 4;

/// A motion's name is one of these. `flags` is MotionLoops and MotionBeats.
public struct Motion { uint id; float length; uint flags; };
public const uint MotionLoops = 1, MotionBeats = 2;

public struct Layer {
    uint motion; uint flags;
    float length;
    float time; float before;       // where it is now and where it was a frame ago
    float speed;                    // -1 is backwards, 0 holds it
    float weight;                   // how much of it goes over the layers below
    float began;                    // the beat its time 0 is on
    uint steps;                     // frames since it was started or put somewhere
    uint with; float withLength;    // a second motion mixed in, kept at the same part of its own length
    float mix;                      // how much of that one
    float blend; float blended;     // the seconds the last change takes, and how many of them have passed
    float left;                     // what is left of the difference, of what there was a frame ago
};

/// `moves`: 2 while something is going on, 1 in the last frame of it, then 0, and the player costs nothing more.
public component Player { Layer layers[4]; uint moves; }

/// Makes a child a part of the nearest entity above it with a Player. `player` is found by itself: set it to ENTITY_NONE
/// when the part is given to another.
public component Part { uint name; Entity player = ENTITY_NONE; }

/// The song's beat, for motions in beats: set `now` every frame before Play. A step back or of more than a beat is taken for a seek.
public singleton Beat { float now; float before; bool known; bool jumped; }

// ── Playing ──

/// Plays a motion from its start, also when it is playing already. `speed` -1 plays it backwards from its end.
public void play(inout Player p, Motion m, float blend = 0.1, uint layer = 0, float speed = 1)
{
    // What the old one moved and the new one doesn't falls to the layers below, so those blend as well.
    if (p.layers[layer].motion != 0) blendUnder(p, layer, blend);
    Layer l = p.layers[layer];
    l.motion = m.id;
    l.flags = m.flags;
    l.length = m.length;
    l.speed = speed;
    l.time = speed < 0 ? m.length : 0;
    // A loop in beats keeps to the song's own beats; anything else in beats starts on this one.
    bool kept = m.flags == (MotionLoops | MotionBeats);
    l.began = kept ? 0 : Beat.now;
    if (kept) l.time = roundOf(Beat.now, m.length);
    l.before = l.time;
    l.steps = 0;
    l.weight = 1;
    l.with = 0;
    l.mix = 0;
    l.blend = blend;
    l.blended = 0;
    p.layers[layer] = l;
    p.moves = 2;
}

/// Plays a motion unless it is playing already: call it every frame with the motion that fits.
public void go(inout Player p, Motion m, float blend = 0.1, uint layer = 0, float speed = 1)
{
    if (p.layers[layer].motion != m.id) play(p, m, blend, layer, speed);
}

/// Lets go of a layer, and what is under it shows again.
public void stop(inout Player p, float blend = 0.1, uint layer = 0)
{
    if (p.layers[layer].motion == 0) return;
    blendUnder(p, layer, blend);
    p.layers[layer].motion = 0;
    p.layers[layer].with = 0;
    p.moves = 2;
}

/// The layers below take over from here in `seconds`, or in what a change of their own still had to go when that is longer.
void blendUnder(inout Player p, uint layer, float seconds)
{
    for (uint i = 0; i < layer; i++) {
        p.layers[i].blend = max(seconds, p.layers[i].blend - p.layers[i].blended);
        p.layers[i].blended = 0;
    }
}

/// Puts a motion at a time of its own, at once. The marks between are not passed.
public void seek(inout Player p, float at, uint layer = 0)
{
    p.layers[layer].time = at;
    p.layers[layer].before = at;
    p.layers[layer].began = Beat.now - at;
    p.layers[layer].steps = 0;
    p.moves = 2;
}

/// How fast a layer goes, for motions in seconds: 0 holds it where it is.
public void setSpeed(inout Player p, float speed, uint layer = 0) { p.layers[layer].speed = speed; p.moves = 2; }

/// How much of a layer goes over those below it, 0 to 1.
public void setWeight(inout Player p, float weight, uint layer) { p.layers[layer].weight = saturate(weight); p.moves = 2; }

/// Mixes a second motion into the one playing, 0 none of it to 1 all: a walk into a run. Both go at the pace of the first, each at
/// the same part of its own length, so feet stay together. Values only one of them names are that one's.
public void setMix(inout Player p, Motion m, float amount, uint layer = 0)
{
    p.layers[layer].with = m.id;
    p.layers[layer].withLength = m.length;
    p.layers[layer].mix = saturate(amount);
    p.moves = 2;
}

public bool isPlaying(Player p, Motion m, uint layer = 0) { return p.layers[layer].motion == m.id; }

/// Whether the motion on a layer has come to its end. A loop never does. A layer with nothing on it is done.
public bool isDone(Player p, uint layer = 0) { return p.layers[layer].motion == 0 || ended(p.layers[layer]); }

/// How far into its motion a layer is.
public float timeOf(Player p, uint layer = 0) { return within(p.layers[layer], p.layers[layer].time); }

// ── Time ──

float roundOf(float t, float length) { return length > 0 ? t - length * floor(t / length) : 0; }

float within(Layer l, float t) { return (l.flags & MotionLoops) != 0 ? roundOf(t, l.length) : clamp(t, 0, l.length); }

bool ended(Layer l) { return (l.flags & MotionLoops) == 0 && (l.speed < 0 ? l.time <= 0 : l.time >= l.length); }

/// Moves every motion on by the frame's or the step's time and gives every part its values. The compiler puts what the
/// program's motions move after Advance.
public void Play() { Advance(); }

public void Advance() { StepBeat(); FindPlayers(); StepPlayers(); }

void StepBeat()
{
    float passed = Beat.now - Beat.before;
    Beat.jumped = !Beat.known || passed < 0 || passed > 1;
    Beat.before = Beat.now;
    Beat.known = true;
}

/// A part's player: the nearest above it that has one.
void FindPlayers(Entity e, ref Part part)
{
    if (part.player.id != ENTITY_NONE.id && isAlive(part.player)) return;
    Entity up = parentOf(e);
    while (up.id != ENTITY_NONE.id && !has<Player>(up.id)) up = parentOf(up);
    part.player = up;
}

/// What there still is of a difference, 1 to 0, `x` of the way through its time.
float fade(float x) { x = saturate(x); return 1 - x * x * (3 - 2 * x); }

void StepPlayers(ref Player p)
{
    if (p.moves == 0) return;
    if (p.moves == 1) { p.moves = 0; return; }
    // A motion at its end above the lowest layer lets go, over the time it came in.
    for (uint i = 1; i < Layers; i++) if (p.layers[i].motion != 0 && ended(p.layers[i])) stop(p, p.layers[i].blend, i);
    bool more = false;
    for (uint i = 0; i < Layers; i++) {
        Layer l = p.layers[i];
        float was = l.blend > 0 ? fade(l.blended / l.blend) : 0;
        l.blended = min(l.blended + dt, l.blend);
        l.left = was > 1e-6 ? fade(l.blended / l.blend) / was : 0;
        more = more || l.blended < l.blend;
        if (l.motion != 0) {
            bool beats = (l.flags & MotionBeats) != 0;
            l.before = l.time;
            if (beats) l.time = Beat.now - l.began;
            else if (!ended(l)) l.time += dt * l.speed;
            if ((l.flags & MotionLoops) != 0 && l.length > 0) {
                if (beats) l.before += l.length * round((l.time - l.before) / l.length);
                float rounds = l.length * floor(min(l.before, l.time) / l.length);
                l.before -= rounds;
                l.time -= rounds;
            }
            if (beats && Beat.jumped) l.before = l.time;
            l.steps = min(l.steps + 1, 2);
            more = more || beats || (l.speed != 0 && l.length > 0 && !ended(l));
        }
        p.layers[i] = l;
    }
    p.moves = more ? 2 : 1;
}

// ── What the compiler's code for a motion calls ──

/// The time of its motion a layer shows, or showed a frame ago.
public float timeIn(Layer l, bool before) { return within(l, before ? l.before : l.time); }

/// Whether a layer's time passed `at` in this frame. The time it starts at counts as passed.
public bool passes(Layer l, float at)
{
    if (l.steps == 1 && l.before == at) return true;
    float from = min(l.before, l.time), to = max(l.before, l.time);
    if ((l.flags & MotionLoops) == 0 || l.length <= 0) return l.speed < 0 ? from <= at && at < to : from < at && at <= to;
    return floor((to - at) / l.length) > floor((from - at) / l.length);
}

public float mixed(float a, float b, float k) { return lerp(a, b, k); }
public float2 mixed(float2 a, float2 b, float k) { return lerp(a, b, k); }
public float3 mixed(float3 a, float3 b, float k) { return lerp(a, b, k); }
public float4 mixed(float4 a, float4 b, float k) { return lerp(a, b, k); }
public uint mixed(uint a, uint b, float k) { return k >= 1 ? b : a; }
public int mixed(int a, int b, float k) { return k >= 1 ? b : a; }
public bool mixed(bool a, bool b, float k) { return k >= 1 ? b : a; }

/// A field called `rotation` is a unit quaternion, and goes the short way round.
public float4 mixedTurn(float4 a, float4 b, float k) { return normalize(lerp(dot(a, b) < 0 ? -a : a, b, k)); }

/// The value `now` with what is left of the difference there was between `shown` and what the motion had then.
public float settled(float now, float shown, float then, float left) { return now + (shown - then) * left; }
public float2 settled(float2 now, float2 shown, float2 then, float left) { return now + (shown - then) * left; }
public float3 settled(float3 now, float3 shown, float3 then, float left) { return now + (shown - then) * left; }
public float4 settled(float4 now, float4 shown, float4 then, float left) { return now + (shown - then) * left; }
public uint settled(uint now, uint shown, uint then, float left) { return now; }
public int settled(int now, int shown, int then, float left) { return now; }
public bool settled(bool now, bool shown, bool then, float left) { return now; }

public float4 settledTurn(float4 now, float4 shown, float4 then, float left)
{
    float4 apart = turnThen(float4(-then.xyz, then.w), shown);
    return normalize(turnThen(now, mixedTurn(float4(0, 0, 0, 1), apart.w < 0 ? -apart : apart, left)));
}

float4 turnThen(float4 first, float4 second)
{
    return float4(second.w * first.xyz + first.w * second.xyz + cross(second.xyz, first.xyz), second.w * first.w - dot(second.xyz, first.xyz));
}

// ── Easings ──

public float easeLinear(float x) { return x; }
public float easeSmooth(float x) { return x * x * (3 - 2 * x); }
public float easeIn(float x) { return x * x * x; }
public float easeOut(float x) { float y = 1 - x; return 1 - y * y * y; }
public float easeOver(float x) { float y = x - 1; return 1 + y * y * (2.7 * y + 1.7); }
public float easeSnap(float x) { return x >= 1 ? 1 : 0; }
