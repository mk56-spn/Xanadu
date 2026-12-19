module engine.sound;

// Sounds a world asks the host to play. Any system calls soundPlay(Sound…, volume, pitch), or soundPlayAt with where
// it happens across the screen (soundPan turns an x into the pan); the cues go out with the
// outboxes, and the host plays them when it reads them back (HostCore/SpineSounds.cs), a frame or so later. Each cue
// carries the frame it was asked in, so the host can say how long it took to be heard. A system that plays sounds runs
// after sound_begin, which empties the list each frame.

public const uint SoundMostCues = 64u;

// The engine's sounds. A sound is a name for a file the host plays: `sound Name = "file";` anywhere in a program
// (a game adds its own), numbered across the program as the compiler meets them; the plan lists the files.
public sound SoundTick = "Assets/Audio/Ui/textentry-type.flac";
public sound SoundHit = "Assets/Audio/Gameplay/hit.flac";
public sound SoundSelect = "Assets/Audio/Ui/menu-select.flac";
public sound SoundUp = "Assets/Audio/Ui/menu-up.flac";
public sound SoundDown = "Assets/Audio/Ui/menu-down.flac";
public sound SoundError = "Assets/Audio/Ui/menu-error.flac";
public sound SoundBack = "Assets/Audio/Ui/menu-back.flac";

/// A sound to play: which, the frame it was asked in, a share of its volume, its pitch (1: as recorded) and where it
/// sits left to right (-1 left, 0 centre, 1 right).
public struct SoundCue {
    uint sound;
    uint frame;
    float volume;
    float pitch;
    float pan;
};

/// Music track commands: play (1), stop (2), pause (3), resume (4), seek (5), play a song of the library (6).
public const uint MusicNone     = 0u;
public const uint MusicPlay     = 1u;
public const uint MusicStop     = 2u;
public const uint MusicPause    = 3u;
public const uint MusicResume   = 4u;
public const uint MusicSeek     = 5u;
public const uint MusicPlaySong = 6u;

/// A song of the game's song library, named by the key of its catalog slug or id (SongKeys in Core): data names it
/// (a pool Buffer filled from a shader data file), never a hard-coded path.
public struct MusicTrack {
    uint keyLo;
    uint keyHi;
};

/// A music track command sent to the host's streaming track player (one per frame).
public struct MusicCmd {
    uint op;
    uint sound;
    uint keyLo;
    uint keyHi;
    float volume;
    float seconds;
};

outbox SoundCue soundCues[64];
outbox uint soundCount[1];   // cues asked this frame; past SoundMostCues the rest are dropped
outbox MusicCmd musicCmd[1];
outbox uint musicSeq[1];     // the count of music commands, so a readback the host missed never drops one

// The last music command and how many were asked: the world's own state, so it survives a recompile and a snapshot. The
// outboxes only carry it out.
pool Buffer musicRequested[1] { type: MusicCmd, rows: 1 };
pool Buffer musicRequestedSeq[1] { type: uint, rows: 1 };

/// One thread, first each frame: clears the sound cues, and sends the last music command again.
public system sound_begin
    once
{
    soundCount[0] = 0u;
    musicSeq[0] = musicRequestedSeq[0];
    musicCmd[0] = musicRequested[0];
}

/// Where the host has the music: the seconds into the track heard now, whether it plays, and the last command it did.
public struct MusicNow {
    float seconds;
    uint playing;
    uint seq;
};

inbox MusicNow musicNow[1];

/// Whether the host has done the last music command asked for; it takes a frame or two.
bool musicReady()
{
    return musicNow[0].seq == musicRequestedSeq[0];
}

/// The song's clock: the seconds into the track being heard, which what is drawn and judged runs on. Never sum dt for it: the
/// two drift apart. From a musicPlay until the host starts it, the place it will start at.
public float musicTime()
{
    return musicReady() ? musicNow[0].seconds : musicRequested[0].seconds;
}

/// Whether the track plays: false before it starts, paused, stopped and past its end.
bool musicPlaying()
{
    return musicReady() && musicNow[0].playing != 0u;
}

void musicSend(uint op, uint sound, float volume, float seconds)
{
    MusicCmd cmd;
    cmd.op = op;
    cmd.sound = sound;
    cmd.keyLo = 0u;
    cmd.keyHi = 0u;
    cmd.volume = volume;
    cmd.seconds = seconds;
    musicRequested[0] = cmd;
    musicRequestedSeq[0] = musicRequestedSeq[0] + 1u;
    musicCmd[0] = cmd;
    musicSeq[0] = musicRequestedSeq[0];
}

void musicSendSong(uint op, MusicTrack song, float volume, float seconds)
{
    MusicCmd cmd;
    cmd.op = op;
    cmd.sound = 0u;
    cmd.keyLo = song.keyLo;
    cmd.keyHi = song.keyHi;
    cmd.volume = volume;
    cmd.seconds = seconds;
    musicRequested[0] = cmd;
    musicRequestedSeq[0] = musicRequestedSeq[0] + 1u;
    musicCmd[0] = cmd;
    musicSeq[0] = musicRequestedSeq[0];
}

/// Asks the host to stream `sound` (a Sound… number) from the start at `volume`.
void musicPlay(uint sound, float volume)
{
    musicPlayAt(sound, volume, 0.0);
}

/// Asks the host to stream `sound` starting at `seconds` at `volume`.
void musicPlayAt(uint sound, float volume, float seconds)
{
    musicSend(MusicPlay, sound, volume, seconds);
}

/// Asks the host to stream the library song `song` (a MusicTrack, from data) from the start at `volume`.
public void musicPlaySong(MusicTrack song, float volume)
{
    musicPlaySongAt(song, volume, 0.0);
}

/// Asks the host to stream the library song `song` starting at `seconds` at `volume`.
void musicPlaySongAt(MusicTrack song, float volume, float seconds)
{
    musicSendSong(MusicPlaySong, song, volume, seconds);
}

/// Stops any streaming music track.
void musicStop()
{
    musicSend(MusicStop, 0u, 0.0, 0.0);
}

/// Pauses the streaming music track.
void musicPause()
{
    musicSend(MusicPause, 0u, 0.0, 0.0);
}

/// Resumes a paused music track.
void musicResume()
{
    musicSend(MusicResume, 0u, 0.0, 0.0);
}

/// Seeks the streaming music track to `seconds`.
void musicSeek(float seconds)
{
    musicSend(MusicSeek, 0u, 0.0, seconds);
}

/// Asks the host to play `sound` (a Sound… number) at a share of its volume and a pitch, in the middle.
public void soundPlay(uint sound, float volume, float pitch)
{
    soundPlayAt(sound, volume, pitch, 0.0);
}

/// The pan of a point `x` across a screen `width` wide: -1 at its left edge, 1 at its right, kept a little off the
/// edges so nothing sounds in one ear only.
public float soundPan(float x, float width)
{
    return clamp(x / width * 2.0 - 1.0, -1.0, 1.0) * 0.8;
}

/// Asks the host to play `sound` at a share of its volume, a pitch and a pan (-1 left .. 1 right; soundPan).
public void soundPlayAt(uint sound, float volume, float pitch, float pan)
{
    uint slot;
    InterlockedAdd(soundCount[0], 1u, slot);
    if (slot >= SoundMostCues) return;
    SoundCue cue;
    cue.sound = sound;
    cue.frame = frameIndex;
    cue.volume = volume;
    cue.pitch = pitch;
    cue.pan = pan;
    soundCues[slot] = cue;
}
