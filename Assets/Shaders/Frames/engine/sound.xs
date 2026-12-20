module engine.sound;

// Sound effects and music. Any system can call playSound; the host plays it when the frame's outboxes are read back, about a
// frame later (HostCore/SpineSounds.cs). One music track plays at a time. Control it with playMusic, stopMusic and so on
// from a system that runs once. Music holds its state, updated before Frame.

/// `position` is the audible position in the track, in seconds. Use it for drawing and judging instead of summing dt, which
/// drifts from the audio. After playMusic, until the host starts the track a frame or two later, it is the start position.
public singleton Music {
    float position;
    uint playing;
    MusicCommand command;
    uint commandCount;
}

/// The music position at the time of a press. `secondsAgo` is from its KeyPress.
public float musicPositionAt(Music m, float secondsAgo) { return m.playing != 0 ? m.position - secondsAgo : m.position; }

/// The key of a song in the player's library.
public struct Song { uint keyLo; uint keyHi; };

struct SoundCue { uint sound; uint frame; float volume; float pitch; float pan; };
struct MusicCommand { uint op; uint sound; uint keyLo; uint keyHi; float volume; float seconds; };
struct MusicState { float seconds; uint playing; uint done; };

inbox MusicState musicNow[1];
outbox SoundCue soundCues[64];
outbox uint soundCount[1];
outbox MusicCommand musicCmd[1];
outbox uint musicSeq[1];   // number of commands sent, so the host can tell when it missed one

const uint MusicPlay = 1, MusicStop = 2, MusicPause = 3, MusicResume = 4, MusicSeek = 5, MusicPlaySong = 6;

void BeforeFrame() { ReadMusic(); }

/// Reads the music state, resends the last command and clears the sound list, all in one dispatch.
void ReadMusic(Music m)
{
    MusicState state = musicNow[0];
    bool done = state.done == m.commandCount;
    m.position = done ? state.seconds : m.command.seconds;
    m.playing = done ? state.playing : 0;
    musicCmd[0] = m.command;
    musicSeq[0] = m.commandCount;
    soundCount[0] = 0;
}

void sendCommand(inout Music m, uint op, uint sound, Song song, float volume, float seconds)
{
    MusicCommand c = { op, sound, song.keyLo, song.keyHi, volume, seconds };
    m.command = c;
    m.commandCount++;
    m.position = seconds;
    m.playing = 0;
}

/// Plays a song from the player's library, starting at `seconds`. `volume` is 0..1.
public void playSong(inout Music m, Song song, float volume, float seconds) { sendCommand(m, MusicPlaySong, 0, song, volume, seconds); }
/// Plays one of the program's sounds as music.
public void playMusic(inout Music m, uint sound, float volume, float seconds) { Song none = { 0, 0 }; sendCommand(m, MusicPlay, sound, none, volume, seconds); }
public void stopMusic(inout Music m) { Song none = { 0, 0 }; sendCommand(m, MusicStop, 0, none, 0, 0); }
public void pauseMusic(inout Music m) { Song none = { 0, 0 }; sendCommand(m, MusicPause, 0, none, 0, m.position); }
public void resumeMusic(inout Music m) { Song none = { 0, 0 }; sendCommand(m, MusicResume, 0, none, 0, m.position); }
public void seekMusic(inout Music m, float seconds) { Song none = { 0, 0 }; sendCommand(m, MusicSeek, 0, none, 0, seconds); }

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

public sound SoundHit = "Assets/Audio/Gameplay/hit.flac";
public sound SoundSelect = "Assets/Audio/Ui/menu-select.flac";
public sound SoundUp = "Assets/Audio/Ui/menu-up.flac";
public sound SoundDown = "Assets/Audio/Ui/menu-down.flac";
public sound SoundBack = "Assets/Audio/Ui/menu-back.flac";
