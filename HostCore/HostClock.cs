namespace Xanadu.Host;

/// <summary>
/// The time motion runs on, the shader's <c>time</c> and the UI's seconds clock alike. It moves with real time but
/// by no more than <see cref="MaxStep"/> a frame, so start-up, building a screen or any other hitch doesn't eat the
/// motion that began just before it.
/// </summary>
internal sealed class HostClock
{
    private const float MaxStep = 1f / 20f;

    private long _last = System.Diagnostics.Stopwatch.GetTimestamp();

    // A double: very short frames would be lost on a float that has run for an hour.
    private double _seconds;

    public float Seconds => (float)_seconds;

    /// <summary>Moves the clock on to <paramref name="at"/>, when the frame's input was read; returns the real seconds since the last step.</summary>
    public float Step(long at)
    {
        float delta = (float)System.Diagnostics.Stopwatch.GetElapsedTime(_last, at).TotalSeconds;
        _last = at;
        _seconds += Math.Min(delta, MaxStep);
        return delta;
    }
}
