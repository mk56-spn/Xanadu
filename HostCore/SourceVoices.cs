using System;
using System.Collections.Generic;
using System.Linq;
using Xanadu.Audio;
using Xanadu.GpuBridge;

namespace Xanadu.Host;

/// <summary>
/// The sounds that go on as long as their entity does (<c>engine.sources</c>): each frame says all that are to be heard, so a voice begins
/// when its entity is first among them, follows what is said of it, and ends when it is gone.
/// </summary>
internal sealed class SourceVoices(SoundMixer mixer, Func<uint, AudioSample?> sample)
{
    private readonly record struct Row(uint Id, uint Gen, uint Sound, uint Group, float Volume, float Pitch, float Pan, float FadeIn, float FadeOut, uint Once);

    /// <summary>What a frame said.</summary>
    public readonly ref struct Asked
    {
        internal ReadOnlySpan<byte> Rows { get; init; }
        internal int Count { get; init; }
    }

    private sealed class Voice
    {
        public ulong Id;
        public Row Said;
        public uint HeardIn;
    }

    private static readonly OutboxId<Row> Sources = new("soundSources");
    private static readonly OutboxId<uint> SourceCount = new("soundSourceCount");

    /// <summary>A change is gone to in this long: longer than a frame, so that what moves every frame has no steps in it.</summary>
    private const double Glide = 0.02;

    private readonly Dictionary<(uint, uint), Voice> _voices = [];
    private uint _frame;

    public static Asked Read(IGpuBridge bridge)
    {
        ReadOnlySpan<uint> count = bridge.ReadOutbox(SourceCount);
        ReadOnlySpan<Row> rows = bridge.ReadOutbox(Sources);
        return new Asked { Rows = System.Runtime.InteropServices.MemoryMarshal.AsBytes(rows), Count = count.IsEmpty ? 0 : (int)Math.Min(count[0], (uint)rows.Length) };
    }

    public void Hear(Asked asked)
    {
        if (asked.Count == 0 && _voices.Count == 0)
            return;
        _frame++;
        ReadOnlySpan<Row> rows = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, Row>(asked.Rows);
        foreach (Row row in rows[..asked.Count])
            Hear(row);
        foreach (((uint, uint) entity, Voice voice) in _voices)
        {
            if (voice.HeardIn == _frame)
                continue;
            mixer.Engine?.StopVoice(voice.Id, Math.Max(0.003, voice.Said.FadeOut));
            _voices.Remove(entity);
        }
    }

    private void Hear(Row row)
    {
        if (_voices.TryGetValue((row.Id, row.Gen), out Voice? voice) && (voice.Said.Sound, voice.Said.Group) == (row.Sound, row.Group))
        {
            Row was = voice.Said;
            (voice.HeardIn, voice.Said) = (_frame, row);
            if ((row.Volume, row.Pitch, row.Pan) != (was.Volume, was.Pitch, was.Pan) && mixer.Engine is { } engine)
                engine.SetVoice(voice.Id, Volume(row), row.Pitch, row.Pan, Glide);
            return;
        }
        if (voice is not null)
            mixer.Engine?.StopVoice(voice.Id, Math.Max(0.003, voice.Said.FadeOut));
        _voices[(row.Id, row.Gen)] = voice = new Voice { Id = mixer.NewVoice(), Said = row, HeardIn = _frame };
        if (sample(row.Sound) is { } sound)
            mixer.Bus(row.Group)?.Play(sound, new AudioPlayOptions(Volume(row), row.Pitch, row.Pan, Priority: 1, Id: voice.Id, Loop: row.Once == 0, FadeInSeconds: row.FadeIn));
    }

    private static float Volume(Row row) => SpineSounds.Loudest * Math.Clamp(row.Volume, 0f, 1f);

    public void Stop()
    {
        foreach (Voice voice in _voices.Values)
            mixer.Engine?.StopVoice(voice.Id, 0.005);
        _voices.Clear();
    }
}
