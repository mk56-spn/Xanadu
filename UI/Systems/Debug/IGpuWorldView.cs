using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Debug;

/// <summary>
/// F3's GPU tab (Docs/xslang/spine.md §8.7): the host's GPU world, its entities grouped by archetype, drawn on the GPU
/// into a texture. Nothing about the world comes back to the CPU: F3 shows the texture and hands over the pointer.
/// </summary>
public interface IGpuWorldView
{
    /// <summary>The canvas texture it draws into.</summary>
    Handle Texture { get; }

    /// <summary>The texture's size in pixels; the pointer is given in them.</summary>
    Vector2 Size { get; }

    /// <summary>Whether it draws: only while its tab is up.</summary>
    bool Showing { get; set; }

    /// <summary>The pointer over the texture, in its pixels; <paramref name="pressed"/> on the frame a press goes down.</summary>
    void Point(Vector2 at, bool pressed);

    /// <summary>Scrolls the table by whole rows.</summary>
    void Scroll(int rows);
}
