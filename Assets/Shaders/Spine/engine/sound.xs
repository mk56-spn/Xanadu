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

outbox SoundCue soundCues[64];
outbox uint soundCount[1];   // cues asked this frame; past SoundMostCues the rest are dropped

/// One thread, first each frame: no cues yet.
system sound_begin
    once
{
    soundCount[0] = 0u;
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
