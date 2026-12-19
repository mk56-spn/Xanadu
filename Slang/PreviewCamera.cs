using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The shader IDE's preview camera: zoom and pan on what a stack draws onto the frame, re-rendered rather than
/// magnified. The IDE asks for it (<see cref="Request"/>), declaring a uniform it sets each frame to
/// <c>(offset.x, offset.y, zoom, 0)</c>, a point drawn at p showing at <c>p * zoom + offset</c>. Each wrapper of a
/// draw that lands on the frame (a plain item's, a graph's exits, mesh draws onto the frame) then sets the library's
/// <c>camera</c> from it before anything is placed (<see cref="Set"/>): <c>varyings()</c> moves the corners through
/// it, <c>input()</c> hands the shade its pixel and canvases back where they were drawn. Draws into images are left
/// alone: the camera is on what shows, so images a stack reads by pixel show magnified. Unasked, nothing changes.
/// </summary>
public static partial class PreviewCamera
{
    /// <summary>The uniform the IDE sets: the offset in target pixels, then the zoom.</summary>
    public const string Uniform = "xanaduCamera";

    /// <summary>
    /// The body with the camera's uniform declared, the identity by default. A body without a <c>deform</c> gets one that
    /// leaves its corners be, so its item has a vertex stage of its own to put the camera in (the host's standard one
    /// knows nothing of it).
    /// </summary>
    public static string Request(string source) => source + $"\n[Default(0, 0, 1, 0)] uniform float4 {Uniform};\n"
        + (SlangShaders.Deforms(source) ? "" : AddedLine + "\n");

    /// <summary>The deform <see cref="Request"/> gives a body without one; the graph leaves it off.</summary>
    private const string AddedLine = "ItemVertex deform(ItemVertex v) { return v; } // xanaduCamera: the IDE's, not the stack's";

    /// <summary>Whether the body's deform is the one <see cref="Request"/> added.</summary>
    public static bool AddedDeform(string source) => source.Contains(AddedLine, StringComparison.Ordinal);

    /// <summary>The statement that puts the camera on a wrapper's draw, first thing in its entry; "" unasked or into images.</summary>
    internal static string Set(string source, bool exits = true) => exits && Requested().IsMatch(source)
        ? $"camera = float3(effect0::{Uniform}.xy, max(effect0::{Uniform}.z, 1e-4));"
        : "";

    [GeneratedRegex(@"\buniform\s+float4\s+xanaduCamera\s*;")]
    private static partial Regex Requested();
}
