module engine.sound;

// Sounds a world asks the host to play. Any system calls soundPlay(Sound…, volume, pitch), or soundPlayAt with where
// it happens across the screen (soundPan turns an x into the pan); the cues go out with the
// outboxes, and the host plays them when it reads them back (HostCore/SpineSounds.cs), a frame or so later. Each cue
// carries the frame it was asked in, so the host can say how long it took to be heard. A system that plays sounds runs
// after sound_begin, which empties the list each frame.

public const uint SoundMostCues = 64u;

// The engine's sounds. A sound is a name for a file the host plays: `sound Name = "file";` anywhere in a program
// (a game adds its own), numbered across the program as the compiler meets them; the plan lists the files.
sound SoundTick = "Assets/Audio/Ui/textentry-type.flac";
sound SoundHit = "Assets/Audio/Gameplay/hit.flac";
sound SoundSelect = "Assets/Audio/Ui/menu-select.flac";
sound SoundUp = "Assets/Audio/Ui/menu-up.flac";
sound SoundDown = "Assets/Audio/Ui/menu-down.flac";
sound SoundError = "Assets/Audio/Ui/menu-error.flac";
sound SoundBack = "Assets/Audio/Ui/menu-back.flac";

/// A sound to play: which, the frame it was asked in, a share of its volume, its pitch (1: as recorded) and where it
/// sits left to right (-1 left, 0 centre, 1 right).
public struct SoundCue {
    uint sound;
    uint frame;
    float volume;
    float pitch;
    float pan;
};

/// Music track commands: play (1), stop (2), pause (3), resume (4), seek (5).
public const uint MusicNone   = 0u;
public const uint MusicPlay   = 1u;
public const uint MusicStop   = 2u;
public const uint MusicPause  = 3u;
public const uint MusicResume = 4u;
public const uint MusicSeek   = 5u;

/// A music track command sent to the host's streaming track player (one per frame).
public struct MusicCmd {
    uint op;
    uint sound;
    float volume;
    float seconds;
};

outbox SoundCue soundCues[64];
outbox uint soundCount[1];   // cues asked this frame; past SoundMostCues the rest are dropped
outbox MusicCmd musicCmd[1];
outbox uint musicSeq[1];     // monotonic counter bumped on every music* call so skipped readback frames never drop a command

/// One thread, first each frame: clear per-frame SFX cues, keep the latest music command latched.
system sound_begin
    once
{
    list uint started[1];
    soundCount[0] = 0u;
    if (started[0] == 0u) {
        MusicCmd none;
        none.op = MusicNone;
        none.sound = 0u;
        none.volume = 0.0;
        none.seconds = 0.0;
        musicCmd[0] = none;
        musicSeq[0] = 0u;
        started[0] = 1u;
    }
}

void musicSend(uint op, uint sound, float volume, float seconds)
{
    MusicCmd cmd;
    cmd.op = op;
    cmd.sound = sound;
    cmd.volume = volume;
    cmd.seconds = seconds;
    musicCmd[0] = cmd;
    musicSeq[0] = musicSeq[0] + 1u;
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
void soundPlay(uint sound, float volume, float pitch)
{
    soundPlayAt(sound, volume, pitch, 0.0);
}

/// The pan of a point `x` across a screen `width` wide: -1 at its left edge, 1 at its right, kept a little off the
/// edges so nothing sounds in one ear only.
float soundPan(float x, float width)
{
    return clamp(x / width * 2.0 - 1.0, -1.0, 1.0) * 0.8;
}

/// Asks the host to play `sound` at a share of its volume, a pitch and a pan (-1 left .. 1 right; soundPan).
void soundPlayAt(uint sound, float volume, float pitch, float pan)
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
