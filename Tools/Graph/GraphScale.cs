using System.Globalization;

namespace Xanadu.Graph;

/// <summary>An axis range rounded out to nice tick steps (1, 2 or 5 times a power of ten), and how its numbers print.</summary>
internal readonly record struct GraphScale(double Min, double Max, double Step)
{
    private const int TargetTicks = 6;

    public int Ticks => (int)Math.Round((Max - Min) / Step) + 1;

    public double Tick(int index) => Min + index * Step;

    /// <summary>Where <paramref name="value"/> falls, 0 at <see cref="Min"/> and 1 at <see cref="Max"/>.</summary>
    public float Share(double value) => (float)((value - Min) / (Max - Min));

    /// <summary>A scale covering <paramref name="low"/>..<paramref name="high"/>, with ends pinned where given.</summary>
    public static GraphScale Covering(double low, double high, double? pinMin = null, double? pinMax = null)
    {
        low = pinMin ?? low;
        high = pinMax ?? high;
        if (high <= low)
            high = low + (low == 0 ? 1 : Math.Abs(low) * 0.1);

        double step = NiceStep((high - low) / (TargetTicks - 1));
        double min = pinMin ?? Math.Floor(low / step) * step;
        double max = pinMax ?? Math.Ceiling(high / step) * step;
        if (pinMin is not null || pinMax is not null)
            step = NiceStep((max - min) / (TargetTicks - 1));
        // A pinned end that isn't on a step still gets a tick: the range is cut to whole steps from Min.
        int steps = Math.Max(1, (int)Math.Round((max - min) / step));
        return new GraphScale(min, min + steps * step, step);
    }

    private static double NiceStep(double rough)
    {
        double power = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        double fraction = rough / power;
        double nice = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10;
        return nice * power;
    }

    /// <summary>A tick's number: as many decimals as the step needs, thousands as k and millions as M.</summary>
    public string Format(double value) => Number(value, Step);

    /// <summary>A data value printed next to its mark, to one more decimal than the axis.</summary>
    public string FormatValue(double value) => Number(value, Step / 10);

    private static string Number(double value, double step)
    {
        if (value == 0)
            return "0";
        double size = Math.Max(Math.Abs(value), step);
        (double scaled, double scaledStep, string suffix) = size >= 1e6 ? (value / 1e6, step / 1e6, "M")
            : size >= 1e4 ? (value / 1e3, step / 1e3, "k")
            : (value, step, "");
        int decimals = Math.Clamp((int)Math.Ceiling(-Math.Log10(scaledStep) - 1e-9), 0, 4);
        return scaled.ToString("F" + decimals, CultureInfo.InvariantCulture) + suffix;
    }
}
