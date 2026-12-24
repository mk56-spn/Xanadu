using System;
using System.Collections.Generic;
using System.Linq;
using Xanadu.Audio;

namespace Xanadu.Host;

/// <summary>
/// The engine a world is heard through, opened at its first sound, and its groups: a bus each, set to what the world last said of them
/// (<c>engine.sound</c>'s <c>Mixer</c>).
/// </summary>
internal sealed class SoundMixer(Func<AudioEngine?> open) : IDisposable
{
    /// <summary>What a world says of a group, as <c>SoundGroup</c> in <c>engine.sound</c>.</summary>
    public readonly record struct Group(float Volume, float VolumeSeconds, uint Muted, uint Filter, float Hertz, float FilterSeconds, uint LoweredBy, float LowerTo, float Release);

    /// <summary><c>MusicGroup</c> in <c>engine.sound</c>.</summary>
    public const uint Music = 1;
    private const int Groups = 8;
    /// <summary>Voices heard at once in a group; past them the oldest gives way.</summary>
    private const int Voices = 128;

    private static readonly AudioFilterType[] Filters = [AudioFilterType.Bypass, AudioFilterType.LowPass, AudioFilterType.HighPass, AudioFilterType.BandPass];

    private readonly Group[] _said = [.. Enumerable.Repeat(Plain, Groups)];
    private readonly AudioBus?[] _buses = new AudioBus?[Groups];
    private readonly Lazy<AudioEngine?> _engine = new(open);
    private ulong _lastVoice;

    private static Group Plain => new(1, 0, 0, 0, 0, 0, 0, 1, 0);

    /// <summary>The engine, opened now if it wasn't; null when none can be. Callable from any thread.</summary>
    public AudioEngine? Engine => _engine.Value;

    /// <summary>The computer's own output; null when it has none.</summary>
    public static AudioEngine? OpenDevice()
    {
        try
        {
            return AudioEngine.Create(new AudioEngineOptions { Backend = AudioBackend.Auto, ShareMode = AudioShareMode.LowLatency, TargetPeriodMs = 4 });
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The bus of a group; one past the last is the first.</summary>
    public AudioBus? Bus(uint group)
    {
        if (_buses[0] is null && Engine is { } engine)
        {
            for (int g = 0; g < Groups; g++)
                _buses[g] = engine.CreateBus($"Group {g}", maxVoices: Voices);
            for (int g = 0; g < Groups; g++)
                Set(g, _said[g], Plain, atOnce: true);
        }
        return _buses[group < Groups ? group : 0];
    }

    /// <summary>A number no voice has had.</summary>
    public ulong NewVoice() => ++_lastVoice;

    /// <summary>What a frame said of the groups. No bus is made before something is heard.</summary>
    public void Say(ReadOnlySpan<Group> groups)
    {
        for (int g = 0; g < Math.Min(groups.Length, Groups); g++)
        {
            if (groups[g] == _said[g])
                continue;
            if (_buses[0] is not null)
                Set(g, groups[g], _said[g], atOnce: false);
            _said[g] = groups[g];
        }
    }

    /// <summary>Everything as a new world has it.</summary>
    public void Reset() => Say([.. Enumerable.Repeat(Plain, Groups)]);

    private void Set(int g, Group now, Group was, bool atOnce)
    {
        AudioBus bus = _buses[g]!;
        if (now.Volume != was.Volume)
            bus.SlideVolume(Math.Clamp(now.Volume, 0f, 1f), atOnce ? 0 : now.VolumeSeconds);
        if (now.Muted != was.Muted)
            bus.Muted = now.Muted != 0;
        if ((now.Filter, now.Hertz) != (was.Filter, was.Hertz))
            bus.Filter.Set(Filters[Math.Min(now.Filter, (uint)Filters.Length - 1)], now.Hertz, durationSeconds: atOnce ? 0 : now.FilterSeconds);
        if ((now.LoweredBy, now.LowerTo, now.Release) != (was.LoweredBy, was.LowerTo, was.Release))
            bus.Duck(now.LoweredBy == 0 ? null : _buses[Math.Min(now.LoweredBy, Groups) - 1], now.LowerTo, release: now.Release);
    }

    public void Dispose()
    {
        foreach (AudioBus? bus in _buses)
            bus?.Dispose();
        if (_engine.IsValueCreated)
            _engine.Value?.Dispose();
    }
}
