using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace Xanadu.Serialisation.Osu;

/// <summary>
/// Reads a difficulty (<see cref="OsuMap"/>) from its <c>.osu</c> file. What is worked out here, once: slider paths as straight pieces, slider
/// times from the timing points, combos, osu!'s stacking, the beats of kiai time, and what each hit sounds like.
/// </summary>
public static class OsuMapReader
{
    /// <summary>How far a slider's pieces may be from its path, in playfield units: a tenth of a pixel at 1080p.</summary>
    private const double Close = 0.1 / 2.25;
    /// <summary>The most pieces a slider is cut into.</summary>
    public const int MostPieces = 1023;
    /// <summary>osu! shows nothing in a shorter break, in ms.</summary>
    private const double ShortestBreak = 650;
    /// <summary>Slides and ticks past these are a mapper's joke, and would take for ever.</summary>
    private const int MostSlides = 255, MostTicks = 1000;
    private static readonly Vector4[] UsualColours = [Colour(255, 192, 0), Colour(0, 202, 0), Colour(18, 124, 255), Colour(242, 24, 57)];

    private sealed class Placed
    {
        public required OsuKind Kind { get; init; }
        public required OsuPoint Head { get; init; }
        public required OsuPoint Tail { get; init; }
        public required double Start { get; init; }
        public required double End { get; init; }
        public int Slides { get; init; } = 1;
        public List<OsuPoint> Line { get; init; } = [];
        public uint Combo { get; set; }
        public uint Number { get; set; }
        public int Stack { get; set; }
    }

    /// <summary>What a list shows of the difficulty; null when it isn't one for osu! itself, or has nothing in it.</summary>
    public static OsuListed? List(string key, OsuFile file)
    {
        IReadOnlyList<string> objects = file.Lines("HitObjects");
        if (file.Number("General", "Mode", 0) != 0 || objects.Count == 0)
            return null;
        return new OsuListed(key, file.Text("Metadata", "Title"), file.Text("Metadata", "Artist"), file.Text("Metadata", "Version"),
            file.Text("Metadata", "Creator"), objects.Count, (float)(OsuFile.Field(objects[^1].Split(','), 2, 0) / 1000));
    }

    /// <summary>The difficulty. <paramref name="own"/> and <paramref name="skin"/> are the names of the map's sounds and the skin's (<see cref="OsuSamples"/>).</summary>
    public static OsuMap Read(OsuFile file, IReadOnlySet<string> own, IReadOnlySet<string> skin)
    {
        var timings = new OsuTimings(file);
        var samples = new OsuSamples(timings, own, skin);
        double size = file.Number("Difficulty", "CircleSize", 5), rate = file.Number("Difficulty", "ApproachRate", file.Number("Difficulty", "OverallDifficulty", 5));
        List<Placed> objects = Place(file, timings, samples);
        double preempt = rate < 5 ? 1200 + 120 * (5 - rate) : 1200 - 150 * (rate - 5), scale = (1 - 0.7 * (size - 5) / 5) / 2;
        Stack(objects, Math.Floor(preempt) * file.Number("General", "StackLeniency", 0.7));

        var rows = new OsuObject[objects.Count];
        List<Vector2> curves = [];
        for (int i = 0; i < rows.Length; i++)
        {
            Placed o = objects[i];
            var by = new OsuPoint(-6.4 * scale * o.Stack, -6.4 * scale * o.Stack);
            uint first = (uint)curves.Count;
            if (o.Kind == OsuKind.Slider)
                curves.AddRange(OsuPath.Simple(o.Line, Close, MostPieces).Select(p => Single(p + by)));
            rows[i] = new OsuObject(Single(o.Head + by), (float)(o.Start / 1000), (float)(Math.Max(o.End, o.Start) / 1000), o.Kind, o.Combo, o.Number,
                (uint)o.Slides, first, o.Kind == OsuKind.Slider ? (uint)curves.Count - first - 1 : 0);
        }

        Vector4[] colours = [.. Enumerable.Range(1, 8).Select(n => Colour(file.Text("Colours", $"Combo{n}"))).OfType<Vector4>()];
        return new OsuMap(file.Text("General", "AudioFilename"), (float)(64 * scale), (float)size, (float)rate, file.Number("General", "LetterboxInBreaks", 0) != 0,
            Colour(file.Text("Colours", "SliderBorder")) ?? Vector4.One, colours.Length > 0 ? colours : UsualColours,
            rows, [.. curves], samples.Hits, samples.Combo, [.. Kiai(timings, objects.Count > 0 ? objects.Max(o => o.End) : 0)], [.. Breaks(file)], samples.Sounds);
    }

    private static List<Placed> Place(OsuFile file, OsuTimings timings, OsuSamples samples)
    {
        double speed = 100 * file.Number("Difficulty", "SliderMultiplier", 1.4), ticks = Math.Max(file.Number("Difficulty", "SliderTickRate", 1), 0.1);
        List<Placed> objects = [];
        uint combo = 0, number = 0;
        bool anew = true;
        foreach (string line in file.Lines("HitObjects"))
        {
            string[] parts = line.Split(',');
            if (parts.Length < 5)
                continue;
            int bits = OsuFile.Whole(parts, 3, 1), sounds = OsuFile.Whole(parts, 4, 0);
            var head = new OsuPoint(OsuFile.Field(parts, 0, 0), OsuFile.Field(parts, 1, 0));
            double start = OsuFile.Field(parts, 2, 0);
            if ((bits & 8) != 0)
            {
                double end = Math.Max(OsuFile.Field(parts, 5, start), start);
                samples.Add(end, sounds, Sampling(parts, 6));
                objects.Add(new Placed { Kind = OsuKind.Spinner, Head = head, Tail = head, Start = start, End = end, Combo = combo });
                anew = true;
                continue;
            }

            Placed? o = (bits & 2) != 0 ? Slider(parts, head, start, sounds, timings, samples, speed, ticks) : null;
            if (o is null)
            {
                samples.Add(start, sounds, Sampling((bits & 2) != 0 ? [] : parts, 5));
                o = new Placed { Kind = OsuKind.Circle, Head = head, Tail = head, Start = start, End = start };
            }

            if ((bits & 4) != 0 || anew)
                (number, combo, anew) = (0, combo + 1 + (uint)(bits >> 4 & 7), false);
            (o.Number, o.Combo) = (++number, combo);
            objects.Add(o);
        }

        return [.. objects.OrderBy(o => o.Start)];
    }

    /// <summary>A slider with its sounds; null when it has no length, and so is a circle.</summary>
    private static Placed? Slider(string[] parts, OsuPoint head, double start, int sounds, OsuTimings timings, OsuSamples samples, double speed, double ticks)
    {
        string[] shape = parts.Length > 5 ? parts[5].Split('|') : [];
        List<OsuPoint> points = [head];
        foreach (string point in shape.Skip(1))
        {
            string[] at = point.Split(':');
            points.Add(new OsuPoint(OsuFile.Field(at, 0, head.X), OsuFile.Field(at, 1, head.Y)));
        }

        if (points.Count < 2 || shape[0].Length == 0)
            return null;
        List<OsuPoint> line = OsuPath.Trace(shape[0][0], points, OsuFile.Field(parts, 7, 0));
        double length = line.Zip(line.Skip(1), (a, b) => a.To(b)).Sum();
        if (line.Count < 2 || length < 1e-3)
            return null;

        int slides = Math.Clamp(OsuFile.Whole(parts, 6, 1), 1, MostSlides);
        (double beat, double faster) = timings.Pace(start);
        double once = length / (speed * faster) * beat, step = beat / ticks;
        string[] edges = parts.Length > 8 ? parts[8].Split('|') : [], sets = parts.Length > 9 ? parts[9].Split('|') : [];
        OsuSampling sampling = Sampling(parts, 10);
        for (int n = 0; n <= slides; n++)
            samples.Add(start + once * n, OsuFile.Whole(edges, n, sounds), n < sets.Length ? sampling.At(sets[n]) : sampling);
        for (int n = 0; n < slides; n++)
            for (int k = 1; k <= Math.Min((once - 10) / step, MostTicks); k++)
                samples.Tick(start + once * n + (n % 2 == 0 ? k * step : once - k * step), sampling);
        return new Placed
        {
            Kind = OsuKind.Slider, Head = head, Tail = slides % 2 == 1 ? line[^1] : head, Start = start, End = start + once * slides, Slides = slides, Line = line,
        };
    }

    private static OsuSampling Sampling(string[] parts, int at) => at < parts.Length ? OsuSampling.Read(parts[at]) : default(OsuSampling) with { File = "" };

    /// <summary>osu!'s stacking since version 6: objects in one place within <paramref name="reach"/> ms step up and to the left.</summary>
    private static void Stack(List<Placed> objects, double reach)
    {
        for (int i = objects.Count - 1; i > 0; i--)
        {
            Placed last = objects[i];
            if (last.Stack != 0 || last.Kind == OsuKind.Spinner)
                continue;
            bool slider = last.Kind == OsuKind.Slider;
            for (int n = i - 1; n >= 0; n--)
            {
                Placed o = objects[n];
                if (o.Kind == OsuKind.Spinner)
                    continue;
                if (last.Start - o.End > reach)
                    break;
                if (!slider && o.Kind == OsuKind.Slider && o.Tail.To(last.Head) < 3)
                {
                    int offset = last.Stack - o.Stack + 1;
                    foreach (Placed later in objects.Skip(n + 1).Take(i - n).Where(later => o.Tail.To(later.Head) < 3))
                        later.Stack -= offset;
                    break;
                }

                if ((slider ? o.Tail : o.Head).To(last.Head) >= 3)
                    continue;
                o.Stack = last.Stack + 1;
                last = o;
            }
        }
    }

    /// <summary>Kiai time, a part for each run of the same beat.</summary>
    private static List<OsuKiai> Kiai(OsuTimings timings, double end)
    {
        List<OsuKiai> parts = [];
        double first = 0;
        for (int n = 0; n < timings.Points.Count; n++)
        {
            OsuTiming point = timings.Points[n];
            double until = n + 1 < timings.Points.Count ? timings.Points[n + 1].At : Math.Max(end, point.At) + 2000;
            if (point.SetsBeat)
                first = point.At;
            if (!point.Kiai || until <= point.At)
                continue;
            var part = new OsuKiai((float)(point.At / 1000), (float)(until / 1000), (float)(first / 1000), (float)(point.Beat / 1000));
            if (parts.Count > 0 && parts[^1] with { Start = 0, End = 0 } == part with { Start = 0, End = 0 } && parts[^1].End == part.Start)
                parts[^1] = parts[^1] with { End = part.End };
            else
                parts.Add(part);
        }

        return parts;
    }

    private static IEnumerable<OsuBreak> Breaks(OsuFile file) => file.Lines("Events")
        .Select(line => line.Split(','))
        .Where(parts => parts[0] is "2" or "Break")
        .Select(parts => (From: OsuFile.Field(parts, 1, 0), To: OsuFile.Field(parts, 2, 0)))
        .Where(gap => gap.To - gap.From >= ShortestBreak)
        .OrderBy(gap => gap.From)
        .Select(gap => new OsuBreak((float)(gap.From / 1000), (float)(gap.To / 1000)));

    private static Vector2 Single(OsuPoint p) => new((float)p.X, (float)p.Y);

    private static Vector4 Colour(int red, int green, int blue) => new(red / 255f, green / 255f, blue / 255f, 1);

    private static Vector4? Colour(string text)
    {
        string[] parts = text.Split(',');
        return parts.Length >= 3 && parts.Take(3).All(part => byte.TryParse(part, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out _))
            ? Colour(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture))
            : null;
    }
}
