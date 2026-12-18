using System.Linq;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using static Xanadu.Core.Theme.UiMetrics;

namespace Xanadu.Graph;

/// <summary>Horizontal bars: a row per category, its name on the left and a bar per series with its value at the end.</summary>
internal static class HBarPlot
{
    private const float NameWidth = 360;
    private const float BarRoom = 1240;
    private const float MaxBar = 36;
    private const float MinBar = 6;

    public static Column Build(GraphSpec spec)
    {
        int bars = spec.X!.Length * spec.Series.Length;
        float thickness = Math.Clamp(AxisPlot.Height / bars * 0.6f, MinBar, MaxBar);
        GraphScale scale = GraphScale.Covering(0, spec.Series.SelectMany(s => s.Values!).Max(), spec.YMin, spec.YMax);
        return new Column(gap: spec.Series.Length > 1 ? Space.Md : Space.Sm, cross: Cross.Start)
        {
            spec.YLabel is { } label ? new Label(label, UiType.Small, ink: Ink.Dim) : null,
            spec.X.Select((name, c) => new Row(gap: Space.Md, cross: Cross.Center)
            {
                new Label(name, UiType.Small, align: TextAlign.Right, fit: true, width: NameWidth),
                new Column(gap: Space.Xxs, cross: Cross.Start)
                {
                    spec.Series.Select((series, s) => new Row(gap: Space.Sm, cross: Cross.Center)
                    {
                        new Box(width: MathF.Max(1, scale.Share(series.Values![c]) * BarRoom), height: thickness, category: s),
                        new Label(scale.FormatValue(series.Values![c]), UiType.Caption, ink: Ink.Dim),
                    }),
                },
            }),
        };
    }
}
