using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang;

/// <summary>
/// The XSlang the split fixes (<see cref="SlangMeshSplitCodegen"/>, <see cref="SlangPaintSplitCodegen"/>) end with: a draw
/// system per mesh, each placing the item's quad through its bend function and merging its look into the frame or an
/// image, in the order written.
/// </summary>
internal static class SplitDraws
{
    /// <summary>
    /// One draw: system <paramref name="Name"/> places each corner with <paramref name="Bend"/> (<c>ItemVertex f(ItemVertex v)</c>)
    /// and merges <paramref name="Look"/> (<c>float4 f(ItemInput i)</c>) into <paramref name="Into"/>, with
    /// <paramref name="Blend"/> when given, <paramref name="Copies"/> times (each sees its number as <c>copy</c>).
    /// </summary>
    public sealed record Draw(string Name, string Bend, string Look, string Into, string? Blend = null, int Copies = 1, string? Reads = null);

    /// <summary>The draws as systems, each after the one before it.</summary>
    public static void Emit(StringBuilder sb, IReadOnlyList<Draw> draws)
    {
        string? before = null;
        foreach (Draw draw in draws)
        {
            string after = before is null ? "" : $" after {before}";
            string domain = draw.Copies > 1 ? $"each _copy < {draw.Copies}" : "once";
            string reads = draw.Reads is null ? "" : $" reads {draw.Reads}";
            string writes = draw.Into == "frame" ? "" : $" writes {draw.Into}";
            string blend = draw.Blend is null ? "" : $" with blend {draw.Blend}";
            sb.AppendLine($$"""

                system {{draw.Name}}{{after}} {{domain}}{{reads}}{{writes}}
                {
                    ItemVertex corner(uint k) { return {{draw.Bend}}(item.corner(k)); }
                    raster 4 corners of corner as strip

                    each fragment ItemInput f
                    {
                        merge {{draw.Look}}(f) into {{draw.Into}}{{blend}};
                    }
                }
                """);
            before = draw.Name;
        }
    }
}
