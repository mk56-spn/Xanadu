module engine.sound;

// Sounds a world asks the host to play. Any system calls soundPlay(Sound…, volume, pitch); the cues go out with the
// outboxes, and the host plays them when it reads them back (HostCore/SpineSounds.cs), a frame or so later. Each cue
// carries the frame it was asked in, so the host can say how long it took to be heard. A system that plays sounds runs
// after sound_begin, which empties the list each frame.

public const uint SoundMostCues = 64u;

// The sounds, numbered as the host's list is (SpineSounds.Files): the same order in both places.
public const uint SoundTick = 0u;
public const uint SoundHit = 1u;
public const uint SoundSelect = 2u;
public const uint SoundUp = 3u;
public const uint SoundDown = 4u;
public const uint SoundError = 5u;
public const uint SoundBack = 6u;

/// A sound to play: which, the frame it was asked in, a share of its volume, and its pitch (1: as recorded).
public struct SoundCue {
    uint sound;
    uint frame;
    float volume;
    float pitch;
};

outbox SoundCue soundCues[64];
outbox uint soundCount[1];   // cues asked this frame; past SoundMostCues the rest are dropped

/// One thread, first each frame: no cues yet.
system sound_begin
    once
{
    soundCount[0] = 0u;
}

/// Asks the host to play `sound` (a Sound… number) at a share of its volume and a pitch.
void soundPlay(uint sound, float volume, float pitch)
{
    uint slot;
    InterlockedAdd(soundCount[0], 1u, slot);
    if (slot >= SoundMostCues) return;
    SoundCue cue;
    cue.sound = sound;
    cue.frame = frameIndex;
    cue.volume = volume;
    cue.pitch = pitch;
    soundCues[slot] = cue;
}
