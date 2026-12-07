using System.Linq;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui.Tree;
using static Xanadu.Core.Theme.UiMetrics;

namespace Xanadu.Graph;

/// <summary>Vertical bars: one group per category, one bar per series, standing on the plot area's floor.</summary>
internal static class BarMarks
{
    private const float MaxBar = 72;
    private const float GroupShare = 0.7f;

    public static Row Build(GraphSpec spec, GraphScale y)
    {
        int categories = spec.X!.Length;
        float bar = MathF.Min(MaxBar, AxisPlot.Width / categories * GroupShare / spec.Series.Length);
        float gap = spec.Series.Length > 1 ? Space.Xxs : 0;
        return new Row(width: AxisPlot.Width, height: AxisPlot.Height, cross: Cross.End, free: true)
        {
            Enumerable.Range(0, categories).Select(c => new Row(grow: 1, gap: gap, main: Main.Center, cross: Cross.End)
            {
                spec.Series.Select((series, s) => Bar(spec, y, series.Values![c], s, bar)),
            }),
        };
    }

    /// <summary>A bar as tall as its value above the axis floor, its number on top when the spec shows values.</summary>
    private static Column Bar(GraphSpec spec, GraphScale y, double value, int series, float width) =>
        new(gap: Space.Xxs, cross: Cross.Center)
        {
            spec.ShowValues ? new Label(y.FormatValue(value), UiType.Caption, ink: Ink.Dim) : null,
            new Box(width: width, height: MathF.Max(0, y.Share(value) * AxisPlot.Height), category: series),
        };
}
