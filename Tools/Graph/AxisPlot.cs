using System.Collections.Generic;
using System.Linq;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using static Xanadu.Core.Theme.UiMetrics;

namespace Xanadu.Graph;

/// <summary>
/// Bars, lines and scatter on a y axis: tick labels down the left, grid lines across a fixed plot area, and
/// the x labels under it. Containers place the axes; the marks map data into the plot area's own space.
/// </summary>
internal static class AxisPlot
{
    // The chart's own design: the plot area, a tick label's box, and the room the y labels get.
    public const float Width = 1520;
    public const float Height = 640;
    private const float TickHeight = Control.Xs;
    private const float YLabelWidth = 120;
    private const float XTickWidth = 120;

    public static Column Build(GraphSpec spec)
    {
        GraphScale y = YScale(spec);
        GraphScale? x = spec.NumericX ? XScale(spec) : null;
        return new Column(gap: Space.Sm, cross: Cross.Start)
        {
            spec.YLabel is { } yLabel ? new Label(yLabel, UiType.Small, ink: Ink.Dim) : null,
            new Row(gap: Space.Md, cross: Cross.Start)
            {
                YTicks(y),
                new Column(cross: Cross.Center)
                {
                    new Box(height: TickHeight / 2),
                    Area(spec, y, x),
                    new Box(height: TickHeight / 2),
                    x is { } numeric ? NumericTicks(numeric) : CategoryTicks(spec.X!),
                    spec.XLabel is { } xLabel ? new Label(xLabel, UiType.Small, ink: Ink.Dim) : null,
                },
            },
        };
    }

    /// <summary>The y tick labels, top to bottom; each sits centred on its grid line.</summary>
    private static Column YTicks(GraphScale y) => new(width: YLabelWidth, height: Height + TickHeight, cross: Cross.End)
    {
        Enumerable.Range(0, y.Ticks).Reverse().SelectMany<int, UiSpec?>(i =>
        [
            new Label(y.Format(y.Tick(i)), UiType.Small, ink: Ink.Dim, align: TextAlign.Right, height: TickHeight),
            i > 0 ? new Spacer() : null,
        ]),
    };

    /// <summary>The plot area: grid lines in the flow, the marks over them out of it.</summary>
    private static Column Area(GraphSpec spec, GraphScale y, GraphScale? x) =>
        new(width: Width, height: Height, cross: Cross.Stretch)
        {
            Enumerable.Range(0, y.Ticks).SelectMany<int, UiSpec?>(i =>
            [
                new Custom(p => p.Rect(p.Roles.GridLine), height: Border.Thin),
                i < y.Ticks - 1 ? new Spacer() : null,
            ]),
            spec.Kind == GraphKind.Bar
                ? new UiSpec[] { spec.Stacked ? StackedBarMarks.Build(spec, y) : BarMarks.Build(spec, y) }
                : LineMarks.Build(spec, y, x),
        };

    /// <summary>One label per category, each centred in an equal share of the width.</summary>
    private static Row CategoryTicks(string[] names) => new(width: Width, height: TickHeight)
    {
        names.Select(name => new Label(name, UiType.Small, align: TextAlign.Center, fit: true, grow: 1)),
    };

    /// <summary>Numeric x ticks: one tick-box wider than the plot so the end labels centre on its edges.</summary>
    private static Row NumericTicks(GraphScale x) => new(width: Width + XTickWidth, height: TickHeight)
    {
        Enumerable.Range(0, x.Ticks).SelectMany<int, UiSpec?>(i =>
        [
            new Label(x.Format(x.Tick(i)), UiType.Small, ink: Ink.Dim, align: TextAlign.Center, width: XTickWidth),
            i < x.Ticks - 1 ? new Spacer() : null,
        ]),
    };

    private static GraphScale YScale(GraphSpec spec)
    {
        IEnumerable<double> values = spec.NumericX
            ? spec.Series.SelectMany(s => s.Points!.Select(p => p[1]))
            : spec.Stacked ? Enumerable.Range(0, spec.X!.Length).Select(spec.Total)
            : spec.Series.SelectMany(s => s.Values!);
        double low = values.Min(), high = values.Max();
        // Bars stand on zero; lines and points keep their own range unless it nearly reaches zero anyway.
        bool fromZero = spec.Kind == GraphKind.Bar || (low >= 0 && low < (high - low) * 0.5);
        return GraphScale.Covering(fromZero ? Math.Min(0, low) : low, high, spec.YMin, spec.YMax);
    }

    private static GraphScale XScale(GraphSpec spec)
    {
        double[] xs = spec.Series.SelectMany(s => s.Points!.Select(p => p[0])).ToArray();
        return GraphScale.Covering(xs.Min(), xs.Max());
    }
}
