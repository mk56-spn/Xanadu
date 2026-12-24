module ar_infinity.marathon;
using ar_infinity.map as map;
using ar_infinity.draw as draw;
using engine.actions as actions;
using engine.sound;
using engine.osu as osu;
using ar_infinity.osu_map as taken;
using ar_infinity.map_list as maps;
using ar_infinity.map_settings as look;
using ar_infinity.sound_settings as heard;
using ar_infinity.flashlight_settings as flashlight;
using ar_infinity.kiai as kiai;
using ar_infinity.kiai_settings as chorus;
using ar_infinity.breaks as breaks;
using ar_infinity.break_settings as rest;
using ar_infinity.combo as combo;
using ar_infinity.hud as hud;
using ar_infinity.apex_particles as embers;
using ar_infinity.winter_particles as snow;
using ar_infinity.apex_settings as apexLook;
using ui.setting_rows as rows;
using ui.key_rows as keys;
using ui.ui2d as ui;
using ui.slider as slider;
using ui.side_popup as side;
using ui.aero as aero;

// An osu! map with its song, at an approach rate of minus infinity: the whole map is on the screen from the first frame, and an
// autoplay taps it in time with the music. How it is drawn is in ar_infinity/draw.
//
// It plays any .osz file put in user://beatmaps (~/.local/share/xanadu/beatmaps): the newest one's biggest difficulty first, and the
// others from the list in the popup.
//
// Tab opens the popup with ar_infinity/map_list and the settings: ar_infinity/map_settings, ar_infinity/sound_settings, ar_infinity/flashlight_settings,
// ar_infinity/kiai_settings and ar_infinity/break_settings each add their own, and ui/aero draws it.
//
// Keys to start with (the popup's settings show those they are on now): 1 the solid skin, 2 the see-through skin, 3 approach circles that take the whole song or (as in osu!) forever,
// 4 hides approach circles or shows them, 5 the cursor, 6 the hit sounds, 7 the flashlight, 8 kiai time, 9 the dimming and timer of breaks,
// 0 the next skin, C the combo, T Half Time, D Double Time, N Nightcore,
// Space pause, Left and Right 30 seconds, R from the start.

[Default(0)] uniform float startAt;      // seconds into the song to start from
[Default(0)] uniform float songSpeed;    // above 0: without the song, at this speed
[Default(-1)] uniform float holdAt;      // a moment of the song to go to and stay at
[Default(-1)] uniform float stopAt;      // without the song: a moment to stay at once it gets there

actions Song { Pause: KeySpace; Back30Seconds: KeyLeft; On30Seconds: KeyRight; FromTheStart: KeyR; }

const float LeadIn = 2, SkipLeadIn = 0.3;

/// The song starts from `from` once `lead` has run out and the pile is there.
singleton Player { float from; float lead; bool started; float volume; uint maps; float lastHold = -1; uint restarts; uint waits; float played; }
outbox uint report[16];

void Start()
{
    combo.MakeLabel();
    hud.MakeLabel();
    embers.MakeParticles();
    snow.MakeSnow();
    kiai.MakeStars();
    BuildSettings();
}

void BuildSettings() 
{
    maps.build(side.SidePopup);
    look.build(side.SidePopup);
    apexLook.build(side.SidePopup);
    heard.build(side.SidePopup);
    flashlight.build(side.SidePopup);
    chorus.build(side.SidePopup);
    rest.build(side.SidePopup);
    Entity group = rows.addGroup(side.SidePopup, "Keys", rows.IconList);
    cmd.SpawnChild(group, keys.KeyNote);
    cmd.SpawnChild(group, keys.KeyTable);
    cmd.SpawnChild(group, keys.ResetAllButton, ui.buttonText("Reset all"));
}

/// A new map plays from its start, and the first from `startAt`.
void StartMap()
{
    if (Music.playing != 0) stopMusic();
    playFrom(Player.maps == 0 ? startAt : 0, LeadIn);
    Player.maps++;
    Player.lastHold = -1;
}

void Frame()
{
    ui.HandleInput();
    keys.HandleInput();
    aero.Dress();
    side.HandleInput();
    slider.HandleInput();
    maps.Apply();
    if (osu.Maps.mapArrived != 0 && osu.Maps.found != 0) TakeMap();
    look.Apply();
    if (taken.Taken.ready && taken.Taken.hr != draw.Wanted.hr) taken.ApplyHardRock();
    heard.Apply();
    flashlight.Apply();
    chorus.Apply();
    rest.Apply();
    apexLook.Apply();
    UpdateClock();
    draw.DrawMap();
    embers.Update();
    snow.Update();
    kiai.Update();
    breaks.Update();
    combo.Update();
    hud.Update();
    PlayHits();
    Report();
    rows.UpdateValues();
    ui.Layout();
}

void TakeMap()
{
    taken.Take();
    StartMap();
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
    playSong(taken.Taken.song, Player.volume, from);
}

void UpdateClock()
{
    float speed = songSpeed > 0 ? songSpeed : look.modSpeed();
    draw.Wanted.speed = speed;
    setMusicSpeed(speed, look.SpeedMod.on == look.Nightcore);

    if (holdAt != Player.lastHold) { Player.lastHold = holdAt; if (holdAt >= 0) playFrom(holdAt, 0); }
    int skip = (actions.pressed(Song.On30Seconds) ? 1 : 0) - (actions.pressed(Song.Back30Seconds) ? 1 : 0);
    if (skip != 0) { stopMusic(); playFrom((Player.started ? draw.Song.time : Player.from) + skip * 30, SkipLeadIn); }
    if (actions.pressed(Song.FromTheStart)) { stopMusic(); playFrom(0, LeadIn); }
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
            float to = time + min(dt, 0.1) * speed;
            time = time <= stopAt ? min(to, stopAt) : to;
            draw.Wanted.restart = time > map.Map.lastEnd + 1.5 * max(speed, 1);
        }
        else {
            if (actions.pressed(Song.Pause)) { if (Music.playing != 0) pauseMusic(); else resumeMusic(); }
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

const float NormalQuiet = 0.038;         // seconds of silence hitnormal starts with in the skin this was made with: the first of a map's sounds

/// The first hit sound after `time`.
uint hitAfter(float time)
{
    uint low = 0, high = taken.Taken.hits;
    while (low < high) { uint mid = (low + high) / 2; if (osu.osuHits[mid].time > time) high = mid; else low = mid + 1; }
    return low;
}

/// Plays the hits the song came to since the last frame. After a skip or a stall those in between are left out.
/// The sounds themselves keep their speed, so their lead and their silence take more of a faster song.
void PlayHits()
{
    float speed = draw.Wanted.speed, quiet = NormalQuiet * speed;
    float from = Player.played, to = draw.Song.time + heard.Sound.lead * speed;
    Player.played = to;
    if (!heard.Sound.hits || songSpeed > 0 || Music.playing == 0 || !draw.Song.playing || to <= from || to - from > 0.1 * max(speed, 1)) return;
    for (uint i = hitAfter(from); i < taken.Taken.hits && osu.osuHits[i].time <= to + quiet; i++) {
        osu.MapHit h = osu.osuHits[i];
        uint sound = heard.Sound.own && h.own != osu.NoSound ? h.own : h.skin;
        float time = sound == 0 ? h.time - quiet : h.time;
        if (time > from && time <= to) osu.playMapSound(sound, h.volume * heard.Sound.hitVolume);
    }
}

void Report()
{
    report[0] = asuint(draw.Song.time); report[1] = draw.Song.playing ? 1 : 0; report[2] = map.Map.many; report[3] = asuint(map.Map.lastEnd);
    report[4] = draw.Cache.waits; report[5] = draw.Lists.most; report[6] = draw.Song.next; report[7] = draw.Song.restarts; report[8] = draw.Song.first;
}
