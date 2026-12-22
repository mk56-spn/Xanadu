using System.Collections.Generic;
using System.Linq;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui.Tree;
using static Xanadu.Core.Theme.UiMetrics;

namespace Xanadu.Graph;

/// <summary>Vertical bars made of parts: one bar per category, the series stacked in it from the floor up.</summary>
internal static class StackedBarMarks
{
    private const float MaxBar = 144;
    private const float BarShare = 0.4f;
    private const float ValueWidth = 64;
    private const float ValueHeight = Control.Xs;

    public static Row Build(GraphSpec spec, GraphScale y)
    {
        int categories = spec.X!.Length;
        float width = MathF.Min(MaxBar, AxisPlot.Width / categories * BarShare);
        return new Row(width: AxisPlot.Width, height: AxisPlot.Height, cross: Cross.End, free: true)
        {
            Enumerable.Range(0, categories).Select(c => new Row(grow: 1, gap: Space.Sm, main: Main.Center, cross: Cross.End)
            {
                // As wide as the values on the other side, so the bar stays centred over its name.
                spec.ShowValues ? new Box(width: ValueWidth) : null,
                Bar(spec, y, c, width),
                spec.ShowValues ? PartValues(spec, y, c) : null,
            }),
        };
    }

    /// <summary>The parts, last series on top, under their total.</summary>
    private static Column Bar(GraphSpec spec, GraphScale y, int category, float width) => new(cross: Cross.Center)
    {
        spec.ShowValues ? new Label(y.FormatValue(spec.Total(category)), UiType.Small, height: ValueHeight) : null,
        Enumerable.Range(0, spec.Series.Length).Reverse()
            .Select(s => new Box(width: width, height: PartHeight(y, spec.Series[s].Values![category]), category: s)),
    };

    /// <summary>Each part's number level with its middle, moved up where thin parts would print over each other.</summary>
    private static Column PartValues(GraphSpec spec, GraphScale y, int category)
    {
        var rows = new List<UiSpec>();
        float floor = 0, used = 0;
        foreach (GraphSeries series in spec.Series)
        {
            double value = series.Values![category];
            float height = PartHeight(y, value);
            if (value > 0)
            {
                float at = MathF.Max(used, floor + (height - ValueHeight) / 2);
                rows.Add(new Box(height: at - used));
                rows.Add(new Label(y.FormatValue(value), UiType.Caption, ink: Ink.Dim, width: ValueWidth, height: ValueHeight));
                used = at + ValueHeight;
            }

            floor += height;
        }

        rows.Reverse();
        return new Column(width: ValueWidth, cross: Cross.Start) { rows };
    }

    private static float PartHeight(GraphScale y, double value) => (float)(value / (y.Max - y.Min)) * AxisPlot.Height;
}
