module misc.rich_text;
use engine.input;
use engine.sound;
use engine.text;
use engine.rich.rich;
use engine.rich.layout;
use engine.rich.draw;
use engine.font.decode;

// engine.rich, everything it does on one screen: a title, a story that types itself (click to finish it), a list of
// every effect, and links to choose from, whose choice is written back as markup by a system each frame.
// Open: ./run.sh game --stack=misc/rich_text

/// The sans panel's em in pixels, read each frame (the bench sweeps it).
[Default(26)] uniform float richDemoSans;

public tag RichDemoPanel;
public tag RichDemoBackdrop;

string RichDemoTitle =
    "[center][size=64][b][outline=#1a0b2e width=0.1][shadow=#000a x=4 y=6][gradient=#ffe27a to=#ff4fa3]XANADU[/gradient][/shadow][/outline][/b]"
    " [size=44][wave amp=7 freq=2][rainbow]rich text[/rainbow][/wave][/size][/size]";

string RichDemoStory =
    "[size=40][b]The [color=gold][glow=#ffb300]Lantern[/glow][/color] Keeper[/b][/size]\n"
    "[reveal=drop]Night fell on [i]Xanadu[/i] like a [shake amp=1.5]shiver[/shake]. [wait=0.4]The keeper climbed the "
    "[wave amp=4]winding stair[/wave], counting every step: [color=#7fd]one[/color], [color=#7df]two[/color], "
    "[color=#a8f]three[/color]...[/reveal]\n\n"
    "[justify]Above, the great lamp [neon=#ff5fd0][color=#ffd0f4]hummed[/color][/neon] and the sea answered with a "
    "[glow=#4cf][color=#bff]cold blue light[/color][/glow]. Somewhere below a ship rang its bell [icon=note][icon=note] "
    "and the keeper smiled, for the [rainbow][b]storm[/b][/rainbow] had [s]won[/s] passed, and the [i]long night[/i] "
    "was [bounce amp=3][color=mint]almost over[/color][/bounce].[/justify]\n\n"
    "[right][i][color=gray][size=24]from the logbook, page 42[sup]nd[/sup][/size][/color][/i][/right]";

string RichDemoEffects =
    "[size=36][b]Effects[/b][/size] [color=gray][size=22](every one on the GPU)[/size][/color]\n"
    "[indent=36][*][wave amp=6]wave goes up and down[/wave]\n"
    "[*][shake amp=2]shake, nervous[/shake] and [tornado amp=3]tornado round[/tornado]\n"
    "[*][pulse]pulse[/pulse]  [swing]swing[/swing]  [bounce amp=4]bounce[/bounce]  [spin freq=1][icon=star][/spin]\n"
    "[*][glitch][color=#8ff]glitch.exe has stopped[/color][/glitch]\n"
    "[*][shimmer][color=gold][b]shimmering gold[/b][/color][/shimmer]\n"
    "[*][outline=#000 width=0.14][color=#ffef9a]outlined[/color][/outline], [bg=#ff3d6b66] highlighted [/bg], "
    "[u]underlined[/u], H[sub]2[/sub]O, E=mc[sup]2[/sup]\n"
    "[*][icon=star] [icon=heart] [icon=diamond] [icon=check] [icon=cross] [icon=arrow] [icon=note] [icon=dot][/indent]";

string RichDemoSans =
    "[font=sans][size=40][b]Shaped on the GPU[/b][/size]\n"
    "GSUB and GPOS read from the font's own file. Ligatures: office, difficult, affluent, stuff, \xef\xac\x81ne. "
    "Kerning: AVATAR, WAVE, Tokyo, Ty. P. Marks: cafe\xcc\x81, x\xcc\xa3 q\xcc\x81 a\xcc\x82\xcc\x81, "
    "Tie\xcc\x82\xcc\x81ng Vie\xcc\xa3\xcc\x82t = Ti\xe1\xba\xbfng Vi\xe1\xbb\x87t, "
    "\xe1\xbc\x80\xcf\x81\xcf\x87\xce\xae, \xd0\x96\xd0\xb8\xd0\xb7\xd0\xbd\xd1\x8c. "
    "[color=gold][wave amp=4]wavy outlines[/wave][/color] [glow=#4cf][color=#bff]glowing curves[/color][/glow] "
    "[outline=#000 width=0.1][color=#ffef9a]outlined[/color][/outline] [rainbow][b]rainbow bold[/b][/rainbow]";

string RichDemoLinks =
    "[center][size=30][b]Choose your path[/b][/size]\n"
    "[link=1][icon=arrow] Walk into the light[/link]\n"
    "[link=2][icon=arrow] Return to the sea[/link]\n"
    "[link=3][icon=arrow] [glitch]Wake up[/glitch][/link][/center]";

string RichDemoChosenHead = "[center][color=gray]chosen: [/color][b][color=gold][pulse]path ";
string RichDemoChosenTail = "[/pulse][/color][/b][/center]";
string RichDemoPrompt = "[center][color=gray][i]pick a path above[/i] [bounce amp=2][icon=arrow][/bounce][/color][/center]";

/// One thread: the markup into richBytes and the panels spawned on the first frame; then each frame, the choice made
/// among the links written back as the status line's markup.
system rich_demo
    after rich_layout
    once
{
    list uint state[8];   // made, the links' id + 1, the status's id + 1, its first word, the choice shown, written, the sans panel's id + 1
    if (state[0] == 0u) {
        state[0] = 1u;
        uint at = 0u;

        let back = spawn;
        add RichDemoBackdrop to back;
        add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to back;
        add Target(FinalFrame) to back;
        add DrawOrder(0u) to back;

        float4 boxes[6] = { float4(160.0, 40.0, 1600.0, 120.0), float4(100.0, 200.0, 860.0, 470.0),
            float4(1020.0, 200.0, 800.0, 440.0), float4(1020.0, 700.0, 800.0, 200.0), float4(1020.0, 960.0, 800.0, 50.0), float4(100.0, 720.0, 860.0, 290.0) };
        for (uint p = 1u; p < 6u; p++) {
            let card = spawn;
            add RichDemoPanel to card;
            add DrawRect(rect: boxes[p] + float4(-24.0, -20.0, 48.0, 40.0)) to card;
            add Target(FinalFrame) to card;
            add DrawOrder(1u) to card;
        }

        for (uint k = 0u; k < (RichDemoTitleLength + 3u) / 4u; k++) richBytes[at + k] = RichDemoTitle[k];
        let title = spawn;
        add RichText(first: at * 4u, count: RichDemoTitleLength, size: 40.0) to title;
        add RichState() to title;
        add DrawRect(rect: boxes[0]) to title;
        add Target(FinalFrame) to title;
        add DrawOrder(2u) to title;
        at += (RichDemoTitleLength + 3u) / 4u;

        for (uint k = 0u; k < (RichDemoStoryLength + 3u) / 4u; k++) richBytes[at + k] = RichDemoStory[k];
        let story = spawn;
        add RichText(first: at * 4u, count: RichDemoStoryLength, size: 25.0, spacing: 1.05, colour: float4(0.92, 0.93, 1.0, 1.0), cps: 45.0, voice: SoundTick + 1u) to story;
        add RichState() to story;
        add DrawRect(rect: boxes[1]) to story;
        add Target(FinalFrame) to story;
        add DrawOrder(2u) to story;
        at += (RichDemoStoryLength + 3u) / 4u;

        for (uint k = 0u; k < (RichDemoEffectsLength + 3u) / 4u; k++) richBytes[at + k] = RichDemoEffects[k];
        let effects = spawn;
        add RichText(first: at * 4u, count: RichDemoEffectsLength, size: 28.0, spacing: 1.12) to effects;
        add RichState() to effects;
        add DrawRect(rect: boxes[2]) to effects;
        add Target(FinalFrame) to effects;
        add DrawOrder(2u) to effects;
        at += (RichDemoEffectsLength + 3u) / 4u;

        for (uint k = 0u; k < (RichDemoSansLength + 3u) / 4u; k++) richBytes[at + k] = RichDemoSans[k];
        let sansText = spawn;
        add RichText(first: at * 4u, count: RichDemoSansLength, size: 26.0, spacing: 1.0) to sansText;
        add RichState() to sansText;
        add DrawRect(rect: boxes[5]) to sansText;
        add Target(FinalFrame) to sansText;
        add DrawOrder(2u) to sansText;
        state[6] = sansText.id + 1u;
        at += (RichDemoSansLength + 3u) / 4u;

        for (uint k = 0u; k < (RichDemoLinksLength + 3u) / 4u; k++) richBytes[at + k] = RichDemoLinks[k];
        let links = spawn;
        add RichText(first: at * 4u, count: RichDemoLinksLength, size: 30.0, spacing: 1.15) to links;
        add RichState() to links;
        add DrawRect(rect: boxes[3]) to links;
        add Target(FinalFrame) to links;
        add DrawOrder(2u) to links;
        at += (RichDemoLinksLength + 3u) / 4u;
        state[1] = links.id + 1u;

        let status = spawn;
        add RichText(first: at * 4u, count: 0u, size: 30.0) to status;
        add RichState() to status;
        add DrawRect(rect: boxes[4]) to status;
        add Target(FinalFrame) to status;
        add DrawOrder(2u) to status;
        state[2] = status.id + 1u;
        state[3] = at;
        return;
    }
    if (state[6] != 0u && has<RichText>(state[6] - 1u)) at<RichText>(state[6] - 1u)->size = richDemoSans;
    if (state[1] == 0u || !has<RichState>(state[1] - 1u) || !has<RichText>(state[2] - 1u)) return;
    uint chosen = get<RichState>(state[1] - 1u).clicked;
    if (chosen == state[4] && state[5] != 0u) return;
    state[4] = chosen;
    state[5] = 1u;
    // The status line's markup, written here each time the choice changes: a prompt, or the head, the digit, the tail.
    uint* bytes = richBytes.slot(0u);
    uint at = state[3] * 4u;
    uint n = 0u;
    if (chosen == 0u) {
        for (uint k = 0u; k < RichDemoPromptLength; k++) richPut(bytes, at + n++, richPacked(RichDemoPrompt[k >> 2u], k));
    } else {
        for (uint k = 0u; k < RichDemoChosenHeadLength; k++) richPut(bytes, at + n++, richPacked(RichDemoChosenHead[k >> 2u], k));
        richPut(bytes, at + n++, 48u + chosen % 10u);
        for (uint k = 0u; k < RichDemoChosenTailLength; k++) richPut(bytes, at + n++, richPacked(RichDemoChosenTail[k >> 2u], k));
    }
    at<RichText>(state[2] - 1u)->count = n;
    at<RichState>(state[2] - 1u)->clock = 0.0;
}

/// A deep night behind everything, a little lighter in the middle, with a slow drift of colour.
system rich_demo_backdrop
    each fragment px of entity e with RichDemoBackdrop
{
    float2 p = px.uv * 2.0 - 1.0;
    float3 c = lerp(float3(0.07, 0.05, 0.14), float3(0.02, 0.02, 0.05), saturate(length(p * float2(0.8, 1.0))));
    c += float3(0.05, 0.02, 0.08) * (0.5 + 0.5 * sin(time * 0.3 + p.x * 2.0 + p.y));
    merge float4(c, 1.0) into e.target with blend mix;
}

/// A glassy card behind each block of text: rounded, a faint top light and a thin rim.
system rich_demo_panel
    each fragment px of entity e with RichDemoPanel
{
    float2 half = px.rectSize * 0.5;
    float2 q = abs(px.local) - (half - 18.0);
    float d = length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - 18.0;
    float fill = saturate(0.5 - d);
    float rim = saturate(1.0 - abs(d + 1.0));
    float3 c = lerp(float3(0.13, 0.11, 0.22), float3(0.08, 0.07, 0.14), px.uv.y);
    float4 col = float4(c, 0.82 * fill);
    col.rgb = lerp(col.rgb, float3(0.55, 0.45, 0.95), rim * 0.6);
    col.a = max(col.a, rim * 0.5);
    merge col into e.target with blend mix;
}
