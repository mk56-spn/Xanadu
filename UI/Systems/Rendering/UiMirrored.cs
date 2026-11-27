using Friflo.Engine.ECS;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Position = Xanadu.Core.Position;

namespace Xanadu.Ui.Systems.Rendering;

// The components the canvas stack reads, each as its column (ResidentColumns), mirrored by UiMirror.

internal readonly struct UiPosition : IMirrored<Position, Vector2>
{
    public static string Column => ResidentColumns.Positions;
    public static Vector2 Rest => Vector2.Zero;
    public static Vector2 Of(in Position position) => position.Value;
}

internal readonly struct UiBox : IMirrored<Rectangle, Vector4>
{
    public static string Column => ResidentColumns.Boxes;
    public static Vector4 Rest => Vector4.Zero;

    public static Vector4 Of(in Rectangle rect)
    {
        Rect2 b = rect.Bounds;
        return new Vector4(b.Position.X, b.Position.Y, b.End.X, b.End.Y);
    }
}

/// <summary>
/// The box its recording was drawn against. Today the same <see cref="Rectangle"/> as <see cref="UiBox"/>; once layout
/// is the GPU's, the box it shows in comes from there and this stays the CPU's, so drawings follow the difference.
/// </summary>
internal readonly struct UiDrawnBox : IMirrored<Rectangle, Vector4>
{
    public static string Column => ResidentColumns.DrawnBoxes;
    public static Vector4 Rest => Vector4.Zero;
    public static Vector4 Of(in Rectangle rect) => UiBox.Of(rect);
}

internal readonly struct UiTurn : IMirrored<UiRotation, float>
{
    public static string Column => ResidentColumns.Turns;
    public static float Rest => 0f;
    public static float Of(in UiRotation rotation) => rotation.Radians;
}

internal readonly struct UiGroupPose : IMirrored<UiPose, ResidentPlace>
{
    public static string Column => ResidentColumns.GroupPoses;
    public static ResidentPlace Rest => ResidentPlace.Identity;
    public static ResidentPlace Of(in UiPose pose) => ResidentPlace.Of(pose.Around());
}

internal readonly struct UiTweened : IMirrored<UiTweens, ResidentTween>
{
    public static string Column => ResidentColumns.TweenPoses;
    public static ResidentTween Rest => ResidentTween.Identity;

    public static ResidentTween Of(in UiTweens tweens)
    {
        if (tweens.Target.IsNone)
            return ResidentTween.Identity;
        Core.Tweens.TweenPose pose = UiTween.Pool.Pose(tweens.Target);
        return new ResidentTween(new Vector4(pose.Offset, pose.Scale.X, pose.Scale.Y), new Vector4(pose.Rotation, Math.Clamp(pose.Opacity, 0f, 1f), 0, 0));
    }
}

/// <summary>A layer's fade, the one entity it sits on: so layers aren't left out.</summary>
internal readonly struct UiFade : IMirrored<Opacity, float>
{
    public static string Column => ResidentColumns.Opacities;
    public static float Rest => 1f;
    public static float Of(in Opacity opacity) => Math.Clamp(opacity.Value, 0f, 1f);
    public static ComponentTypes Without => default;
}

internal readonly struct UiClip : IMirrored<UiContainer, uint>
{
    public static string Column => ResidentColumns.Clips;
    public static uint Rest => 0;
    public static uint Of(in UiContainer container) => container.Clip ? 1u : 0u;
}
