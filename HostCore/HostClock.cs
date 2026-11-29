namespace Xanadu.Host;

/// <summary>
/// The time motion runs on, the shader's <c>time</c> and the UI's seconds clock alike. It moves with real time but
/// by no more than <see cref="MaxStep"/> a frame, so start-up, building a screen or any other hitch doesn't eat the
/// motion that began just before it.
/// </summary>
internal sealed class HostClock
{
    private const float MaxStep = 1f / 20f;

    private DateTime _last = DateTime.UtcNow;

    // A double: very short frames would be lost on a float that has run for an hour.
    private double _seconds;

    public float Seconds => (float)_seconds;

    /// <summary>Moves the clock on; returns the real seconds since the last step.</summary>
    public float Step()
    {
        DateTime now = DateTime.UtcNow;
        float delta = (float)(now - _last).TotalSeconds;
        _last = now;
        _seconds += Math.Min(delta, MaxStep);
        return delta;
    }
}
