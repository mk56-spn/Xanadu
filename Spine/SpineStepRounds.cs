using System;
using Xanadu.Slang.Spine;

namespace Xanadu.Spine;

/// <summary>
/// How many rounds of a <c>FixedStep</c>'s calls a frame records (Docs/xslang/frame-lists.md §7.1). The GPU owns the clock and lets a
/// round run only when a step is due (<see cref="SpineStepCode"/>), so this is a reckoning of the same arithmetic: a round too many
/// runs nothing, and one too few waits for the next frame. What the GPU says it still owes, and the speed it runs at, come back late.
/// </summary>
internal sealed class SpineStepRounds(int rate)
{
    /// <summary>The frames after a load that record a round to spare: the clock carried in may stand anywhere in its step.</summary>
    private const int Settling = 4;

    private uint _at;
    private bool _begun;
    private int _settling;
    private float _speed = 1f;
    private uint _owed;

    /// <summary>The world is made, carried in or put back: its clock is where that world's was.</summary>
    public void Restart() => (_begun, _speed, _owed) = (false, 1f, 0u);

    /// <summary>Takes in what a finished frame reported.</summary>
    public void Read(ReadOnlySpan<uint> header)
    {
        float speed = BitConverter.UInt32BitsToSingle(header[SpineWorldLayout.StepSpeedWord]);
        if (speed != _speed)
            _settling = Settling;
        (_speed, _owed) = (speed, header[SpineWorldLayout.StepsOwedWord]);
    }

    /// <summary>Puts the frame's time into <paramref name="uniform"/> and says how many rounds it records.</summary>
    public int Next(SpineClock clock, ref SpineFrameUniform uniform)
    {
        if (rate == 0)
            return 0;
        double second = (double)rate * SpineStepCode.Ticks;
        uint now = unchecked((uint)(long)Math.Round(clock.Time * second)), length = (uint)Math.Round(clock.Dt * second);
        (uniform.Ticks, uniform.FrameTicks, uniform.StepLength) = (now, length, 1f / rate);
        if (!_begun)
            (_begun, _at, _settling) = (true, unchecked(now - length - SpineStepCode.Ticks), Settling);
        int late = unchecked((int)(now - _at));
        if (!(_speed > 0f) || late < -second)
        {
            _at = now;
            return 1;
        }

        uint step = (uint)Math.Clamp(SpineStepCode.Ticks / _speed + 0.5f, 1f, (float)second);
        if (late > second)
            _at += (uint)((late - second) / step) * step;
        uint due = unchecked(now - _at) is var gone && (int)gone > 0 ? Math.Min(gone / step, SpineStepCode.MostRounds) : 0u;
        _at += due * step;
        uint spare = _settling > 0 || _speed != 1f ? 1u : 0u;
        _settling = Math.Max(_settling - 1, 0);
        return (int)Math.Min(due + _owed + spare, SpineStepCode.MostRounds);
    }
}
