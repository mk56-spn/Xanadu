module misc.dialogue;
use engine.input;
use engine.sound;
use engine.text;
use engine.rich.rich;
use engine.rich.layout;
use engine.rich.draw;
use engine.font.decode;

// A visual-novel dialogue on engine.rich: a speaker's name tag, a dialogue box that types its line out with effects,
// and [link=n] choices that branch a small script. A choice is read from the choices' RichState.clicked; the next
// line is written into richBytes and the typewriter restarted by resetting RichState.clock.
// Open: ./run.sh game --stack=misc/dialogue

/// The node the script starts at (0..7), to shot a later state.
[Default(0)] uniform uint dialogueStart;

public tag DlgBackdrop;
public tag DlgBox;
public tag DlgNameTag;
public tag DlgPickStrip;

string DlgName0 = "[center][font=sans][b][color=#ffc8e8]Mira[/color][/b][/font][/center]";
string DlgName1 = "[center][font=sans][b][color=#9fe8ff]The Voice[/color][/b][/font][/center]";
string DlgName2 = "[center][font=sans][b][color=#ffd36b][glow=#ff9a2e]The Lantern[/glow][/color][/b][/font][/center]";
string DlgText0 = "[reveal=drop]The lighthouse has been [color=#8a93b8]dark[/color] for three nights. [wait=0.4]Ships are [shake amp=1.2]circling[/shake] the rocks out there, [wait=0.3]and I [i]cannot[/i] make the flame catch. [wait=0.4]Will you [b][color=#ffd36b]help me[/color][/b]?[/reveal]";
string DlgPick0 = "[font=sans][link=1][icon=arrow] Ask what went wrong[/link]\n[link=2][icon=arrow] Light the lamp yourself[/link]";
string DlgText1 = "[reveal=drop]It began the night the [wave amp=3][color=#7fd8ff]sea went silent[/color][/wave]. [wait=0.4]Something below the cliff is [glitch][color=#ff8fb0]humming[/color][/glitch], a note too low to hear, and the [glow=#ffb300][color=#ffe9a8]lantern[/color][/glow] answers it by going out.[/reveal]";
string DlgPick1 = "[font=sans][link=1][icon=arrow] Listen for the sound[/link]";
string DlgText2 = "[reveal=pop]You lift the glass. [wait=0.3]The wick is cold, but under your palm a [neon=#ff9a2e][color=#fff0c8]spark[/color][/neon] wakes, [wait=0.3]and the whole tower [shake amp=1.5]shivers[/shake] like a living thing. [wait=0.4][color=#ffd36b][i]Careful,[/i][/color] the lantern whispers, [wait=0.3]I have been [i]waiting[/i] for a hand like yours.[/reveal]";
string DlgPick2 = "[font=sans][link=1][icon=arrow] Ask it what it wants[/link]";
string DlgText3 = "[reveal=drop]You press an ear to the stone. [wait=0.4]There it is: [pulse][color=#a8f]a voice below the waves[/color][/pulse], [wait=0.3]calling a name that is [i]almost[/i] yours. [wait=0.4]The stair to the sea cave is open tonight.[/reveal]";
string DlgPick3 = "[font=sans][link=1][icon=arrow] Follow the voice downstairs[/link]\n[link=2][icon=arrow] Stay and guard the tower[/link]";
string DlgText4 = "[reveal=drop]A light that [b]burns[/b], [wait=0.2]not for ships, [wait=0.3]but for [rainbow]her[/rainbow]. [wait=0.4]The one who sings under the sea has been lost in the dark as long as the ships have. [wait=0.4]The flame leans toward the cave stair.[/reveal]";
string DlgPick4 = "[font=sans][link=1][icon=arrow] Carry the flame down[/link]";
string DlgText5 = "[reveal=fade]The cave is [glow=#4cf][color=#bff]full of blue light[/color][/glow]. [wait=0.4]She is there, [wait=0.3]and she is [wave amp=3]singing[/wave] your name, [wait=0.3]and every lamp on the coast [color=gold][b]flares awake[/b][/color] at once. [wait=0.5][color=#ffd36b]The End.[/color][/reveal]";
string DlgPick5 = "[font=sans][link=1][icon=arrow] Begin again[/link]";
string DlgText6 = "[reveal=drop]You hold the tower. [wait=0.4]At dawn the ships are safe, [wait=0.3]but the humming never stops, [wait=0.3]and every night the stair [i]waits[/i] a little wider. [wait=0.5][color=#8a93b8]To be continued...[/color][/reveal]";
string DlgPick6 = "[font=sans][link=1][icon=arrow] Begin again[/link]";
string DlgText7 = "[reveal=pop]You cup the [neon=#ff9a2e][color=#fff0c8]flame[/color][/neon] and climb down into the cave. [wait=0.4]The sea [i]parts[/i] [wait=0.3]and a [rainbow][b]thousand lamps[/b][/rainbow] light the long way home. [wait=0.5][color=#ffd36b]The End.[/color][/reveal]";
string DlgPick7 = "[font=sans][link=1][icon=arrow] Begin again[/link]";

static const uint DlgSpeaker[8] = { 0u, 0u, 2u, 1u, 2u, 1u, 0u, 2u };
static const uint DlgNext[16] = { 1u, 2u, 3u, 0u, 4u, 0u, 5u, 6u, 7u, 0u, 0u, 0u, 0u, 0u, 0u, 0u };

/// One thread: spawns the scene on the first frame; then each frame reads the click on the choices and writes the
/// next node's name, line and choices into richBytes (the text types from the start again).
system dialogue
    after rich_layout
    once
{
    list uint state[8];   // made, name id + 1, text id + 1, choices id + 1, node, written, picks shown
    uint nameAt = 0u;
    uint textAt = 256u;
    uint pickAt = 1536u;
    if (state[0] == 0u) {
        state[0] = 1u;

        let back = spawn;
        add DlgBackdrop to back;
        add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to back;
        add Target(FinalFrame) to back;
        add DrawOrder(0u) to back;

        // the box (with room round it for its shadow), its choices strip and the speaker's tag
        let box = spawn;
        add DlgBox to box;
        add DrawRect(rect: float4(120.0, 650.0, 1680.0, 400.0)) to box;
        add Target(FinalFrame) to box;
        add DrawOrder(1u) to box;

        let strip = spawn;
        add DlgPickStrip to strip;
        add DrawRect(rect: float4(200.0, 880.0, 1520.0, 124.0)) to strip;
        add Target(FinalFrame) to strip;
        add DrawOrder(1u) to strip;

        let tag = spawn;
        add DlgNameTag to tag;
        add DrawRect(rect: float4(140.0, 598.0, 420.0, 104.0)) to tag;
        add Target(FinalFrame) to tag;
        add DrawOrder(1u) to tag;

        for (uint k = 0u; k < (DlgName0Length + 3u) / 4u; k++) richBytes[k] = DlgName0[k];
        let nameText = spawn;
        add RichText(first: 0u, count: DlgName0Length, size: 40.0, face: 1u) to nameText;
        add RichState() to nameText;
        add DrawRect(rect: float4(160.0, 624.0, 380.0, 56.0)) to nameText;
        add Target(FinalFrame) to nameText;
        add DrawOrder(2u) to nameText;
        state[1] = nameText.id + 1u;

        for (uint k = 0u; k < (DlgText0Length + 3u) / 4u; k++) richBytes[64u + k] = DlgText0[k];
        let text = spawn;
        add RichText(first: 256u, count: DlgText0Length, size: 36.0, spacing: 1.12, colour: float4(0.93, 0.94, 1.0, 1.0), cps: 38.0, voice: SoundTick + 1u, face: 1u) to text;
        add RichState() to text;
        add DrawRect(rect: float4(216.0, 726.0, 1488.0, 150.0)) to text;
        add Target(FinalFrame) to text;
        add DrawOrder(2u) to text;
        state[2] = text.id + 1u;

        let picks = spawn;
        add RichText(first: pickAt, count: 0u, size: 32.0, spacing: 1.2, colour: float4(0.78, 0.82, 1.0, 1.0), face: 1u) to picks;
        add RichState() to picks;
        add DrawRect(rect: float4(232.0, 896.0, 1456.0, 96.0)) to picks;
        add Target(FinalFrame) to picks;
        add DrawOrder(2u) to picks;
        state[3] = picks.id + 1u;

        state[4] = min(dialogueStart, 7u);
        return;
    }
    if (!has<RichState>(state[3] - 1u) || !has<RichText>(state[2] - 1u)) return;

    // a choice was clicked: go to the node it leads to
    uint clicked = get<RichState>(state[3] - 1u).clicked;
    if (clicked != 0u && state[5] != 0u) {
        state[4] = DlgNext[state[4] * 2u + min(clicked - 1u, 1u)];
        state[5] = 0u;
        at<RichState>(state[3] - 1u)->clicked = 0u;
    }

    uint node = state[4];
    uint* bytes = richBytes.slot(0u);
    if (state[5] == 0u) {
        state[5] = 1u;
        state[6] = 0u;
        uint sp = DlgSpeaker[node];
        uint n = 0u;
    if (sp == 0u) { for (uint k = 0u; k < DlgName0Length; k++) richPut(bytes, nameAt + n++, richPacked(DlgName0[k >> 2u], k)); }
    else if (sp == 1u) { for (uint k = 0u; k < DlgName1Length; k++) richPut(bytes, nameAt + n++, richPacked(DlgName1[k >> 2u], k)); }
    else if (sp == 2u) { for (uint k = 0u; k < DlgName2Length; k++) richPut(bytes, nameAt + n++, richPacked(DlgName2[k >> 2u], k)); }
        at<RichText>(state[1] - 1u)->count = n;
        at<RichState>(state[1] - 1u)->clock = 0.0;
        n = 0u;
    if (node == 0u) { for (uint k = 0u; k < DlgText0Length; k++) richPut(bytes, textAt + n++, richPacked(DlgText0[k >> 2u], k)); }
    else if (node == 1u) { for (uint k = 0u; k < DlgText1Length; k++) richPut(bytes, textAt + n++, richPacked(DlgText1[k >> 2u], k)); }
    else if (node == 2u) { for (uint k = 0u; k < DlgText2Length; k++) richPut(bytes, textAt + n++, richPacked(DlgText2[k >> 2u], k)); }
    else if (node == 3u) { for (uint k = 0u; k < DlgText3Length; k++) richPut(bytes, textAt + n++, richPacked(DlgText3[k >> 2u], k)); }
    else if (node == 4u) { for (uint k = 0u; k < DlgText4Length; k++) richPut(bytes, textAt + n++, richPacked(DlgText4[k >> 2u], k)); }
    else if (node == 5u) { for (uint k = 0u; k < DlgText5Length; k++) richPut(bytes, textAt + n++, richPacked(DlgText5[k >> 2u], k)); }
    else if (node == 6u) { for (uint k = 0u; k < DlgText6Length; k++) richPut(bytes, textAt + n++, richPacked(DlgText6[k >> 2u], k)); }
    else if (node == 7u) { for (uint k = 0u; k < DlgText7Length; k++) richPut(bytes, textAt + n++, richPacked(DlgText7[k >> 2u], k)); }
        at<RichText>(state[2] - 1u)->count = n;
        at<RichState>(state[2] - 1u)->clock = 0.0;
        at<RichText>(state[3] - 1u)->count = 0u;
    }
    // the choices appear once the line has been typed out
    if (state[6] == 0u && get<RichState>(state[2] - 1u).clock > 0.1 && get<RichState>(state[2] - 1u).typing == 0u) {
        state[6] = 1u;
        uint m = 0u;
    if (node == 0u) { for (uint k = 0u; k < DlgPick0Length; k++) richPut(bytes, pickAt + m++, richPacked(DlgPick0[k >> 2u], k)); }
    else if (node == 1u) { for (uint k = 0u; k < DlgPick1Length; k++) richPut(bytes, pickAt + m++, richPacked(DlgPick1[k >> 2u], k)); }
    else if (node == 2u) { for (uint k = 0u; k < DlgPick2Length; k++) richPut(bytes, pickAt + m++, richPacked(DlgPick2[k >> 2u], k)); }
    else if (node == 3u) { for (uint k = 0u; k < DlgPick3Length; k++) richPut(bytes, pickAt + m++, richPacked(DlgPick3[k >> 2u], k)); }
    else if (node == 4u) { for (uint k = 0u; k < DlgPick4Length; k++) richPut(bytes, pickAt + m++, richPacked(DlgPick4[k >> 2u], k)); }
    else if (node == 5u) { for (uint k = 0u; k < DlgPick5Length; k++) richPut(bytes, pickAt + m++, richPacked(DlgPick5[k >> 2u], k)); }
    else if (node == 6u) { for (uint k = 0u; k < DlgPick6Length; k++) richPut(bytes, pickAt + m++, richPacked(DlgPick6[k >> 2u], k)); }
    else if (node == 7u) { for (uint k = 0u; k < DlgPick7Length; k++) richPut(bytes, pickAt + m++, richPacked(DlgPick7[k >> 2u], k)); }
        at<RichText>(state[3] - 1u)->count = m;
        at<RichState>(state[3] - 1u)->clock = 0.0;
    }
}

float dlgHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

float dlgStars(float2 uv, float2 cells, float speed)
{
    float2 g = uv * cells;
    float2 cell = floor(g);
    float2 f = frac(g) - 0.5;
    float h = dlgHash(cell);
    float2 off = float2(dlgHash(cell + 7.3), dlgHash(cell + 19.1)) - 0.5;
    float d = length(f - off * 0.6);
    float live = step(0.9, h);
    float tw = 0.55 + 0.45 * sin(time * speed * (0.6 + h) + h * 60.0);
    return live * tw * smoothstep(0.16, 0.0, d) * (0.4 + 0.6 * h);
}

/// Night over a dark sea: a gradient sky, twinkling stars, a moon with a shimmering path, a cliff with the dark tower.
system dialogue_backdrop
    each fragment px of entity e with DlgBackdrop
{
    float2 uv = px.uv;
    float2 p = float2(uv.x * 1.7778, uv.y);
    float horizon = 0.56;
    float3 col;
    if (uv.y < horizon) {
        float t = uv.y / horizon;
        col = lerp(float3(0.015, 0.02, 0.07), float3(0.30, 0.13, 0.30), pow(t, 2.2));
        col += float3(0.0, 0.0, 0.0);
        float s = dlgStars(uv, float2(190.0, 107.0), 2.0) + 0.7 * dlgStars(uv + 0.31, float2(95.0, 54.0), 1.3);
        col += float3(0.8, 0.88, 1.0) * s * (1.0 - t * 0.85);
        // a low aurora
        float au = sin(p.x * 3.0 + time * 0.15) * 0.5 + 0.5;
        col += float3(0.02, 0.10, 0.12) * au * smoothstep(0.0, 0.3, t) * smoothstep(0.7, 0.3, t) * 0.6;
    } else {
        float t = (uv.y - horizon) / (1.0 - horizon);
        col = lerp(float3(0.20, 0.10, 0.24), float3(0.01, 0.015, 0.05), pow(saturate(t * 1.3), 0.6));
        float wave = sin(uv.y * 260.0 + sin(p.x * 9.0 + time * 0.6) * 2.0 - time * 1.2);
        float moonPath = exp(-pow((p.x - 1.28) * (4.0 + t * 20.0), 2.0));
        col += float3(0.55, 0.60, 0.80) * moonPath * (0.35 + 0.35 * wave) * (1.0 - t * 0.5) * 0.55;
    }
    // the moon
    float2 mp = p - float2(1.28, 0.20);
    float md = length(mp);
    col += float3(0.55, 0.60, 0.85) * exp(-md * 7.0) * 0.28;
    col = lerp(col, float3(0.93, 0.95, 1.0), smoothstep(0.062, 0.058, md));
    col -= float3(0.10, 0.08, 0.04) * smoothstep(0.02, 0.0, length(mp - float2(-0.02, 0.012))) * step(md, 0.06);
    // the cliff and the tower
    float cliffTop = 0.50 + 0.12 * smoothstep(0.0, 1.0, saturate(1.0 - p.x * 1.1)) + 0.012 * sin(p.x * 17.0);
    float cliff = smoothstep(0.003, -0.003, cliffTop - uv.y) * smoothstep(1.1, 0.6, p.x);
    float tower = step(abs(p.x - 0.34) , 0.03 - (0.56 - uv.y) * 0.05) * step(0.22, uv.y) * step(uv.y, 0.58);
    float gallery = step(abs(p.x - 0.34), 0.048) * step(abs(uv.y - 0.215), 0.008);
    float room = step(abs(p.x - 0.34), 0.026) * step(abs(uv.y - 0.178), 0.024);
    float roof = step(abs(p.x - 0.34), 0.034 - (0.16 - uv.y) * 0.6) * step(0.13, uv.y) * step(uv.y, 0.155);
    float sil = max(max(cliff, tower), max(gallery, max(room, roof)));
    col = lerp(col, float3(0.012, 0.012, 0.03), sil);
    // the lamp inside: out, with a faint ember that flickers
    float flick = 0.5 + 0.5 * sin(time * 7.0) * sin(time * 2.3 + 1.0);
    float ember = smoothstep(0.012, 0.0, length((p - float2(0.34, 0.178)) * float2(1.0, 1.6)));
    col = lerp(col, float3(1.0, 0.55, 0.15), ember * (0.2 + 0.5 * flick) * room);
    col += float3(1.0, 0.5, 0.15) * exp(-length(p - float2(0.34, 0.178)) * 18.0) * 0.06 * flick;
    // vignette
    float2 v = uv * 2.0 - 1.0;
    col *= 1.0 - 0.45 * dot(v, v) * 0.5;
    merge float4(col, 1.0) into e.target with blend mix;
}

float dlgRound(float2 q, float2 half, float r)
{
    float2 d = abs(q) - (half - r);
    return length(max(d, float2(0.0, 0.0))) + min(max(d.x, d.y), 0.0) - r;
}

/// The dialogue box: rounded, a soft drop shadow, a deep gradient, a rim lit from the top left with a slow glint.
system dialogue_box
    each fragment px of entity e with DlgBox
{
    float2 half = px.rectSize * 0.5 - 40.0;
    float d = dlgRound(px.local, half, 34.0);
    float fill = saturate(0.5 - d);
    float shadow = exp(-max(d, 0.0) * 0.07) * 0.55 * (1.0 - fill);
    float t = saturate((px.local.y + half.y) / (half.y * 2.0));
    float3 c = lerp(float3(0.13, 0.09, 0.26), float3(0.045, 0.04, 0.12), t);
    c += float3(0.10, 0.05, 0.16) * exp(-pow((px.local.x + half.x * 0.6) / 700.0, 2.0)) * (1.0 - t);
    float inner = exp(d * 0.12) * saturate(-d * 0.1 + 0.2);
    c += float3(0.35, 0.25, 0.7) * inner * 0.10;
    float rimW = saturate(1.0 - abs(d + 1.5) * 0.7);
    float light = saturate(0.55 - 0.9 * dot(normalize(px.local + 0.001), float2(0.6, 0.8)));
    float glint = pow(0.5 + 0.5 * sin(px.local.x * 0.004 - time * 0.5), 6.0);
    float3 rim = lerp(float3(0.45, 0.35, 0.95), float3(1.0, 0.85, 0.95), light) * (0.5 + 0.5 * light + 0.5 * glint);
    float3 outc = lerp(c, rim, rimW * 0.9);
    float a = max(fill * 0.93, rimW * 0.95);
    float3 sh = float3(0.0, 0.0, 0.02);
    float3 rgb = lerp(sh, outc, saturate(a * 1.2));
    merge float4(rgb, max(a, shadow)) into e.target with blend mix;
}

/// The recessed strip the choices sit in.
system dialogue_pick_strip
    each fragment px of entity e with DlgPickStrip
{
    float d = dlgRound(px.local, px.rectSize * 0.5, 22.0);
    float fill = saturate(0.5 - d);
    float rim = saturate(1.0 - abs(d + 1.0));
    float3 c = lerp(float3(0.02, 0.02, 0.07), float3(0.07, 0.06, 0.16), px.uv.y);
    c = lerp(c, float3(0.45, 0.4, 0.85), rim * 0.35);
    merge float4(c, fill * 0.85) into e.target with blend mix;
}

/// The speaker's tag: a pill with a warm gradient rim, straddling the box's top edge.
system dialogue_name_tag
    each fragment px of entity e with DlgNameTag
{
    float r = px.rectSize.y * 0.5;
    float d = dlgRound(px.local, px.rectSize * 0.5, r - 2.0);
    float fill = saturate(0.5 - d);
    float rim = saturate(1.0 - abs(d + 2.0));
    float3 c = lerp(float3(0.20, 0.12, 0.36), float3(0.07, 0.05, 0.17), px.uv.y);
    float3 rimc = lerp(float3(1.0, 0.8, 0.5), float3(0.8, 0.4, 0.95), px.uv.x);
    float3 col = lerp(c, rimc, rim);
    merge float4(col, max(fill * 0.97, rim)) into e.target with blend mix;
}
