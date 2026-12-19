using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The words INSPECT and RESOURCES say a pass or resource with (<see cref="IdeResourceRows"/>, <see cref="PlanInspectRows"/>),
/// and the row height and headings the host's own docks share.
/// </summary>
internal static class PlanRows
{
    public const float RowHeight = 24;

    public static UiNode Heading(UiNode parent, string text) => parent.Text(text, UiType.Small).DimText();

    /// <summary>A resource's kind, size and life in a few words: <c>list · 82 KB</c>, <c>image · rgba16f · box · kept</c>.</summary>
    public static string Words(GraphResource resource)
    {
        string kind = resource.Called ?? resource.Kind switch
        {
            GraphResourceKind.Buffer => "list",
            GraphResourceKind.Image => "image",
            GraphResourceKind.Depth => "depth",
            GraphResourceKind.Frame => "frame",
            _ => "screen copy",
        };
        // The frame and depth are named for what they are: their kind would say it twice.
        string?[] parts = [kind == resource.Name ? null : kind, resource.Bytes > 0 ? Bytes(resource.Bytes) : null, resource.Detail];
        return string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));
    }

    /// <summary>A pass's kind, brick and how much it runs: <c>compute · build · 3 calls · 20 736 threads</c>; <paramref name="runs"/> rounds of a loop count as runs.</summary>
    public static string Words(GraphPass pass, int runs = 1)
    {
        string calls = runs > 1 ? $" · runs {runs} times a frame" : pass.Calls > 1 ? $" · {pass.Calls} calls" : "";
        string threads = pass.Picked ? " · picked on the GPU" : pass.Indirect ? " · sized on the GPU" : pass.Threads > 0 ? $" · {pass.Threads:N0} threads" : "";
        string fills = pass.Fills ? " · fills cached images" : "";
        return $"{pass.Kind.ToString().ToLowerInvariant()} · {pass.Role.ToString().ToLowerInvariant()}{calls}{threads}{fills}";
    }

    public static string Bytes(long bytes) => bytes switch
    {
        >= 1 << 20 => $"{bytes / (double)(1 << 20):0.#} MB",
        >= 1 << 10 => $"{bytes / (double)(1 << 10):0.#} KB",
        _ => $"{bytes} B",
    };
}
