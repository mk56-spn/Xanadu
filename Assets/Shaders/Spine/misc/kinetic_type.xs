module misc.kinetic_type;
use engine.input;
use engine.sound;
use engine.text;
use engine.rich.rich;
use engine.rich.layout;
use engine.rich.draw;
use engine.rich.path;
use engine.rich.kinetic;
use engine.font.decode;

// Kinetic type on engine.rich, all of it on the GPU at 120 BPM: a title card bent over an arc, standing out in solid
// depth and swaying in perspective; a ring of text running round a circle; a combo counter thumping on the beat that
// pops its new number in; a karaoke lyric that fills word by word, a word a beat; a banner riding a sine.
// Open: ./run.sh game --stack=misc/kinetic_type

public tag KineticBackdrop;

public const float KineticBpm = 120.0;
public const uint KineticLyricBeats = 12u;      // the lyric loops every three bars: nine words sung, three resting

string KineticTitle =
    "[center][font=sans][b][weight=900][size=118][outline=#1a0630 width=0.05]"
    "[gradient=#fff3a8 to=#ff4fa3]NEON XANADU[/gradient][/outline][/size][/b][/center]";

string KineticRing =
    "[font=sans][b][color=#8fe3ff]  120 BPM  [/color][color=#ff7ad9][icon=star][/color][color=#ffe27a]  KINETIC TYPE  "
    "[/color][color=#ff7ad9][icon=star][/color][color=#b8a4ff]  ON THE GPU  [/color][color=#ff7ad9][icon=note][/color]"
    "[color=#8fe3ff]  STAY IN TIME  [/color][color=#ff7ad9][icon=star][/color][color=#ffe27a]  HIT EVERY NOTE  [/color]"
    "[color=#ff7ad9][icon=diamond][/color][/b]";

// A word a beat: [speed] is the word's letters over half a second.
string KineticLyric =
    "[center][font=sans][b][reveal=type]"
    "[speed=8]Hold [speed=4]on [speed=4]to [speed=6]the [speed=10]night [speed=4]we [speed=8]ride [speed=6]the "
    "[speed=10]light[/b][/center]";

string KineticComboHead =
    "[center][font=sans][b][reveal=type][size=34][color=#9fd8ff]COMBO[/color][/size][/reveal][br]"
    "[size=112][outline=#2a0a3a width=0.07][shadow=#0008 x=0 y=8][gradient=#fff27a to=#ff5a3d]x";
string KineticComboTail = "[/gradient][/shadow][/outline][/size][/b][/center]";

string KineticBanner =
    "[font=sans][b][color=#7fffd4]feel the beat[/color] [color=#ff7ad9][icon=heart][/color] "
    "[color=#ffe27a]every glyph rides the wave[/color] [color=#ff7ad9][icon=heart][/color] "
    "[color=#8fe3ff]text on a path[/color] [color=#ff7ad9][icon=heart][/color] "
    "[color=#b8a4ff]all on the GPU[/color] [color=#ff7ad9][icon=heart][/color] "
    "[color=#ffb86b]arcs, curves and sines[/color] [color=#ff7ad9][icon=heart][/color][/b]";

string KineticPerfect =
    "[center][font=sans][b][weight=850][glow=#2fd8ff][gradient=#e8fffa to=#3fd0ff]PERFECT[/gradient][/glow] "
    "[size=40][color=#ffe27a]+300[/color][/size][/b][/center]";

string KineticFull =
    "[center][font=sans][b][weight=900][outline=#140528 width=0.05][gradient=#ffffff to=#9fd8ff]FULL[/gradient][br]"
    "[gradient=#ffe27a to=#ff7a3d]COMBO[/gradient][/outline][/b][/center]";

/// One thread: the texts spawned on the first frame; then each beat the combo's number written again (its digits pop
/// in) and, every KineticLyricBeats beats, the lyric started again on the beat.
system kinetic_demo
    after rich_layout
    once
{
    list uint state[8];   // made, combo id + 1, its first word, beat shown, lyric id + 1
    float beatNow = time * KineticBpm / 60.0;
    if (state[0] == 0u) {
        state[0] = 1u;
        uint at = 0u;

        let back = spawn;
        add KineticBackdrop to back;
        add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to back;
        add Target(FinalFrame) to back;
        add DrawOrder(0u) to back;

        // the title: over the top half of a circle, its box as long as the arc so [center] puts it on the crown
        for (uint k = 0u; k < (KineticTitleLength + 3u) / 4u; k++) richBytes[at + k] = KineticTitle[k];
        let title = spawn;
        add RichText(first: at * 4u, count: KineticTitleLength, size: 118.0) to title;
        add RichState() to title;
        add DrawRect(rect: float4(0.0, 0.0, 1570.0, 200.0)) to title;
        add RichPath(a: float4(960.0, 760.0, 500.0, 3.14159265), b: float4(3.14159265, 0.0, 0.0, 0.0), lift: 6.0) to title;
        add RichOnArc to title;
        add RichExtrude(depth: float2(5.0, 18.0), near: float4(0.92, 0.3, 0.62, 1.0), far: float4(0.16, 0.03, 0.24, 1.0), steps: 18u) to title;
        add RichTilt(angle: float2(0.18, 0.0), sway: float2(0.08, 0.22), rate: 0.12, focal: 1500.0, pivot: float2(960.0, 330.0)) to title;
        add RichBeat(bpm: KineticBpm, pop: 0.07, hop: 5.0, stagger: 0.06, decay: 5.0) to title;
        add Target(FinalFrame) to title;
        add DrawOrder(2u) to title;
        at += (KineticTitleLength + 3u) / 4u;

        // the ring: round a whole circle, looping, running clockwise
        for (uint k = 0u; k < (KineticRingLength + 3u) / 4u; k++) richBytes[at + k] = KineticRing[k];
        let ring = spawn;
        add RichText(first: at * 4u, count: KineticRingLength, size: 30.0) to ring;
        add RichState() to ring;
        add DrawRect(rect: float4(0.0, 0.0, 2000.0, 60.0)) to ring;
        add RichPath(a: float4(960.0, 590.0, 190.0, -1.5707963), b: float4(6.2831853, 0.0, 0.0, 0.0), speed: 40.0, lift: 4.0) to ring;
        add RichOnArc to ring;
        add RichPathLoops to ring;
        add RichBeat(bpm: KineticBpm, pop: 0.12, stagger: 0.03, decay: 7.0) to ring;
        add Target(FinalFrame) to ring;
        add DrawOrder(2u) to ring;
        at += (KineticRingLength + 3u) / 4u;

        // the combo, inside the ring: written each beat below
        let combo = spawn;
        add RichText(first: at * 4u, count: 0u, size: 34.0, spacing: 0.9) to combo;
        add RichState() to combo;
        add DrawRect(rect: float4(760.0, 490.0, 400.0, 200.0)) to combo;
        add RichBeat(bpm: KineticBpm, thump: 0.1, decay: 8.0) to combo;
        add Target(FinalFrame) to combo;
        add DrawOrder(3u) to combo;
        state[1] = combo.id + 1u;
        state[2] = at;
        at += 64u;

        // the lyric: karaoke, a word a beat
        for (uint k = 0u; k < (KineticLyricLength + 3u) / 4u; k++) richBytes[at + k] = KineticLyric[k];
        let lyric = spawn;
        add RichText(first: at * 4u, count: KineticLyricLength, size: 64.0, colour: float4(0.85, 0.86, 1.0, 0.55)) to lyric;
        add RichState() to lyric;
        add DrawRect(rect: float4(160.0, 832.0, 1600.0, 90.0)) to lyric;
        add RichSung(colour: float4(1.0, 0.55, 0.85, 1.0), front: float4(1.0, 0.97, 0.8, 0.9), sweep: 0.12, hop: 10.0) to lyric;
        add RichBeat(bpm: KineticBpm, thump: 0.025, decay: 6.0) to lyric;
        add Target(FinalFrame) to lyric;
        add DrawOrder(2u) to lyric;
        state[4] = lyric.id + 1u;
        at += (KineticLyricLength + 3u) / 4u;

        // a judgement swooping along an S of a cubic bezier, kicking on the beat
        for (uint k = 0u; k < (KineticPerfectLength + 3u) / 4u; k++) richBytes[at + k] = KineticPerfect[k];
        let perfect = spawn;
        add RichText(first: at * 4u, count: KineticPerfectLength, size: 50.0) to perfect;
        add RichState() to perfect;
        add DrawRect(rect: float4(0.0, 0.0, 600.0, 80.0)) to perfect;
        add RichPath(a: float4(40.0, 660.0, 280.0, 340.0), b: float4(460.0, 800.0, 720.0, 470.0), align: 1u) to perfect;
        add RichOnCubic to perfect;
        add RichBeat(bpm: KineticBpm, pop: 0.18, stagger: 0.05, decay: 7.0) to perfect;
        add Target(FinalFrame) to perfect;
        add DrawOrder(2u) to perfect;
        at += (KineticPerfectLength + 3u) / 4u;

        // a card turned away to the right, in perspective and solid
        for (uint k = 0u; k < (KineticFullLength + 3u) / 4u; k++) richBytes[at + k] = KineticFull[k];
        let full = spawn;
        add RichText(first: at * 4u, count: KineticFullLength, size: 84.0, spacing: 0.85) to full;
        add RichState() to full;
        add DrawRect(rect: float4(1340.0, 400.0, 460.0, 200.0)) to full;
        add RichTilt(angle: float2(0.1, 0.75), sway: float2(0.06, 0.15), rate: 0.2, focal: 800.0) to full;
        add RichExtrude(depth: float2(-8.0, 10.0), near: float4(0.3, 0.45, 0.95, 1.0), far: float4(0.04, 0.05, 0.2, 1.0), steps: 16u) to full;
        add RichBeat(bpm: KineticBpm, thump: 0.05, decay: 6.0) to full;
        add Target(FinalFrame) to full;
        add DrawOrder(2u) to full;
        at += (KineticFullLength + 3u) / 4u;

        // the banner: along a sine across the foot of the screen, running left forever
        for (uint k = 0u; k < (KineticBannerLength + 3u) / 4u; k++) richBytes[at + k] = KineticBanner[k];
        let banner = spawn;
        add RichText(first: at * 4u, count: KineticBannerLength, size: 34.0) to banner;
        add RichState() to banner;
        add DrawRect(rect: float4(0.0, 0.0, 3000.0, 60.0)) to banner;
        add RichPath(a: float4(-80.0, 1010.0, 2000.0, 1010.0), b: float4(22.0, 2.5, 0.0, 0.15), speed: -110.0) to banner;
        add RichOnSine to banner;
        add RichPathLoops to banner;
        add RichBeat(bpm: KineticBpm, hop: 7.0, stagger: 0.04, decay: 6.0) to banner;
        add Target(FinalFrame) to banner;
        add DrawOrder(2u) to banner;
        return;
    }
    uint beat = uint(beatNow);
    if (state[3] == beat + 1u) return;
    state[3] = beat + 1u;
    float intoBeat = (beatNow - float(beat)) * 60.0 / KineticBpm;

    // the combo's markup: the head, the count, the tail; its clock from 0 so the new digits pop in
    if (state[1] != 0u && has<RichText>(state[1] - 1u)) {
        uint* bytes = richBytes.slot(0u);
        uint at = state[2] * 4u;
        uint n = 0u;
        for (uint k = 0u; k < KineticComboHeadLength; k++) richPut(bytes, at + n++, richPacked(KineticComboHead[k >> 2u], k));
        uint count = 1u + beat % 999u;
        uint digits = count >= 100u ? 100u : count >= 10u ? 10u : 1u;
        for (uint d = digits; d > 0u; d /= 10u) richPut(bytes, at + n++, 48u + (count / d) % 10u);
        for (uint k = 0u; k < KineticComboTailLength; k++) richPut(bytes, at + n++, richPacked(KineticComboTail[k >> 2u], k));
        at<RichText>(state[1] - 1u)->count = n;
        at<RichState>(state[1] - 1u)->clock = intoBeat;
    }
    // the lyric again from its first word, on the beat
    if (beat % KineticLyricBeats == 0u && state[4] != 0u && has<RichState>(state[4] - 1u))
        at<RichState>(state[4] - 1u)->clock = intoBeat;
}

/// A deep night, a glow under the ring that swells on every beat, and rings running out from it.
system kinetic_backdrop
    each fragment px of entity e with KineticBackdrop
{
    float2 p = px.uv * float2(1920.0, 1080.0);
    float beat = time * KineticBpm / 60.0;
    float kick = exp(-frac(beat) * 5.0) * (uint(beat) % 4u == 0u ? 1.4 : 1.0);
    float2 v = (px.uv * 2.0 - 1.0) * float2(1.0, 0.75);
    float3 c = lerp(float3(0.09, 0.04, 0.16), float3(0.015, 0.01, 0.04), saturate(length(v)));
    float r = length(p - float2(960.0, 590.0));
    c += float3(0.35, 0.08, 0.4) * exp(-r / 260.0) * (0.35 + 0.4 * kick);
    float wave = r - frac(beat) * 900.0;
    c += float3(0.4, 0.2, 0.6) * exp(-wave * wave / 900.0) * (1.0 - frac(beat)) * 0.25;
    // a floor of lines running to the horizon, under the lyric
    float floorY = p.y - 760.0;
    if (floorY > 0.0) {
        float depth = 240.0 / floorY;
        float lane = abs(frac((p.x - 960.0) / 1920.0 * depth * 3.0) - 0.5);
        float row = abs(frac(depth - beat * 0.5) - 0.5);
        float lines = max(smoothstep(0.03 * depth, 0.0, lane), smoothstep(0.04, 0.0, row * 1.0));
        c += float3(0.6, 0.15, 0.55) * lines * saturate(floorY / 300.0) * 0.35;
    }
    merge float4(c, 1.0) into e.target with blend mix;
}
