using Friflo.Engine.ECS;

namespace Xanadu.Ui.Ecs.Ui;

/// <summary>
/// A view a node pans and zooms: what its owner draws in it, placed about the node's middle, shows at
/// <c>middle + Pan + p * Zoom</c>. The UI keeps it: the wheel over the node zooms about the pointer
/// (<c>ScrollSystem</c>, the one reader of the wheel), a middle or right drag that starts on it pans
/// (<c>PanZoomSystem</c>). The owner reads it each frame and draws through it; <see cref="Reset"/> puts it back.
/// </summary>
public struct PanZoom() : IComponent
{
    /// <summary>How far out and in it goes, and what one wheel notch zooms by.</summary>
    public const float Least = 0.05f, Most = 64f, Step = 1.15f;

    /// <summary>Where the node's middle shows, from the node's middle, in UI units.</summary>
    public Vector2 Pan;

    public float Zoom = 1;

    /// <summary>Whether it shows anything other than the view at rest.</summary>
    public readonly bool Moved => Pan != Vector2.Zero || Zoom != 1;

    /// <summary>Where a point <paramref name="local"/> from the middle shows, from the middle.</summary>
    public readonly Vector2 Shown(Vector2 local) => Pan + local * Zoom;

    /// <summary>The point from the middle that shows at <paramref name="shown"/> from the middle.</summary>
    public readonly Vector2 Seen(Vector2 shown) => (shown - Pan) / Zoom;

    /// <summary>Zooms by <paramref name="notches"/> wheel notches (up is in), keeping what is under <paramref name="at"/> (from the middle) there.</summary>
    public void ZoomAbout(Vector2 at, int notches)
    {
        Vector2 under = Seen(at);
        Zoom = Math.Clamp(Zoom * MathF.Pow(Step, notches), Least, Most);
        Pan = at - under * Zoom;
    }

    /// <summary>The view at rest.</summary>
    public void Reset() => (Pan, Zoom) = (Vector2.Zero, 1);
}
