using System.Collections.Generic;
using System.Linq;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Renders non-static stack dependency groups (<see cref="StackGraph.Groups"/>) as enclosing frames on the render-graph
/// board (<see cref="Board.IsFrame"/>), so a dependency's passes and resources are visually grouped and labelled with
/// their alias, source stack path, and <c>singleton</c>/<c>stack</c> lifetime.
/// </summary>
internal static class StackGraphGroups
{
    private const float PadX = 28, PadTop = 44, PadBottom = 24, NestPad = 16;

    /// <summary>Theme category for dependency frames (distinct from compute, draw, pixels, image, buffer and target).</summary>
    private const int SingletonCategory = 6, StackCategory = 1;

    /// <summary>Adds one enclosing frame per dependency group that has at least one visible box on <paramref name="board"/>.</summary>
    public static void AddFrames(Board board, StackGraph graph, int[] passes, int[] boxes, (int Resource, int Column)[] versions)
    {
        if (graph.Groups.Count == 0)
            return;

        int[] depth = new int[graph.Groups.Count];
        for (int g = 0; g < graph.Groups.Count; g++)
            for (int cur = graph.Groups[g].Parent; cur >= 0; cur = graph.Groups[cur].Parent)
                depth[g]++;

        var frameRects = new Dictionary<int, Rect2>();
        // Deepest child groups first so parent frames enclose their child frames cleanly.
        foreach (int g in Enumerable.Range(0, graph.Groups.Count).OrderByDescending(i => depth[i]))
        {
            Rect2? bounds = null;
            void Include(Rect2 rect) => bounds = bounds is { } b ? b.Merge(rect) : rect;

            for (int p = 0; p < graph.Passes.Count; p++)
                if (graph.Passes[p].Group == g && board.Find(passes[p]) is { } box)
                    Include(box.Rect);

            for (int v = 0; v < versions.Length; v++)
                if (graph.Resources[versions[v].Resource].Group == g && board.Find(boxes[v]) is { } box)
                    Include(box.Rect);

            foreach ((int child, Rect2 rect) in frameRects)
                if (graph.Groups[child].Parent == g)
                    Include(rect);

            if (bounds is not { } area)
                continue;

            float extra = graph.Groups.Any(other => other.Parent == g) ? NestPad : 0;
            var padded = new Rect2(
                area.Position.X - PadX - extra,
                area.Position.Y - PadTop - extra,
                area.Size.X + (PadX + extra) * 2,
                area.Size.Y + PadTop + PadBottom + extra * 2);
            frameRects[g] = padded;

            GraphGroup group = graph.Groups[g];
            string label = $"{group.Alias} · {group.StackPath} ({(group.Singleton ? "singleton" : "stack")})";
            board.Add(padded, label, group.Singleton ? SingletonCategory : StackCategory);
        }
    }

    /// <summary>Key fragment for <see cref="StackGraph.Groups"/> so lifetime or alias changes rebuild the board.</summary>
    public static string Key(StackGraph graph) =>
        graph.Groups.Count == 0 ? "" : "|" + string.Join(";", graph.Groups.Select(g => $"{g.Alias}:{g.StackPath}:{g.Singleton}:{g.Parent}"));
}
