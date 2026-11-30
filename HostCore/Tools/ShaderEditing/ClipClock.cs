using System.Collections.Generic;
using System.Linq;
using Xanadu.Core.Rendering.Rhythm;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The clock the clip timeline plays the preview's shader on: round the clips' loop (<see cref="Window"/>), paused
/// and moved by the timeline, or following a preview that keeps its own time. It also notes where on it each play key
/// was last pressed and each play event last happened, for the clips that play from them; going round forgets them.
/// </summary>
internal sealed class ClipClock
{
    /// <summary>The longest common loop worked out before the window falls back to the longest loop alone.</summary>
    private const double MostWindow = 16;

    public bool Playing { get; set; } = true;

    /// <summary>Where the clock is, in seconds.</summary>
    public double Seconds { get; private set; }

    /// <summary>How long the timeline is before it plays round again, in seconds; 0 when there is nothing on it.</summary>
    public double Window { get; private set; }

    /// <summary>How much of it shows at once: one turn of the longest loop, following the playhead.</summary>
    public double View { get; private set; }

    /// <summary>Where on the timeline each play key was last pressed (<see cref="ShaderKeys"/>), for the clips that play from it.</summary>
    private readonly double?[] _pressedAt = new double?[ShaderKeys.Count];
    private readonly float[] _since = [.. new float[ShaderKeys.Count].Select(_ => ShaderKeys.Never)];

    /// <summary>The same for each play event (<see cref="ShaderPlay"/>), for the clips that play from one.</summary>
    private readonly double?[] _happenedAt = new double?[ShaderPlay.EventCount];
    private readonly float[] _eventSince = [.. new float[ShaderPlay.EventCount].Select(_ => ShaderKeys.Never)];

    /// <summary>The clock the shader reads: seconds and beats.</summary>
    public (float Seconds, float Beats) Clock => ((float)Seconds, (float)(Seconds * ClipTimeline.LabBpm / 60));

    /// <summary>How far round the timeline the clock is, 0..1; 0 when it doesn't go round.</summary>
    public double Progress => Window > 0 ? Seconds / Window : 0;

    /// <summary>The turn the ruler shows now, in seconds: where it starts and how long it is (0 long with nothing on it).</summary>
    public (double Start, double Length) Shown => (View > 0 ? Math.Floor(Seconds / View) * View : 0, View);

    /// <summary>Where the turn the clock is in started on a preview's own time; 0 on the timeline's own.</summary>
    public double Lap { get; private set; }

    /// <summary>The window worked out again from the clips as they are now.</summary>
    public void Use(List<SlangClip> clips)
    {
        (Window, View) = WindowOf(clips);
        if (Window > 0)
            Seconds = Wrap(Seconds);
    }

    /// <summary>Puts the clock at <paramref name="seconds"/>, round the window.</summary>
    public void Seek(double seconds) => Seconds = Wrap(seconds);

    /// <summary>Moves the clock on while playing; a preview that keeps its own time hands it in instead.</summary>
    public void Advance(float delta, float? ownTime = null)
    {
        double before = Seconds;
        if (ownTime is { } own)
        {
            Seconds = Window > 0 ? Wrap(own) : own;
            Lap = own - Seconds;
        }
        else if (Playing)
            Seconds = Window > 0 ? Wrap(Seconds + delta) : Seconds + delta;

        // Going round starts a fresh turn: last turn's presses are not this one's.
        bool wrapped = Seconds < before && (Playing || ownTime is not null);
        for (int key = 0; key < ShaderKeys.Count; key++)
        {
            float since = ShaderKeys.Since(key);
            if (since < _since[key])
                _pressedAt[key] = Seconds - since;
            else if (wrapped)
                _pressedAt[key] = null;
            _since[key] = since;
        }

        for (int happened = 0; happened < ShaderPlay.EventCount; happened++)
        {
            float since = ShaderPlay.Since((ShaderEvent)happened);
            if (since < _eventSince[happened])
                _happenedAt[happened] = Seconds - since;
            else if (wrapped)
                _happenedAt[happened] = null;
            _eventSince[happened] = since;
        }
    }

    /// <summary>Where on the timeline a key clip's key was last pressed; for "any", the latest of its keys.</summary>
    public double? PressedAt(int key)
    {
        if (key >= SlangClips.FirstEvent)
        {
            double? last = null;
            foreach (int part in SlangClips.EventParts(key - SlangClips.FirstEvent))
            {
                if (part < ShaderPlay.EventCount && _happenedAt[part] is { } at && (last is null || at > last))
                    last = at;
            }

            return last;
        }

        if (key < ShaderKeys.Count)
            return _pressedAt[key];
        (int from, int to) = key == 7 ? (0, ShaderKeys.FirstAction) : (ShaderKeys.FirstAction, ShaderKeys.Count);
        double? latest = null;
        for (int k = from; k < to; k++)
        {
            if (_pressedAt[k] is { } at && (latest is null || at > latest))
                latest = at;
        }

        return latest;
    }

    private double Wrap(double seconds) => Window > 0 ? seconds - Window * Math.Floor(seconds / Window) : seconds;

    /// <summary>
    /// How long to play before going round: the loops' common length when it is
    /// short enough (else the longest loop), and long enough for every clip on a
    /// clock that doesn't loop to finish with a little after. And how much shows
    /// at once: the longest loop, or that finish when it is longer.
    /// </summary>
    private static (double Wrap, double View) WindowOf(List<SlangClip> clips)
    {
        long common = 0;
        double longest = 0, once = 0;
        foreach (SlangClip clip in clips)
        {
            // A clip on a key's press plays whenever the key goes down, not on the song's time.
            if (clip.OnKey)
                continue;
            if (clip.Loop > 0 && double.IsFinite(clip.Loop))
            {
                double period = clip.Loop * ClipBands.Unit(clip);
                longest = Math.Max(longest, period);
                long ms = Math.Max(1, (long)Math.Round(period * 1000));
                common = common == 0 ? ms : Lcm(common, ms);
            }
            else
                once = Math.Max(once, (clip.End + clip.StaggerStep * ClipBands.StaggerCopies) * ClipBands.Unit(clip) + 0.5);
        }

        double loops = common == 0 ? 0 : common / 1000.0 <= MostWindow ? common / 1000.0 : longest;
        return (Math.Max(loops, once), Math.Max(longest, once));
    }

    private static long Lcm(long a, long b)
    {
        long x = a, y = b;
        while (y != 0)
            (x, y) = (y, x % y);
        long lcm = a / x * b;
        return lcm > MostWindow * 1000 * 4 ? long.MaxValue / 4 : lcm;
    }
}
