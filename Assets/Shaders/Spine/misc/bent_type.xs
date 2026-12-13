module misc.bent_type;
use engine.input;
use engine.text;
use engine.rich.rich;
use engine.rich.layout;
use engine.rich.draw;
use engine.rich.path;
use engine.rich.kinetic;
use engine.font.decode;

// Bent type (engine/rich/path.xs, RichPathBends): the letters themselves bend along a curve, every pixel taken back
// off the curve to the flat glyph, so stems follow the curve's normal and letters fan and pinch with it. A title rides
// a quadratic bezier whose control point swings (the faint curve behind it, its control arm and point); the same word
// on the same tight arc, whole glyphs against bent ones; a banner on a sine running along the bottom.
// Open: ./run.sh game --stack=misc/bent_type

public tag BentBackdrop;

string BentTitle =
    "[center][font=sans][b][weight=900][outline=#12051f width=0.04]"
    "[gradient=#fff3a8 to=#ff4fa3]BEND ANYTHING[/gradient][/outline][/b][/center]";

string BentWord = "[center][font=sans][b][weight=850][gradient=#9fe8ff to=#b48cff]FLEXIBLE[/gradient][/b][/center]";
string BentRigidLabel = "[center][font=sans][color=#8a86a8]whole glyphs ride the arc[/color][/center]";
string BentBentLabel = "[center][font=sans][color=#d8c8ff]every pixel bends with it[/color][/center]";

string BentBanner =
    "[font=sans][b][color=#7fffd4]the letters themselves bend[/color] [color=#ff7ad9][icon=heart][/color] "
    "[color=#ffe27a][wave amp=4]and every effect still works[/wave][/color] [color=#ff7ad9][icon=heart][/color] "
    "[rainbow]a quadratic, a cubic, a sine, a circle[/rainbow] [color=#ff7ad9][icon=heart][/color] "
    "[color=#8fe3ff][chrome]all on the GPU[/chrome][/color] [color=#ff7ad9][icon=heart][/color][/b]";

/// The title's curve this frame: ends fixed, the control point swinging.
RichPath bentTitlePath(float t)
{
    RichPath p;
    p.a = float4(250.0, 360.0, 960.0 + 260.0 * sin(t * 0.7), 40.0 + 170.0 * sin(t * 1.13));
    p.b = float4(1670.0, 360.0 + 40.0 * sin(t * 0.5), 0.0, 0.0);
    p.offset = 0.0;
    p.speed = 0.0;
    p.lift = 0.0;
    p.align = 1u;
    return p;
}

/// Spawns the scene on the first frame; then swings the title's control point every frame.
system bent_type_demo
    after rich_layout
    once
{
    list uint state[2];   // made, the title's id + 1
    if (state[0] != 0u) {
        if (state[1] != 0u && has<RichPath>(state[1] - 1u)) {
            RichPath t = bentTitlePath(time);
            at<RichPath>(state[1] - 1u)->a = t.a;
            at<RichPath>(state[1] - 1u)->b = t.b;
        }
        return;
    }
    state[0] = 1u;
    uint at = 0u;

    let back = spawn;
    add BentBackdrop to back;
    add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to back;
    add Target(FinalFrame) to back;
    add DrawOrder(0u) to back;

    // the title on its swinging quadratic: a box centred on the curve's middle, the text centred in it
    for (uint k = 0u; k < (BentTitleLength + 3u) / 4u; k++) richBytes[at + k] = BentTitle[k];
    let title = spawn;
    add RichText(first: at * 4u, count: BentTitleLength, size: 150.0) to title;
    add RichState() to title;
    add DrawRect(rect: float4(0.0, 0.0, 1500.0, 220.0)) to title;
    add RichPath(a: float4(250.0, 360.0, 960.0, 40.0), b: float4(1670.0, 360.0, 0.0, 0.0), align: 1u) to title;
    add RichOnQuadratic to title;
    add RichPathBends to title;
    add RichExtrude(depth: float2(4.0, 12.0), near: float4(0.9, 0.3, 0.6, 1.0), far: float4(0.14, 0.03, 0.22, 1.0), steps: 10u) to title;
    add Target(FinalFrame) to title;
    add DrawOrder(2u) to title;
    state[1] = title.id + 1u;
    at += (BentTitleLength + 3u) / 4u;

    // the same word over the same tight arc: left whole glyphs, right bent
    for (uint k = 0u; k < (BentWordLength + 3u) / 4u; k++) richBytes[at + k] = BentWord[k];
    for (uint side = 0u; side < 2u; side++) {
        let word = spawn;
        add RichText(first: at * 4u, count: BentWordLength, size: 110.0) to word;
        add RichState() to word;
        add DrawRect(rect: float4(0.0, 0.0, 540.0, 120.0)) to word;
        add RichPath(a: float4(side == 0u ? 520.0 : 1400.0, 800.0, 120.0, 3.14159265), b: float4(3.14159265, 0.0, 0.0, 0.0), align: 1u) to word;
        add RichOnArc to word;
        if (side == 1u) add RichPathBends to word;
        add Target(FinalFrame) to word;
        add DrawOrder(2u) to word;
    }
    at += (BentWordLength + 3u) / 4u;

    for (uint k = 0u; k < (BentRigidLabelLength + 3u) / 4u; k++) richBytes[at + k] = BentRigidLabel[k];
    let rigid = spawn;
    add RichText(first: at * 4u, count: BentRigidLabelLength, size: 26.0) to rigid;
    add RichState() to rigid;
    add DrawRect(rect: float4(270.0, 905.0, 500.0, 40.0)) to rigid;
    add Target(FinalFrame) to rigid;
    add DrawOrder(2u) to rigid;
    at += (BentRigidLabelLength + 3u) / 4u;

    for (uint k = 0u; k < (BentBentLabelLength + 3u) / 4u; k++) richBytes[at + k] = BentBentLabel[k];
    let bentLabel = spawn;
    add RichText(first: at * 4u, count: BentBentLabelLength, size: 26.0) to bentLabel;
    add RichState() to bentLabel;
    add DrawRect(rect: float4(1150.0, 905.0, 500.0, 40.0)) to bentLabel;
    add Target(FinalFrame) to bentLabel;
    add DrawOrder(2u) to bentLabel;
    at += (BentBentLabelLength + 3u) / 4u;

    // the banner: bent on a sine whose phase runs, the text scrolling along it and coming round
    for (uint k = 0u; k < (BentBannerLength + 3u) / 4u; k++) richBytes[at + k] = BentBanner[k];
    let banner = spawn;
    add RichText(first: at * 4u, count: BentBannerLength, size: 44.0) to banner;
    add RichState() to banner;
    add DrawRect(rect: float4(0.0, 0.0, 3200.0, 70.0)) to banner;
    add RichPath(a: float4(-520.0, 1010.0, 2440.0, 1010.0), b: float4(26.0, 3.2, 0.0, 0.2), speed: -120.0) to banner;
    add RichOnSine to banner;
    add RichPathLoops to banner;
    add RichPathBends to banner;
    add Target(FinalFrame) to banner;
    add DrawOrder(2u) to banner;
}

float bentSegment(float2 p, float2 a, float2 b)
{
    float2 pa = p - a, ba = b - a;
    return length(pa - ba * saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6)));
}

/// A dusk gradient, a faint grid, and the title's curve with its control arm and point.
system bent_backdrop
    each fragment px of entity e with BentBackdrop
{
    float2 p = px.uv * float2(1920.0, 1080.0);
    float2 v = (px.uv * 2.0 - 1.0) * float2(1.0, 0.7);
    float3 c = lerp(float3(0.10, 0.05, 0.17), float3(0.02, 0.015, 0.05), saturate(length(v)));
    float2 cell = abs(frac(p / 60.0) - 0.5) * 60.0;
    c += float3(0.07, 0.05, 0.12) * smoothstep(1.2, 0.0, min(cell.x, cell.y)) * 0.6;

    RichPath t = bentTitlePath(time);
    float2 p0 = t.a.xy, p1 = t.a.zw, p2 = t.b.xy;
    float curve = 1e9;
    float2 last = p0;
    for (uint k = 1u; k <= 40u; k++) {
        float u = float(k) / 40.0;
        float2 here = (1.0 - u) * (1.0 - u) * p0 + 2.0 * (1.0 - u) * u * p1 + u * u * p2;
        curve = min(curve, bentSegment(p, last, here));
        last = here;
    }
    c += float3(1.0, 0.45, 0.75) * smoothstep(2.0, 0.0, curve) * 0.35;
    float arm = min(bentSegment(p, p0, p1), bentSegment(p, p1, p2));
    float dash = step(0.5, frac(dot(p, float2(0.7071, 0.7071)) / 14.0));
    c += float3(0.6, 0.55, 0.9) * smoothstep(1.4, 0.0, arm) * dash * 0.3;
    float dot0 = min(min(length(p - p0), length(p - p2)), length(p - p1));
    c += float3(1.0, 0.85, 0.5) * smoothstep(7.0, 5.0, dot0) * 0.6;
    merge float4(c, 1.0) into e.target with blend mix;
}
