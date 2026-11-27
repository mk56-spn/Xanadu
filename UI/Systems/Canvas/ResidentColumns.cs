using System.Runtime.InteropServices;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// The columns the UI mirrors into a resident tree, a component each (Docs/render-graph.md "UI layout and hits on the
/// GPU"), named as the canvas stack's lists (Assets/Shaders/Engine/canvas/lists.slang). The CPU owns them: they go up.
/// </summary>
public static class ResidentColumns
{
    /// <summary><see cref="Xanadu.Core.Position"/>: where it sits in its parent.</summary>
    public const string Positions = "positions";

    /// <summary><c>Rectangle</c>, as min x, y and max x, y: its box in its own space, what clips cut to and the pointer lands on.</summary>
    public const string Boxes = "boxes";

    /// <summary><c>Rectangle</c> as its recording was drawn against: its drawings follow the difference from <see cref="Boxes"/>.</summary>
    public const string DrawnBoxes = "drawnBoxes";

    /// <summary><c>UiRotation</c>: its own turn, about its origin.</summary>
    public const string Turns = "turns";

    /// <summary><c>UiPose</c>: a group's pose, between its slide and its turn.</summary>
    public const string GroupPoses = "groupPoses";

    /// <summary><c>UiTweens</c>, played out: its tweens' pose about its box's centre, and their fade.</summary>
    public const string TweenPoses = "tweenPoses";

    /// <summary><c>Opacity</c>: a fade on it and everything under it.</summary>
    public const string Opacities = "opacities";

    /// <summary><c>UiContainer.Clip</c>: 1 when it cuts its children to its box.</summary>
    public const string Clips = "clips";

    /// <summary>The <c>TakesInput</c> tag, unless greyed out: 1 when the pointer can land on it.</summary>
    public const string TakesInput = "takesInput";
}

/// <summary>A place as the canvas stack's <c>Place</c>: x axis and y axis, then its origin (<see cref="Transform2D"/>).</summary>
[StructLayout(LayoutKind.Sequential)]
public record struct ResidentPlace(Vector4 Basis, Vector4 Origin)
{
    public static readonly ResidentPlace Identity = Of(Transform2D.Identity);

    public static ResidentPlace Of(in Transform2D t) =>
        new(new Vector4(t.X.X, t.X.Y, t.Y.X, t.Y.Y), new Vector4(t.Origin.X, t.Origin.Y, 0, 0));

    public readonly Transform2D Transform =>
        new(new Vector2(Basis.X, Basis.Y), new Vector2(Basis.Z, Basis.W), new Vector2(Origin.X, Origin.Y));
}

/// <summary>Tweens played out, as the canvas stack's <c>TweenPose</c>: offset and scale, then turn and fade.</summary>
[StructLayout(LayoutKind.Sequential)]
public record struct ResidentTween(Vector4 OffsetScale, Vector4 TurnFade)
{
    public static readonly ResidentTween Identity = new(new Vector4(0, 0, 1, 1), new Vector4(0, 1, 0, 0));
}
