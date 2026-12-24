module learn.sounds;
using engine.sound;
using engine.sources as sources;
using engine.actions as actions;
using engine.input;
using engine.place as place;
using engine.text as text;

// engine.sound and engine.sources, seen from above. The white dot is the ear and goes with the mouse; three things go round and sound from where
// they are, each heard inside its ring. The song ticks on every beat, asked for ahead and played to the sample; a click rings a bell where the
// mouse is, and the song gives way to it.

sound Song = "Assets/Audio/test-track.wav";
sound Tick = "Assets/Audio/metronome.wav";
sound Hum = "Assets/Audio/Learn/hum.wav";
sound Water = "Assets/Audio/Learn/water.wav";
sound Bell = "Assets/Audio/Learn/bell.wav";

actions Sounds { Bell: MouseLeft, KeyB, PadSouth; UnderWater: KeySpace, PadWest; NextSong: KeyN; MuteSong: KeyM; PauseSong: KeyP; }

const float SongVolume = 0.5, Beat = 0.5, Ahead = 0.1;

component Orbit { float3 centre; float radius; float speed; float3 colour; uint index; }
prefab Screen { FillsTarget; DrawOrder(0); }
component Line { uint n; }
prefab Readout : text.TextLine { Line; DrawRect(float4(40, 24, 1840, 40)); DrawOrder(5); }
singleton Background : Screen { }
singleton Ear { sources.Ear; place.Position; }
singleton Show { float4 things[3]; float3 colours[3]; float rang; float2 bell; float ticked; bool under; bool muted; int nextBeat; }

void Start()
{
    cmd.Spawn(Readout, Line(0), text.makeText("", 22));
    cmd.Spawn(Readout, Line(1), text.makeText("", 22), DrawRect(float4(40, 58, 1840, 40)));
    cmd.Spawn(Orbit(float3(520, 420, 0), 200, 0.7, float3(1, 0.72, 0.3), 0), place.Position, sources.Source(Hum, volume: 0.7, near: 60, far: 420, fadeIn: 0.5));
    cmd.Spawn(Orbit(float3(1300, 380, 0), 160, -0.4, float3(0.35, 0.7, 1), 1), place.Position, sources.Source(Water, volume: 0.8, near: 80, far: 460, fadeIn: 0.5));
    cmd.Spawn(Orbit(float3(960, 820, 0), 420, 0.25, float3(0.75, 0.5, 1), 2), place.Position, sources.Source(Hum, volume: 0.6, pitch: 1.5, near: 40, far: 330, fadeIn: 0.5));
    Begin();
}

void Begin()
{
    playMusic(Song, SongVolume, -1);
    lowerUnder(MusicGroup, FirstOwnGroup, 0.25, 0.8);
}

void Frame() { MoveEar(); MoveThings(); PlayBeats(); Answer(); Write(); text.Layout(); }

void MoveEar(ref place.Position p, sources.Ear) { p.position = float3(Pointer.position * 1080 / screenSize.y, 0); }

void MoveThings(ref place.Position p, in Orbit o, in sources.Source s)
{
    p.position = o.centre + o.radius * float3(cos(gameTime * o.speed), sin(gameTime * o.speed), 0);
    Show.things[o.index] = float4(p.position.xy, s.near, s.far);
    Show.colours[o.index] = o.colour;
}

/// Asks for each beat's tick a tenth of a second ahead of it.
void PlayBeats()
{
    if (Music.playing == 0) return;
    if (Show.nextBeat * Beat < Music.position - Beat || Show.nextBeat * Beat > Music.position + 2 * Beat) Show.nextBeat = int(ceil(Music.position / Beat));
    if (Show.nextBeat * Beat > Music.position + Ahead) return;
    playSoundAt(Show.nextBeat * Beat, Tick, 0.5, Show.nextBeat % 4 == 0 ? 1.5 : 1);
    Show.nextBeat++;
}

void Answer()
{
    float2 at = Pointer.position * 1080 / screenSize.y;
    if (actions.pressed(Sounds.Bell)) {
        playSound(Bell, 0.8, 1, clamp(at.x / 960 - 1, -1, 1) * 0.8, FirstOwnGroup);
        Show.rang = gameTime;
        Show.bell = at;
    }
    if (actions.pressed(Sounds.UnderWater)) {
        Show.under = !Show.under;
        filterGroup(MusicGroup, LowPass, Show.under ? 500 : 20000, 0.4);
        filterGroup(EffectsGroup, LowPass, Show.under ? 500 : 20000, 0.4);
    }
    if (actions.pressed(Sounds.NextSong)) { playMusic(Song, SongVolume, Music.position > 10 ? 0 : 12, 2); Show.nextBeat = 0; }
    if (actions.pressed(Sounds.MuteSong)) { Show.muted = !Show.muted; muteGroup(MusicGroup, Show.muted); }
    if (actions.pressed(Sounds.PauseSong)) { if (Music.playing != 0) pauseMusic(); else resumeMusic(); }
}

void Write(ref text.Text t, in Line line)
{
    text.textClear(t);
    if (line.n == 0) {
        text.textAdd(t, "Click a bell    Space ");
        text.textAdd(t, Show.under ? "above water" : "under water");
    }
    else {
        text.textAdd(t, "Song: N another part    M mutes    P pauses    ");
        text.textAddFixed(t, max(Music.position, 0), 1);
        text.textAdd(t, " s");
    }
}

float ring(float2 p, float radius, float width) { return saturate(width - abs(length(p) - radius) + 0.5); }

colour BackgroundLook(Background, Pixel px)
{
    float2 p = px.uv * screenSize * 1080 / screenSize.y, ear = Pointer.position * 1080 / screenSize.y;
    float3 c = lerp(float3(0.045, 0.05, 0.075), float3(0.07, 0.065, 0.1), px.uv.y);
    for (uint i = 0; i < 3; i++) {
        float4 t = Show.things[i];
        float away = length(p - t.xy), loud = saturate((t.w - length(ear - t.xy)) / (t.w - t.z));
        c += Show.colours[i] * (0.10 * (0.3 + loud * loud) * sq(saturate((t.w - away) / (t.w - t.z))));
        c = lerp(c, Show.colours[i], 0.35 * ring(p - t.xy, t.w, 1));
        c = lerp(c, Show.colours[i], saturate(14 - away + 0.5));
    }
    float beat = exp(-6 * frac(max(Music.position, 0) / Beat));
    if (Music.playing != 0) c = lerp(c, float3(1, 1, 1), 0.5 * beat * ring(p - float2(1800, 980), 24 + 16 * (1 - beat), 3));
    float since = gameTime - Show.rang;
    if (Show.rang > 0) c = lerp(c, float3(1, 0.95, 0.7), exp(-3 * since) * ring(p - Show.bell, 500 * since, 2.5));
    c = lerp(c, float3(1, 1, 1), saturate(9 - length(p - ear) + 0.5));
    if (Show.under) c = lerp(c, float3(0.02, 0.16, 0.22), 0.35);
    return float4(c, 1);
}

float sq(float x) { return x * x; }
