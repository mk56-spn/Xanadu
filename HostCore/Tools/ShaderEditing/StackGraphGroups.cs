using System.Linq;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The world groups a graph runs systems in (<see cref="StackGraph.Groups"/>) as enclosing frames on the render-graph
/// board (<see cref="Board.IsFrame"/>), each round its systems' passes and labelled with the group's name.
/// </summary>
internal static class StackGraphGroups
{
    private const float PadX = 28, PadTop = 44, PadBottom = 24;

    /// <summary>Theme category for group frames (distinct from compute, draw, pixels, image, buffer and target).</summary>
    private const int FrameCategory = 6;

    /// <summary>Adds one enclosing frame per group that has at least one visible box on <paramref name="board"/>.</summary>
    public static void AddFrames(Board board, StackGraph graph, int[] passes)
    {
        for (int g = 0; g < graph.Groups.Count; g++)
        {
            Rect2? bounds = null;
            for (int p = 0; p < graph.Passes.Count; p++)
                if (graph.Passes[p].Group == g && board.Find(passes[p]) is { } box)
                    bounds = bounds is { } b ? b.Merge(box.Rect) : box.Rect;
            if (bounds is not { } area)
                continue;
            var padded = new Rect2(area.Position.X - PadX, area.Position.Y - PadTop, area.Size.X + PadX * 2, area.Size.Y + PadTop + PadBottom);
            board.Add(padded, graph.Groups[g].Name, FrameCategory);
        }
    }

    /// <summary>Key fragment for <see cref="StackGraph.Groups"/> so a change of groups rebuilds the board.</summary>
    public static string Key(StackGraph graph) =>
        graph.Groups.Count == 0 ? "" : "|" + string.Join(";", graph.Groups.Select(g => $"{g.Name}:{string.Join(',', g.Passes)}"));
}
