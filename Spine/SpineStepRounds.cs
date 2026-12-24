using System;
using System.Collections.Generic;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// How many rounds of a <c>FixedStep</c>'s calls a frame records (Docs/xslang/frame-lists.md §7.1). The GPU owns the clock and lets a
/// round run only when a step is due (<see cref="SpineStepCode"/>), so this is a reckoning of the same arithmetic: a round too many
/// runs nothing, and one too few waits for the next frame. Where the clock really stood, and its speed, come back with a finished frame,
/// and are reckoned on from there over the frames recorded since.
/// </summary>
internal sealed class SpineStepRounds(int rate)
{
    /// <summary>The frames after a load that record a round to spare: the clock carried in may stand anywhere in its step.</summary>
    private const int Settling = 4;

    private uint _at;
    private bool _begun;
    private int _settling;
    private float _speed = 1f;

    private double Second => (double)rate * SpineStepCode.Ticks;

    /// <summary>The world is made, carried in or put back: its clock is where that world's was.</summary>
    public void Restart() => (_begun, _speed) = (false, 1f);

    /// <summary>Takes in where a finished frame left the clock; <paramref name="after"/> are the frames recorded since, still to run.</summary>
    public void Read(ReadOnlySpan<uint> header, IReadOnlyList<SpineKeptFrame> after)
    {
        if (rate == 0 || !_begun)
            return;
        float speed = BitConverter.UInt32BitsToSingle(header[SpineWorldLayout.StepSpeedWord]);
        if (speed != _speed)
            _settling = Settling;
        (_speed, _at) = (speed, header[SpineWorldLayout.StepAtWord]);
        foreach (SpineKeptFrame frame in after)
            Due(frame.Uniform.Ticks);
    }

    /// <summary>Puts the frame's time into <paramref name="uniform"/> and says how many rounds it records.</summary>
    public int Next(SpineClock clock, ref SpineFrameUniform uniform)
    {
        if (rate == 0)
            return 0;
        uint now = unchecked((uint)(long)Math.Round(clock.Time * Second)), length = (uint)Math.Round(clock.Dt * Second);
        (uniform.Ticks, uniform.FrameTicks, uniform.StepLength) = (now, length, 1f / rate);
        if (!_begun)
            (_begun, _at, _settling) = (true, unchecked(now - length - SpineStepCode.Ticks), Settling);
        // The game may have set its speed in a frame that hasn't been heard of yet.
        int spare = _settling > 0 || _speed != 1f ? 1 : 0;
        _settling = Math.Max(_settling - 1, 0);
        return Math.Min(Due(now) + spare, SpineStepCode.MostRounds);
    }

    /// <summary>The steps a frame at <paramref name="now"/> runs, the clock moved on by them as the world does (<see cref="SpineStepCode"/>).</summary>
    private int Due(uint now)
    {
        int late = unchecked((int)(now - _at));
        if (!(_speed > 0f) || late < -Second)
        {
            _at = now;
            return 0;
        }

        uint step = (uint)Math.Clamp(SpineStepCode.Ticks / _speed + 0.5f, 1f, (float)Second);
        if (late > Second)
            _at += (uint)((late - Second) / step) * step;
        uint due = unchecked(now - _at) is var gone && (int)gone > 0 ? Math.Min(gone / step, SpineStepCode.MostRounds) : 0u;
        _at += due * step;
        return (int)due;
    }
}
