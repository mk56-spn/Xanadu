module ar_infinity.marathon;
using ar_infinity.map as map;
using ar_infinity.draw as draw;
using engine.input as input;
using engine.sound;
using ar_infinity.map_settings as look;
using ar_infinity.sound_settings as heard;
using ar_infinity.flashlight_settings as flashlight;
using ar_infinity.kiai as kiai;
using ar_infinity.kiai_settings as chorus;
using ar_infinity.breaks as breaks;
using ar_infinity.break_settings as rest;
using ui.setting_rows as rows;
using ui.ui2d as ui;
using ui.slider as slider;
using ui.side_popup as side;
using ui.aero as aero;

// A real osu! map with its song, at an approach rate of minus infinity: the whole map is on the screen from the first frame, and an
// autoplay taps it in time with the music. How it is drawn is in ar_infinity/draw.
//
// The map and song aren't in the repo. Tools/OsuMap/osu_to_xsd.py reads them from an .osz.
//
// Tab opens the popup with the settings: ar_infinity/map_settings, ar_infinity/sound_settings, ar_infinity/flashlight_settings,
// ar_infinity/kiai_settings and ar_infinity/break_settings each add their own, and ui/aero draws it.
//
// Keys: 1 the solid skin, 2 the see-through skin, 3 approach circles that take the whole song or (as in osu!) forever,
// 4 hides approach circles or shows them, 5 the cursor, 6 the hit sounds, 7 the flashlight, 8 kiai time, 9 the dimming and timer of breaks,
// Space pause, Left and Right 30 seconds, R from the start.

[Default(0)] uniform float startAt;      // seconds into the song to start from
[Default(0)] uniform float songSpeed;    // above 0: without the song, at this speed
[Default(-1)] uniform float holdAt;      // a moment of the song to go to and stay at
[Default(-1)] uniform float stopAt;      // without the song: a moment to stay at once it gets there

const float LeadIn = 2, SkipLeadIn = 0.3;

public sound Marathon = "user://ar_infinity/song.mp3";
public sound HitNormal = "user://ar_infinity/hitsounds/soft-hitnormal.wav";
public sound NormalWhistle = "user://ar_infinity/hitsounds/normal-hitwhistle.wav";
public sound NormalFinish = "user://ar_infinity/hitsounds/normal-hitfinish.wav";
public sound NormalClap = "user://ar_infinity/hitsounds/normal-hitclap.wav";
public sound SoftWhistle = "user://ar_infinity/hitsounds/soft-hitwhistle.wav";
public sound SoftFinish = "user://ar_infinity/hitsounds/soft-hitfinish.wav";
public sound SoftClap = "user://ar_infinity/hitsounds/soft-hitclap.wav";
public sound SoftTick = "user://ar_infinity/hitsounds/soft-slidertick.wav";

pool Buffer mapObjects { type: map.HitObject, rows: 10000, file: "osu/marathon_objects" };
pool Buffer mapCurves { type: float2, rows: 330000, file: "osu/marathon_curves" };
/// How many objects, the last one's start and the last end; the four combo colours; a slider's border.
pool Buffer mapInfo { type: float4, rows: 6, file: "osu/marathon_info" };

/// One sound of a hit: when, which (soundOf) and how loud. In order of time; unused rows are 0.
struct HitSound { float time; uint sound; float volume; }
pool Buffer mapHits { type: HitSound, rows: 32000, file: "osu/marathon_hits" };
pool Buffer mapKiai { type: kiai.Section, rows: 256, file: "osu/marathon_kiai" };
pool Buffer mapBreaks { type: breaks.Break, rows: 128, file: "osu/marathon_breaks" };

/// The song starts from `from` once `lead` has run out and the pile is there.
singleton Player { float from; float lead; bool started; float volume; float lastHold = -1; uint restarts; uint waits; uint hits; float played; }
outbox uint report[16];

void Start()
{
    ReadInfo();
    ReadObjects();
    ReadCurves();
    ReadKiai();
    ReadBreaks();
    map.MeasureRuns();
    kiai.MakeStars();
    BuildSettings();
}

void BuildSettings() 
{
    look.build(side.SidePopup);
    heard.build(side.SidePopup);
    flashlight.build(side.SidePopup);
    chorus.build(side.SidePopup);
    rest.build(side.SidePopup);
}

void ReadInfo()
{
    map.Map.many = uint(mapInfo[0].x);
    map.Map.lastStart = mapInfo[0].y;
    map.Map.lastEnd = mapInfo[0].z;
    for (uint i = 0; i < 4; i++) map.Map.colours[i] = mapInfo[1 + i];
    map.Map.border = mapInfo[5].rgb;
    Player.hits = 0;
    for (uint i = 0; i < 32000 && mapHits[i].volume > 0; i++) Player.hits++;
    playFrom(startAt, LeadIn);
}
[Threads(10000)] void ReadObjects(uint i) { map.objects[i] = mapObjects[i]; }
[Threads(330000)] void ReadCurves(uint i) { map.curves[i] = mapCurves[i]; }
[Threads(kiai.MostSections)] void ReadKiai(uint i) { kiai.sections[i] = mapKiai[i]; }
[Threads(breaks.MostBreaks)] void ReadBreaks(uint i) { breaks.breaks[i] = mapBreaks[i]; }

void Frame()
{
    ui.HandleInput();
    aero.Dress();
    side.HandleInput();
    slider.HandleInput();
    look.Apply();
    heard.Apply();
    flashlight.Apply();
    chorus.Apply();
    rest.Apply();
    UpdateClock();
    draw.DrawMap();
    kiai.Update();
    breaks.Update();
    PlayHits();
    Report();
    rows.UpdateValues();
    ui.Layout();
}

void playFrom(float time, float lead)
{
    Player.from = clamp(time, 0, map.Map.lastEnd);
    Player.lead = lead;
    Player.started = false;
    draw.Wanted.seek = true;
}

void startMusic(float from)
{
    Player.volume = heard.Sound.volume;
    playMusic(Marathon, Player.volume, from);
}

void UpdateClock()
{
    draw.Wanted.speed = songSpeed > 0 ? songSpeed : 1;

    if (holdAt != Player.lastHold) { Player.lastHold = holdAt; if (holdAt >= 0) playFrom(holdAt, 0); }
    int skip = (input.keyPressed(input.KeyRight) ? 1 : 0) - (input.keyPressed(input.KeyLeft) ? 1 : 0);
    if (skip != 0) { stopMusic(); playFrom((Player.started ? draw.Song.time : Player.from) + skip * 30, SkipLeadIn); }
    if (input.keyPressed(input.KeyR)) { stopMusic(); playFrom(0, LeadIn); }
    if (draw.Song.restarts != Player.restarts) {
        Player.restarts = draw.Song.restarts;
        Player.from = 0;
        Player.lead = LeadIn;
        Player.started = false;
    }

    float time = Player.started ? draw.Song.time : Player.from;
    if (holdAt < 0 && draw.Song.playing && map.Map.many > 0) {
        if (!Player.started) {
            Player.lead -= dt;
            if (Player.lead <= 0) { Player.started = true; if (songSpeed <= 0) startMusic(max(Player.from - heard.Sound.offset, 0)); }
        }
        else if (songSpeed > 0) {
            float to = time + min(dt, 0.1) * songSpeed;
            time = time <= stopAt ? min(to, stopAt) : to;
            draw.Wanted.restart = time > map.Map.lastEnd + 1.5 * max(songSpeed, 1);
        }
        else {
            if (input.keyPressed(input.KeySpace)) { if (Music.playing != 0) pauseMusic(); else resumeMusic(); }
            // After a stall the picture can have to wait for its lists. It goes on from where the music is by then.
            if (heard.Sound.volume != Player.volume && Music.playing != 0) startMusic(Music.position);
            float now = Music.position + heard.Sound.offset;
            if (draw.Cache.waits != Player.waits && now > time + 0.1) draw.Wanted.seek = true;
            time = max(time, now);
            draw.Wanted.restart = time > map.Map.lastEnd + 1.5 && Music.playing == 0;
        }
    }
    Player.waits = draw.Cache.waits;
    draw.Wanted.time = time;
}

uint soundOf(uint n)
{
    switch (n) {
        case 0: return HitNormal;
        case 1: return NormalWhistle;
        case 2: return NormalFinish;
        case 3: return NormalClap;
        case 4: return SoftWhistle;
        case 5: return SoftFinish;
        case 6: return SoftClap;
        default: return SoftTick;
    }
}
const float NormalQuiet = 0.038;         // seconds of silence hitnormal starts with in the skin this was made with

/// The first hit sound after `time`.
uint hitAfter(float time)
{
    uint low = 0, high = Player.hits;
    while (low < high) { uint mid = (low + high) / 2; if (mapHits[mid].time > time) high = mid; else low = mid + 1; }
    return low;
}

/// Plays the hits the song came to since the last frame. After a skip or a stall those in between are left out.
void PlayHits()
{
    float from = Player.played, to = draw.Song.time + heard.Sound.lead;
    Player.played = to;
    if (!heard.Sound.hits || songSpeed > 0 || Music.playing == 0 || !draw.Song.playing || to <= from || to - from > 0.1) return;
    for (uint i = hitAfter(from); i < Player.hits && mapHits[i].time <= to + NormalQuiet; i++) {
        HitSound h = mapHits[i];
        float time = h.sound == 0 ? h.time - NormalQuiet : h.time;
        if (time > from && time <= to) playSound(soundOf(h.sound), h.volume * heard.Sound.hitVolume);
    }
}

void Report()
{
    report[0] = asuint(draw.Song.time); report[1] = draw.Song.playing ? 1 : 0; report[2] = map.Map.many; report[3] = asuint(map.Map.lastEnd);
    report[4] = draw.Cache.waits; report[5] = draw.Lists.most; report[6] = draw.Song.next; report[7] = draw.Song.restarts; report[8] = draw.Song.first;
}
