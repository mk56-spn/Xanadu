module engine.sound;

// Sound effects and music. Any system can call playSound; the host plays it when the frame's outboxes are read back, about a
// frame later (HostCore/SpineSounds.cs). One music track plays at a time. Control it with playMusic, stopMusic and so on.
// Music holds its state, updated before Frame.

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
    MusicCommand command;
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

struct SoundCue { uint sound; uint frame; float volume; float pitch; float pan; };
struct MusicCommand { uint op; uint sound; uint keyLo; uint keyHi; float volume; float seconds; };
struct MusicSpeed { float speed; uint changesPitch; };
struct MusicState { float seconds; uint playing; uint done; };

inbox MusicState musicNow[1];
outbox SoundCue soundCues[64];
outbox uint soundCount[1];
outbox MusicCommand musicCmd[1];
outbox uint musicSeq[1];   // number of commands sent, so the host can tell when it missed one
outbox MusicSpeed musicSpeed[1];

const uint MusicPlay = 1, MusicStop = 2, MusicPause = 3, MusicResume = 4, MusicSeek = 5, MusicPlaySong = 6;

/// Reads the music state, resends the last command and clears the sound list, all in one dispatch.
void BeforeFrame()
{
    MusicState state = musicNow[0];
    bool done = state.done == Music.commandCount;
    Music.position = done ? state.seconds : Music.command.seconds;
    Music.playing = done ? state.playing : 0;
    musicCmd[0] = Music.command;
    musicSeq[0] = Music.commandCount;
    MusicSpeed speed = { Music.speed, Music.changesPitch };
    musicSpeed[0] = speed;
    soundCount[0] = 0;
}

void sendCommand(uint op, uint sound, Song song, float volume, float seconds)
{
    MusicCommand c = { op, sound, song.keyLo, song.keyHi, volume, seconds };
    Music.command = c;
    Music.commandCount++;
    if (op != MusicPause && op != MusicResume) Music.placedBy = Music.commandCount;
    Music.position = seconds;
    Music.playing = 0;
}

/// Plays a song from the player's library, starting at `seconds`; -2 is a lead-in of 2 seconds. `volume` is 0..1.
public void playSong(Song song, float volume, float seconds) { sendCommand(MusicPlaySong, 0, song, volume, seconds); }
/// Plays one of the program's sounds as music.
public void playMusic(uint sound, float volume, float seconds) { Song none = { 0, 0 }; sendCommand(MusicPlay, sound, none, volume, seconds); }
public void stopMusic() { Song none = { 0, 0 }; sendCommand(MusicStop, 0, none, 0, 0); }
public void pauseMusic() { Song none = { 0, 0 }; sendCommand(MusicPause, 0, none, 0, Music.position); }
public void resumeMusic() { Song none = { 0, 0 }; sendCommand(MusicResume, 0, none, 0, Music.position); }
public void seekMusic(float seconds) { Song none = { 0, 0 }; sendCommand(MusicSeek, 0, none, 0, seconds); }

/// Plays the music, and any played after it, at `speed` (0.25 to 4) from where it is. Its pitch stays as it is, or goes along
/// with the speed as on a record that turns faster when `changesPitch`.
public void setMusicSpeed(float speed, bool changesPitch = false) { Music.speed = speed; Music.changesPitch = changesPitch ? 1 : 0; }

/// Plays `sound` (a Sound… constant). `volume` is 0..1, `pitch` 1 is unchanged, `pan` is -1 left to 1 right. At most 64
/// sounds play per frame; the rest are dropped.
public void playSound(uint sound, float volume, float pitch = 1, float pan = 0)
{
    uint slot;
    InterlockedAdd(soundCount[0], 1, slot);
    if (slot >= 64) return;
    SoundCue cue = { sound, frameIndex, volume, pitch, pan };
    soundCues[slot] = cue;
}

/// The first of the sounds the host loaded with a file the world opened (engine.osu), past those the program names.
public const uint LoadedSounds = 0x10000;

public sound SoundHit = "Assets/Audio/Gameplay/hit.flac";
public sound SoundSelect = "Assets/Audio/Ui/menu-select.flac";
public sound SoundUp = "Assets/Audio/Ui/menu-up.flac";
public sound SoundDown = "Assets/Audio/Ui/menu-down.flac";
public sound SoundBack = "Assets/Audio/Ui/menu-back.flac";
