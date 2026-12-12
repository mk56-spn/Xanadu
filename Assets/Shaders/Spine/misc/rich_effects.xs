module misc.rich_effects;
use engine.input;
use engine.sound;
use engine.text;
use engine.rich.rich;
use engine.rich.layout;
use engine.rich.draw;
use engine.font.decode;
use learn.rich_text.cards;

// engine.rich's later effects, each on its own card in the mono strip and in Source Sans: fire, chrome and emboss,
// inner shadow, hologram, the highlighter and the spoiler (hover it, click to keep it), blink, rotate and skew, and
// the dissolve, burn and jelly reveals typed under a caret, retyped every few seconds.
// Open: ./run.sh game --stack=misc/rich_effects

string RichEffectsTitle =
    "[center][size=60][b][chrome]RICH[/chrome] [fire]EFFECTS[/fire][/b] "
    "[size=40][hologram=#5cf]on the GPU[/hologram][/size][/size]";

string RichEffectsFire =
    "[color=gray][size=20][lb]fire][/size][/color]\n"
    "[size=56][b][fire]INFERNO[/fire][/b][/size]  [size=40][fire]torch[/fire][/size]\n"
    "[font=sans][size=52][weight=800][fire]Burning bright[/fire][/weight][/size]";

string RichEffectsMetal =
    "[color=gray][size=20][lb]chrome]  [lb]chrome=gold]  [lb]emboss]  [lb]inner][/size][/color]\n"
    "[size=56][b][chrome]CHROME[/chrome] [chrome=gold]GOLD[/chrome][/b][/size]\n"
    "[font=sans][size=56][weight=900][chrome=#ffb0c8]Rose[/chrome] [emboss=#7ab8ff]Embossed[/emboss][/weight][/size]\n"
    "[size=44][b][inner=#000d][color=#ffcc66]inner shadow[/color][/inner][/b][/size] "
    "[font=sans][size=40][weight=800][inner=#4a1060d0 x=3 y=3][color=#ff9de0]carved[/color][/inner][/weight][/size]";

string RichEffectsHolo =
    "[color=gray][size=20][lb]hologram=#4cf][/size][/color]\n"
    "[size=44][b][hologram]INCOMING TRANSMISSION[/hologram][/b][/size]\n"
    "[font=sans][size=34][hologram=#7f8]Signal found. Stand by for the drop.[/hologram][/size]";

string RichEffectsPen =
    "[color=gray][size=20][lb]mark]  [lb]spoiler]  hover the spoilers, click to keep one open[/size][/color]\n"
    "Remember: [mark]the key is under the mat[/mark], not [mark=#ff5fa0]in the drawer[/mark].\n"
    "[font=sans][size=30]The butler was [spoiler]the murderer all along[/spoiler] and the cook [spoiler]saw it[/spoiler]. "
    "[mark=#6cf8]Read this twice.[/mark][/size]";

string RichEffectsMove =
    "[color=gray][size=20][lb]blink]  [lb]rotate=deg]  [lb]skew=x][/size][/color]\n"
    "[size=40][b][blink freq=2][color=#ff6]PRESS START[/color][/blink][/b][/size]  "
    "[rotate=-10][outline=#3a0a14 width=0.12][color=#ff5a6e][b]SALE![/b][/color][/outline][/rotate]  [rotate=6]tilted[/rotate]\n"
    "[skew=0.4]leaning on[/skew] [skew=-0.35]leaning back[/skew] "
    "[font=sans][size=32][skew=0.3][b]sans leans[/b][/skew] [rotate=8]too[/rotate][/size]";

string RichEffectsReveal =
    "[speed=0][color=gray][size=20][lb]reveal=dissolve]  [lb]reveal=burn]  [lb]reveal=jelly]  [lb]cursor][/size][/color][/speed]\n[cursor]"
    "[reveal=dissolve][size=36]The letters drift in out of the noise.[/size][/reveal]\n"
    "[reveal=burn][size=36][color=#ffd9a0]A burning fuse writes this line.[/color][/size][/reveal]\n"
    "[reveal=jelly][font=sans][size=40][b][color=#9f9]Jelly lands, wobbles, settles.[/color][/b][/size][/reveal][/cursor]";

/// One thread: the markup into richBytes and the cards spawned on the first frame; then the reveal card retyped from
/// the start every eight seconds.
system rich_effects_demo
    after rich_layout
    once
{
    list uint state[4];   // made, the reveal text's id + 1, seen done, when (float bits)
    if (state[0] == 0u) {
        state[0] = 1u;
        uint at = 0u;

        let back = spawn;
        add TourBackdrop to back;
        add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to back;
        add Target(FinalFrame) to back;
        add DrawOrder(0u) to back;

        // title, fire, metal, holo, pen, move, reveal
        float4 boxes[7] = { float4(160.0, 36.0, 1600.0, 100.0),
            float4(80.0, 190.0, 840.0, 210.0), float4(80.0, 450.0, 840.0, 330.0), float4(1000.0, 190.0, 840.0, 160.0),
            float4(1000.0, 400.0, 840.0, 190.0), float4(80.0, 830.0, 840.0, 200.0), float4(1000.0, 640.0, 840.0, 390.0) };
        for (uint p = 1u; p < 7u; p++) {
            let card = spawn;
            add TourCard to card;
            add DrawRect(rect: boxes[p] + float4(-24.0, -20.0, 48.0, 40.0)) to card;
            add Target(FinalFrame) to card;
            add DrawOrder(1u) to card;
        }

        for (uint k = 0u; k < (RichEffectsTitleLength + 3u) / 4u; k++) richBytes[at + k] = RichEffectsTitle[k];
        let title = spawn;
        add RichText(first: at * 4u, count: RichEffectsTitleLength, size: 40.0) to title;
        add RichState() to title;
        add DrawRect(rect: boxes[0]) to title;
        add Target(FinalFrame) to title;
        add DrawOrder(2u) to title;
        at += (RichEffectsTitleLength + 3u) / 4u;

        for (uint k = 0u; k < (RichEffectsFireLength + 3u) / 4u; k++) richBytes[at + k] = RichEffectsFire[k];
        let fire = spawn;
        add RichText(first: at * 4u, count: RichEffectsFireLength, size: 28.0, spacing: 1.3) to fire;
        add RichState() to fire;
        add DrawRect(rect: boxes[1]) to fire;
        add Target(FinalFrame) to fire;
        add DrawOrder(2u) to fire;
        at += (RichEffectsFireLength + 3u) / 4u;

        for (uint k = 0u; k < (RichEffectsMetalLength + 3u) / 4u; k++) richBytes[at + k] = RichEffectsMetal[k];
        let metal = spawn;
        add RichText(first: at * 4u, count: RichEffectsMetalLength, size: 28.0, spacing: 1.05) to metal;
        add RichState() to metal;
        add DrawRect(rect: boxes[2]) to metal;
        add Target(FinalFrame) to metal;
        add DrawOrder(2u) to metal;
        at += (RichEffectsMetalLength + 3u) / 4u;

        for (uint k = 0u; k < (RichEffectsHoloLength + 3u) / 4u; k++) richBytes[at + k] = RichEffectsHolo[k];
        let holo = spawn;
        add RichText(first: at * 4u, count: RichEffectsHoloLength, size: 28.0, spacing: 1.05) to holo;
        add RichState() to holo;
        add DrawRect(rect: boxes[3]) to holo;
        add Target(FinalFrame) to holo;
        add DrawOrder(2u) to holo;
        at += (RichEffectsHoloLength + 3u) / 4u;

        for (uint k = 0u; k < (RichEffectsPenLength + 3u) / 4u; k++) richBytes[at + k] = RichEffectsPen[k];
        let pen = spawn;
        add RichText(first: at * 4u, count: RichEffectsPenLength, size: 28.0, spacing: 1.15, colour: float4(0.93, 0.93, 1.0, 1.0)) to pen;
        add RichState() to pen;
        add DrawRect(rect: boxes[4]) to pen;
        add Target(FinalFrame) to pen;
        add DrawOrder(2u) to pen;
        at += (RichEffectsPenLength + 3u) / 4u;

        for (uint k = 0u; k < (RichEffectsMoveLength + 3u) / 4u; k++) richBytes[at + k] = RichEffectsMove[k];
        let move = spawn;
        add RichText(first: at * 4u, count: RichEffectsMoveLength, size: 30.0, spacing: 1.2) to move;
        add RichState() to move;
        add DrawRect(rect: boxes[5]) to move;
        add Target(FinalFrame) to move;
        add DrawOrder(2u) to move;
        at += (RichEffectsMoveLength + 3u) / 4u;

        for (uint k = 0u; k < (RichEffectsRevealLength + 3u) / 4u; k++) richBytes[at + k] = RichEffectsReveal[k];
        let reveal = spawn;
        add RichText(first: at * 4u, count: RichEffectsRevealLength, size: 28.0, spacing: 1.15, cps: 22.0, voice: SoundTick + 1u) to reveal;
        add RichState() to reveal;
        add DrawRect(rect: boxes[6]) to reveal;
        add Target(FinalFrame) to reveal;
        add DrawOrder(2u) to reveal;
        state[1] = reveal.id + 1u;
        return;
    }
    // done typing: wait three seconds (from the time it was seen done, kept as bits), then type it again
    if (state[1] == 0u || !has<RichState>(state[1] - 1u)) return;
    RichState rs = get<RichState>(state[1] - 1u);
    if (rs.typing != 0u || rs.glyphs == 0u || rs.clock < 1.0) return;
    if (state[2] == 0u) { state[2] = 1u; state[3] = asuint(time); return; }
    if (time - asfloat(state[3]) < 3.0) return;
    at<RichState>(state[1] - 1u)->clock = 0.0;
    state[2] = 0u;
}
