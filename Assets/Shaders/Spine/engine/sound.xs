module engine.sound;

// Sound effects and music, mixed in groups. Any system can call playSound; the host plays it when the frame's outboxes are read back,
// about a frame later (HostCore/SpineSounds.cs), each once however many readbacks are missed. One music track plays at a time. Control it
// with playMusic, stopMusic and so on. Music holds its state, updated before Frame. Sounds that go on, follow a thing or come from a place
// are in engine.sources.

/// `position` is the audible position in the track, in seconds, when this frame's input was read. Use it for drawing instead
/// of summing dt, which drifts from the audio, and judge input by its own `songTime` (engine.input). It is negative in a
/// lead-in, which runs in real time whatever the speed. After playMusic, until the host starts the track a frame or two
/// later, it is the start position.
/// `speed` is how many of the track's seconds pass in one of ours (setMusicSpeed).
public singleton Music {
    float position;
    uint playing;
    float speed = 1;
    uint changesPitch;
    float volume = 1;
    float volumeSeconds;
    MusicCommand commands[8];   // the last ones, each in the place of its number
    uint commandCount;
    uint placedBy;      // the last command that put the music somewhere else: a play, stop or seek
}

/// Whether the song time of a key press, release or pointer move is of the song as it plays now. It isn't when it happened
/// before the last playSong, seekMusic or stopMusic was carried out: `songTime` is then what the player heard, in the song
/// before or where that one was. `songCommand` comes with the input (engine.input).
public bool isInSong(uint songCommand) { return songCommand >= Music.placedBy; }

/// The key of a song in the player's library.
public struct Song { uint keyLo; uint keyHi; };
public bool operator==(Song a, Song b) { return a.keyLo == b.keyLo && a.keyHi == b.keyHi; }
public bool operator!=(Song a, Song b) { return a.keyLo != b.keyLo || a.keyHi != b.keyHi; }

/// A group of sounds: what the player's volume sliders are for, or what a pause muffles.
public const uint EffectsGroup = 0, MusicGroup = 1, MenuGroup = 2;
/// There are 8. From here on they are the game's own.
public const uint FirstOwnGroup = 3;
/// What filterGroup lets through: all of it, what is below a pitch, above it or around it.
public const uint NoFilter = 0, LowPass = 1, HighPass = 2, BandPass = 3;

struct SoundCue { uint sound; uint frame; float volume; float pitch; float pan; uint group; float songTime; uint songCommand; };
struct MusicCommand { uint op; uint sound; uint keyLo; uint keyHi; float volume; float seconds; float fade; };
struct MusicControl { float speed; uint changesPitch; float volume; float volumeSeconds; };
struct MusicState { float seconds; uint playing; uint done; };
struct SoundGroup { float volume; float volumeSeconds; uint muted; uint filter; float hertz; float filterSeconds; uint loweredBy; float lowerTo; float release; };

public singleton Mixer { bool made; SoundGroup groups[8]; }

inbox MusicState musicNow[1];
outbox SoundCue soundCues[256];    // a ring: number n is in place n % 256, so that a later frame's readback still has it
outbox uint soundCount[2];         // how many were ever asked for, and how many before this frame
outbox SoundGroup soundGroups[8];
outbox MusicCommand musicCmd[8];   // a ring too
outbox uint musicSeq[1];           // how many commands were ever given
outbox MusicControl musicControl[1];

const uint MusicPlay = 1, MusicStop = 2, MusicPause = 3, MusicResume = 4, MusicSeek = 5, MusicPlaySong = 6;

const float NoSongTime = -1e9;

/// Reads the music state and sends what the host is to keep to: the groups, the music's speed and volume, and the last commands again, for a
/// world put back from a snapshot.
void BeforeFrame()
{
    MusicState state = musicNow[0];
    bool done = state.done == Music.commandCount;
    Music.position = done ? state.seconds : Music.commands[(Music.commandCount + 7) % 8].seconds;
    Music.playing = done ? state.playing : 0;
    for (uint i = 0; i < 8; i++) musicCmd[i] = Music.commands[i];
    musicSeq[0] = Music.commandCount;
    sendControl();
    soundCount[1] = soundCount[0];
    makeGroups();
    for (uint i = 0; i < 8; i++) soundGroups[i] = Mixer.groups[i];
}

void sendControl()
{
    MusicControl control = { Music.speed, Music.changesPitch, Music.volume, Music.volumeSeconds };
    musicControl[0] = control;
}

void sendCommand(uint op, uint sound, Song song, float volume, float seconds, float fade)
{
    MusicCommand c = { op, sound, song.keyLo, song.keyHi, volume, seconds, fade };
    Music.commands[Music.commandCount % 8] = c;
    musicCmd[Music.commandCount % 8] = c;
    Music.commandCount++;
    musicSeq[0] = Music.commandCount;
    if (op != MusicPause && op != MusicResume) Music.placedBy = Music.commandCount;
    if (op == MusicPlay || op == MusicPlaySong) { Music.volume = volume; Music.volumeSeconds = 0; }
    sendControl();
    Music.position = seconds;
    Music.playing = 0;
}

/// Plays a song from the player's library, starting at `seconds`; -2 is a lead-in of 2 seconds. `volume` is 0..1. With a `fade` it rises
/// in that many seconds while the music before it dies away; without, that stops at once.
public void playSong(Song song, float volume, float seconds, float fade = 0) { sendCommand(MusicPlaySong, 0, song, volume, seconds, fade); }
/// Plays one of the program's sounds as music.
public void playMusic(uint sound, float volume, float seconds, float fade = 0) { Song none = { 0, 0 }; sendCommand(MusicPlay, sound, none, volume, seconds, fade); }
public void stopMusic(float fade = 0) { Song none = { 0, 0 }; sendCommand(MusicStop, 0, none, 0, 0, fade); }
public void pauseMusic() { Song none = { 0, 0 }; sendCommand(MusicPause, 0, none, 0, Music.position, 0); }
public void resumeMusic() { Song none = { 0, 0 }; sendCommand(MusicResume, 0, none, 0, Music.position, 0); }
public void seekMusic(float seconds) { Song none = { 0, 0 }; sendCommand(MusicSeek, 0, none, 0, seconds, 0); }
/// Takes the music to `volume` in `seconds`.
public void fadeMusic(float volume, float seconds) { Music.volume = volume; Music.volumeSeconds = seconds; sendControl(); }

/// Plays the music, and any played after it, at `speed` (0.25 to 4) from where it is. Its pitch stays as it is, or goes along
/// with the speed as on a record that turns faster when `changesPitch`.
public void setMusicSpeed(float speed, bool changesPitch = false) { Music.speed = speed; Music.changesPitch = changesPitch ? 1 : 0; sendControl(); }

/// Plays `sound` (a Sound… constant). `volume` is 0..1, `pitch` 1 is unchanged, `pan` is -1 left to 1 right. A sound is lost only
/// when 256 more are asked for before the next readback.
public void playSound(uint sound, float volume, float pitch = 1, float pan = 0, uint group = EffectsGroup)
{
    SoundCue cue = { sound, frameIndex, volume, pitch, pan, group, NoSongTime, 0 };
    sendCue(cue);
}

/// Plays `sound` at `songTime` seconds of the song that plays now, to the sample: a beat, a count-in, a note the game plays by itself. Ask
/// at least a twentieth of a second ahead. It waits through a pause and is dropped when another song is played, or the music goes elsewhere.
/// Never for what answers the player: a hit's sound comes from the press (playSound), and only when it was a hit.
public void playSoundAt(float songTime, uint sound, float volume, float pitch = 1, float pan = 0, uint group = EffectsGroup)
{
    SoundCue cue = { sound, frameIndex, volume, pitch, pan, group, songTime, Music.placedBy };
    sendCue(cue);
}

void sendCue(SoundCue cue)
{
    uint number;
    InterlockedAdd(soundCount[0], 1, number);
    soundCues[number % 256] = cue;
}

/// The groups as a world begins with them. A game's Start may set them before the first frame.
void makeGroups()
{
    if (Mixer.made) return;
    Mixer.made = true;
    for (uint i = 0; i < 8; i++) { Mixer.groups[i].volume = 1; Mixer.groups[i].lowerTo = 1; }
}

/// Takes a group to `volume`, 0..1, in `seconds`.
public void setGroupVolume(uint group, float volume, float seconds = 0) { makeGroups(); Mixer.groups[group].volume = volume; Mixer.groups[group].volumeSeconds = seconds; }
/// Silences a group, whose sounds run on, or lets it be heard again.
public void muteGroup(uint group, bool muted) { makeGroups(); Mixer.groups[group].muted = muted ? 1 : 0; }
/// Lets through what `filter` (LowPass, …) says around `hertz`, going there in `seconds`: LowPass at 600 is what is heard under water.
public void filterGroup(uint group, uint filter, float hertz = 20000, float seconds = 0)
{
    makeGroups();
    Mixer.groups[group].filter = filter;
    Mixer.groups[group].hertz = hertz;
    Mixer.groups[group].filterSeconds = seconds;
}
/// Lowers a group to `to` whenever one of the group `under` is heard, and lets it rise again in `release` seconds. The group itself as `under` ends it.
public void lowerUnder(uint group, uint under, float to = 0.4, float release = 0.4)
{
    makeGroups();
    Mixer.groups[group].loweredBy = under == group ? 0 : under + 1;
    Mixer.groups[group].lowerTo = to;
    Mixer.groups[group].release = release;
}

/// The first of the sounds the host loaded with a file the world opened (engine.osu), past those the program names.
public const uint LoadedSounds = 0x10000;

public sound SoundHit = "Assets/Audio/Gameplay/hit.flac";
public sound SoundSelect = "Assets/Audio/Ui/menu-select.flac";
public sound SoundUp = "Assets/Audio/Ui/menu-up.flac";
public sound SoundDown = "Assets/Audio/Ui/menu-down.flac";
public sound SoundBack = "Assets/Audio/Ui/menu-back.flac";
