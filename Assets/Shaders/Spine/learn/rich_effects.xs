module learn.rich_effects;
using engine.rich.rich as rich;
using engine.rich.path as path;
using engine.rich.kinetic as kinetic;
using engine.rich.edit as edit;
using engine.input as input;

// Rich text's effects: looks, motions, reveals, text on a path and kinetic tags/tilt.

string Looks = "[size=44][fire][b]Fire[/b][/fire]  [chrome=gold][b]Gold[/b][/chrome]  [chrome][b]Chrome[/b][/chrome]  [emboss=#6ac][b]Emboss[/b][/emboss]  [inner=#000c x=3 y=4][b]Inner[/b][/inner]\n[hologram][b]Hologram[/b][/hologram]  [glitch][b]Glitch[/b][/glitch]  [neon=#f3c]Neon[/neon]  [rainbow][b]Rainbow[/b][/rainbow]  [shimmer]Shimmer[/shimmer]\n[mark]a highlighter stroke[/mark]  [spoiler]hidden until hovered[/spoiler]  [blink freq=3]blink[/blink][/size]";
string Motion = "[size=38][wave amp=5 freq=3]wave wave[/wave]  [shake amp=2]shake[/shake]  [tornado amp=4]tornado[/tornado]\n[pulse]pulse[/pulse]  [swing]swing[/swing]  [bounce amp=6]bounce[/bounce]  [spin]spin[/spin]\n[rotate=-8]turned as one[/rotate]  [skew=-0.3]leaning back[/skew]  [i]italic[/i][/size]";
string Typed = "[cursor][speed=30]Typing, [wait=0.4]with pauses. [reveal=drop]Dropping in, [/reveal][reveal=fade]fading in, [/reveal][reveal=jelly]jelly landing, [/reveal][reveal=dissolve]dissolving in, [/reveal][reveal=burn]burning in.[/reveal]";
string Ring = "[b]round and round the ring it goes •[/b] ";
string Wave = "[b]text bent along a sine wave, letters and all[/b]";
string Arch = "[b][color=gold]an arch over the top[/color][/b]";
string Beat = "[center][size=56][b][kick]KICK ON THE BEAT[/kick][/b][/size][/center]";
string Sung = "[center][speed=12][karaoke]karaoke sweeps across each letter as it is sung[/karaoke][/center]";
string Card = "[center][size=56][b]TILTED[/b][/size]\nin perspective[/center]";
string Deep = "[center][size=80][b][extrude]DEPTH[/extrude][/b][/size][/center]";

prefab Sky { FillsTarget; DrawOrder(0); }
prefab Panel { DrawRect; DrawOrder(1); }
prefab Words : rich.RichText { DrawOrder(2); }
prefab LongWords : rich.LongRichText { DrawOrder(2); }
prefab Note : edit.TextArea { DrawOrder(2); }

singleton Background : Sky { }

void Start()
{
    addPanel(float4(40, 30, 1080, 250));
    addPanel(float4(40, 300, 1080, 230));
    addPanel(float4(40, 550, 1080, 170));
    addPanel(float4(1140, 30, 740, 690));
    addPanel(float4(40, 740, 1840, 310));
    cmd.Spawn(Note, rich.longMarkup("Type here, ünïcode ★ and [lb]brackets[rb] welcome."), rich.RichStyle(size: 30),
        edit.RichEdit(multiline: true),
        DrawRect(float4(60, 1000, 1000, 40)));
    addLongWords(rich.longMarkup(Looks, LooksLength), 32, float4(70, 55, 1040, 220), 0);
    addLongWords(rich.longMarkup(Motion, MotionLength), 32, float4(70, 325, 1040, 200), 0);
    addLongWords(rich.longMarkup(Typed, TypedLength), 32, float4(70, 575, 1020, 130), 30);
    cmd.Spawn(Words, rich.markup(Ring, RingLength), rich.RichStyle(size: 30), DrawRect(float4(0, 0, 900, 40)),
        path.RichPath(a: float4(1330, 200, 120, -1.57), b: float4(6.2832, 0, 0, 0), speed: 60), path.RichOnArc, path.RichPathLoops);
    cmd.Spawn(Words, rich.markup(Arch, ArchLength), rich.RichStyle(size: 38), DrawRect(float4(0, 0, 480, 46)),
        path.RichPath(a: float4(1670, 310, 150, -3.14159), b: float4(3.14159, 0, 0, 0), align: 1), path.RichOnArc);
    cmd.Spawn(Words, rich.markup(Wave, WaveLength), rich.RichStyle(size: 34), DrawRect(float4(0, 0, 720, 40)),
        path.RichPath(a: float4(1160, 520, 1860, 520), b: float4(60, 1.5, 0, 0.2), align: 1), path.RichOnSine, path.RichPathBends);
    cmd.Spawn(Words, rich.markup(Beat, BeatLength), rich.RichStyle(size: 32), DrawRect(float4(60, 780, 620, 100)));
    cmd.Spawn(Words, rich.markup(Sung, SungLength), rich.RichStyle(size: 34, alwaysShown: true), DrawRect(float4(60, 930, 900, 60)));
    cmd.Spawn(Words, rich.markup(Card, CardLength), rich.RichStyle(size: 36), DrawRect(float4(1010, 790, 420, 140)),
        kinetic.RichTilt(angle: float2(0.35, -0.5), sway: float2(0.1, 0.15), rate: 0.2, focal: 900));
    cmd.Spawn(Words, rich.markup(Deep, DeepLength), rich.RichStyle(size: 32), DrawRect(float4(1420, 800, 440, 120)));
}

void addPanel(float4 rect) { cmd.Spawn(Panel, DrawRect(rect)); }

void addWords(rich.Markup words, float size, float4 rect, float charsPerSecond)
{
    cmd.Spawn(Words, words, rich.RichStyle(size: size, charsPerSecond: charsPerSecond), DrawRect(rect));
}

void addLongWords(rich.LongMarkup words, float size, float4 rect, float charsPerSecond)
{
    cmd.Spawn(LongWords, words, rich.RichStyle(size: size, charsPerSecond: charsPerSecond), DrawRect(rect));
}

void Frame()
{
    rich.Update();
    edit.Update();
}

colour SkyLook(Background, Pixel px) { return float4(lerp(float3(0.03, 0.04, 0.09), float3(0.07, 0.05, 0.12), px.uv.y), 1); }

colour PanelLook(Panel, in DrawRect r, Pixel px)
{
    float2 q = abs(px.local) - (r.rect.zw * 0.5 - 14);
    float d = length(max(q, 0)) - 14;
    return float4(0.11, 0.13, 0.2, saturate(0.5 - d));
}
