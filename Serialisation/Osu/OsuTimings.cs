using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Serialisation.Osu;

/// <summary>A timing point: from <paramref name="At"/> (ms) on, the beat's length (ms) or the sliders' speed, and how hits sound.</summary>
internal readonly record struct OsuTiming(double At, double Beat, double Speed, bool SetsBeat, int Set, int Index, double Volume, bool Kiai);

/// <summary>A map's timing points in order of time. Each holds the beat and slider speed in force from it on.</summary>
internal sealed class OsuTimings
{
    /// <summary>A hit takes the samples of a point up to this many ms after it, as in osu!.</summary>
    private const double SampleReach = 5;

    private readonly OsuTiming[] _points;

    public OsuTimings(OsuFile file)
    {
        int usual = SetOf(file.Text("General", "SampleSet"));
        var read = new List<(double At, double Value, string[] Parts)>();
        foreach (string line in file.Lines("TimingPoints"))
        {
            string[] parts = line.Split(',');
            double at = OsuFile.Field(parts, 0, double.NaN), value = OsuFile.Field(parts, 1, -100);
            if (!double.IsNaN(at) && value != 0)
                read.Add((at, value, parts));
        }

        double beat = read.OrderBy(point => point.At).Select(point => point.Value).FirstOrDefault(value => value > 0, 500);
        beat = Math.Clamp(beat, 6, 60000);
        First = beat;
        double speed = 1;
        var points = new List<OsuTiming>();
        foreach ((double at, double value, string[] parts) in read.OrderBy(point => point.At))
        {
            if (value > 0)
                (beat, speed) = (Math.Clamp(value, 6, 60000), 1);
            else
                speed = Math.Clamp(-100 / value, 0.1, 10);
            int set = OsuFile.Whole(parts, 3, 0);
            points.Add(new OsuTiming(at, beat, speed, value > 0, set is >= 1 and <= 3 ? set : usual, OsuFile.Whole(parts, 4, 0),
                OsuFile.Field(parts, 5, 100) / 100, (OsuFile.Whole(parts, 7, 0) & 1) != 0));
        }

        _points = points.Count > 0 ? [.. points] : [new OsuTiming(0, beat, 1, true, usual, 0, 1, false)];
    }

    public IReadOnlyList<OsuTiming> Points => _points;

    /// <summary>The first beat's length, in force before any point.</summary>
    public double First { get; }

    /// <summary>The beat's length and the slider speed at <paramref name="time"/>.</summary>
    public (double Beat, double Speed) Pace(double time)
    {
        int at = LastBy(time + 0.5);
        return at < 0 ? (First, 1) : (_points[at].Beat, _points[at].Speed);
    }

    /// <summary>The point whose samples and loudness a hit at <paramref name="time"/> takes.</summary>
    public OsuTiming Sound(double time) => _points[Math.Max(LastBy(time + SampleReach), 0)];

    /// <summary>The sample set a name or number means: 1 normal, 2 soft, 3 drum.</summary>
    private static int SetOf(string name) => name.ToLowerInvariant() switch { "soft" => 2, "drum" => 3, _ => 1 };

    private int LastBy(double time)
    {
        int low = 0, high = _points.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_points[middle].At > time)
                high = middle;
            else
                low = middle + 1;
        }

        return low - 1;
    }
}
