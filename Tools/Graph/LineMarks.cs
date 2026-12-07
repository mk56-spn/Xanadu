using System.Collections.Generic;
using System.Linq;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;

namespace Xanadu.Graph;

/// <summary>
/// Lines and markers, drawn as shapes in the plot area's own space. Categories sit in the middle of equal
/// shares of the width, as their labels do; numeric x maps across the whole width, as its ticks do. The plot
/// area's own space has its origin at the area's centre.
/// </summary>
internal static class LineMarks
{
    private const float Stroke = 3;
    private const float Marker = 5;
    private const int MarkedPoints = 60;

    public static IEnumerable<UiSpec> Build(GraphSpec spec, GraphScale y, GraphScale? x)
    {
        for (int s = 0; s < spec.Series.Length; s++)
        {
            Vector2[] points = Points(spec, spec.Series[s], y, x);
            int series = s;
            if (spec.Kind == GraphKind.Line && points.Length > 1)
                yield return Free(p => p.Shape(points, default, p.Roles.Category(series), Stroke, closed: false));
            if (spec.Kind == GraphKind.Scatter || points.Length <= MarkedPoints)
                foreach (Vector2 point in points)
                    yield return Free(p => p.Shape(Diamond(point), p.Roles.Category(series)));
        }
    }

    private static Custom Free(Func<UiNode, UiNode> build) => new(build) { Free = true };

    private static Vector2[] Points(GraphSpec spec, GraphSeries series, GraphScale y, GraphScale? x)
    {
        if (x is { } numeric)
            return series.Points!.Select(p => Place(numeric.Share(p[0]), y.Share(p[1]))).ToArray();

        int count = spec.X!.Length;
        return series.Values!.Select((v, i) => Place((i + 0.5f) / count, y.Share(v))).ToArray();
    }

    /// <summary>A point of the plot area, in its space: a free child's origin is its parent's centre.</summary>
    private static Vector2 Place(float across, float up) => new((across - 0.5f) * AxisPlot.Width, (0.5f - up) * AxisPlot.Height);

    private static Vector2[] Diamond(Vector2 at) =>
        [at + new Vector2(0, -Marker), at + new Vector2(Marker, 0), at + new Vector2(0, Marker), at + new Vector2(-Marker, 0)];
}
