module engine.sound;

// Sounds and the music. Any system plays a sound with playSound; the host plays it when the frame's outboxes come back, a
// frame or so later (HostCore/SpineSounds.cs). One music track plays at a time: a system that runs once asks for it with
// playMusic and the rest, and Music says where it is as the player hears it, ready before Frame.

/// The music: the seconds into the track being heard, which what is drawn and judged runs on (never sum dt for it: the two
/// drift apart), and whether it plays. From a playMusic until the host starts it, a frame or two, the place it will start at.
public singleton Music {
    float heard;
    uint playing;
    MusicCommand asked;
    uint asks;
}

/// The song time a press was made at: `ago` is its KeyPress's.
public float heardAt(Music m, float ago) { return m.playing != 0 ? m.heard - ago : m.heard; }

/// A song of the library, by its key.
public struct Song { uint keyLo; uint keyHi; };

struct SoundCue { uint sound; uint frame; float volume; float pitch; float pan; };
struct MusicCommand { uint op; uint sound; uint keyLo; uint keyHi; float volume; float seconds; };
struct MusicNow { float seconds; uint playing; uint done; };

inbox MusicNow musicNow[1];
outbox SoundCue soundCues[64];
outbox uint soundCount[1];
outbox MusicCommand musicCmd[1];
outbox uint musicSeq[1];   // how many commands were asked, so a readback the host missed loses none

const uint MusicPlay = 1, MusicStop = 2, MusicPause = 3, MusicResume = 4, MusicSeek = 5, MusicPlaySong = 6;

void BeforeFrame() { HearMusic(); }

/// The music's place taken in, and what the last frame asked of it sent again: one step does both, and empties the sounds.
void HearMusic(Music m)
{
    MusicNow now = musicNow[0];
    bool done = now.done == m.asks;
    m.heard = done ? now.seconds : m.asked.seconds;
    m.playing = done ? now.playing : 0;
    musicCmd[0] = m.asked;
    musicSeq[0] = m.asks;
    soundCount[0] = 0;
}

void ask(inout Music m, uint op, uint sound, Song song, float volume, float seconds)
{
    MusicCommand c = { op, sound, song.keyLo, song.keyHi, volume, seconds };
    m.asked = c;
    m.asks++;
    m.heard = seconds;
    m.playing = 0;
}

/// Streams a song of the library from `seconds` in, at a share of its volume.
public void playSong(inout Music m, Song song, float volume, float seconds) { ask(m, MusicPlaySong, 0, song, volume, seconds); }
/// Streams one of the program's own sounds as the music.
public void playMusic(inout Music m, uint sound, float volume, float seconds) { Song none = { 0, 0 }; ask(m, MusicPlay, sound, none, volume, seconds); }
public void stopMusic(inout Music m) { Song none = { 0, 0 }; ask(m, MusicStop, 0, none, 0, 0); }
public void pauseMusic(inout Music m) { Song none = { 0, 0 }; ask(m, MusicPause, 0, none, 0, m.heard); }
public void resumeMusic(inout Music m) { Song none = { 0, 0 }; ask(m, MusicResume, 0, none, 0, m.heard); }
public void seekMusic(inout Music m, float seconds) { Song none = { 0, 0 }; ask(m, MusicSeek, 0, none, 0, seconds); }

/// Plays `sound` (a Sound… number) at a share of its volume, a pitch (1: as recorded) and a pan (-1 left .. 1 right). The
/// 65th in a frame and later are dropped.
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
