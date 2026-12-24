using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Xanadu.Host;

/// <summary>
/// Where the song was at any moment, now or a while ago, on <see cref="Stopwatch.GetTimestamp"/>'s clock, the one input is
/// stamped on. It keeps the stretches the song ran in at one speed, or stood still, since a play, pause, seek or change of
/// speed each begin another; a key pressed before one is then placed where the song was, not where the change put it.
/// <para>Before its first second a song counts down in real time, whatever its speed.</para>
/// </summary>
internal sealed class SongClock
{
    /// <summary>Stretches kept: far more than are begun in the longest stall.</summary>
    private const int Most = 64;

    /// <param name="From">When it began.</param>
    /// <param name="KnownAt">When the song was last known to be at <paramref name="Seconds"/>.</param>
    /// <param name="Speed">The song's seconds in one of ours; 0 stands.</param>
    /// <param name="Command">The world's music command that had been done by then.</param>
    private readonly record struct Stretch(long From, long KnownAt, double Seconds, double Speed, uint Command);

    private readonly List<Stretch> _stretches = [new(long.MinValue, 0, 0, 0, 0)];

    /// <summary>From <paramref name="at"/> on the song is at <paramref name="seconds"/> and goes on at <paramref name="speed"/>.</summary>
    public void Begin(long at, double seconds, double speed, uint command)
    {
        if (_stretches.Count == Most)
            _stretches.RemoveAt(0);
        _stretches.Add(new Stretch(at, at, seconds, speed, command));
    }

    /// <summary>The song is known to be at <paramref name="seconds"/> at <paramref name="at"/>, in the stretch it is in.</summary>
    public void Know(long at, double seconds) => _stretches[^1] = _stretches[^1] with { KnownAt = at, Seconds = seconds };

    /// <summary>Where the song was at <paramref name="at"/>, and the last music command done by then.</summary>
    public (double Seconds, uint Command) At(long at)
    {
        int i = _stretches.Count - 1;
        while (i > 0 && _stretches[i].From > at)
            i--;
        return (Place(_stretches[i], at), _stretches[i].Command);
    }

    /// <summary>
    /// Where the song is for a frame whose input was read at <paramref name="at"/>. What was done to it since then counts:
    /// the frame is told of it, so it is told where it put the song.
    /// </summary>
    public double Now(long at) => Place(_stretches[^1], Math.Max(at, _stretches[^1].From));

    private static double Place(Stretch stretch, long at) => stretch.Speed == 0 ? stretch.Seconds
        : Move(stretch.Seconds, (Math.Max(at, stretch.From) - stretch.KnownAt) / (double)Stopwatch.Frequency, stretch.Speed);

    /// <summary>
    /// <paramref name="seconds"/> into the song, <paramref name="real"/> of our seconds later (or earlier): at
    /// <paramref name="speed"/>, but one for one before the song's start.
    /// </summary>
    public static double Move(double seconds, double real, double speed)
    {
        if (speed == 0)
            return seconds;
        double sinceStart = (seconds > 0 ? seconds / speed : seconds) + real;
        return sinceStart > 0 ? sinceStart * speed : sinceStart;
    }
}
