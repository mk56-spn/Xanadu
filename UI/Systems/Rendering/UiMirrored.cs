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

/// <summary>The box the UI asks for: layout's input (layout.slang), never the box it ends up with.</summary>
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
/// The box its recording was drawn against: its <see cref="Laid"/> box as last read back. The box it shows in is
/// layout's on the GPU, the same frame, so drawings follow the difference.
/// </summary>
internal readonly struct UiDrawnBox : IMirrored<Laid, Vector4>
{
    public static string Column => ResidentColumns.DrawnBoxes;
    public static Vector4 Rest => Vector4.Zero;

    public static Vector4 Of(in Laid laid) => new(laid.Box.Position.X, laid.Box.Position.Y, laid.Box.End.X, laid.Box.End.Y);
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

// ---- Layout's inputs (layout.slang): what the UI says, never where things end up ----

internal readonly struct UiContainerShape : IMirrored<UiContainer, ResidentContainer>
{
    public static string Column => ResidentColumns.Containers;
    public static ResidentContainer Rest => default;

    public static ResidentContainer Of(in UiContainer c) => new(
        ResidentContainer.IsContainer
            | (c.Direction == StackDirection.Horizontal ? ResidentContainer.Horizontal : 0)
            | (c.IsGrid ? ResidentContainer.Grid : 0)
            | (c.AutoWidth ? ResidentContainer.AutoWidth : 0)
            | (c.AutoHeight ? ResidentContainer.AutoHeight : 0)
            | (c.AnchorTop ? ResidentContainer.KeepsTop : 0)
            | (c.AnchorLeft ? ResidentContainer.KeepsLeft : 0),
        c.Main switch { StackMainAlignment.Start => ResidentContainer.AlignStart, StackMainAlignment.End => ResidentContainer.AlignEnd, _ => ResidentContainer.AlignCenter },
        c.Cross switch
        {
            StackCrossAlignment.Start => ResidentContainer.AlignStart,
            StackCrossAlignment.End => ResidentContainer.AlignEnd,
            StackCrossAlignment.Stretch => ResidentContainer.AlignStretch,
            _ => ResidentContainer.AlignCenter,
        },
        (uint)Math.Max(c.Columns, 0), c.Padding, c.Spacing, c.RowSpacing, c.Skew);
}

internal readonly struct UiFlexShape : IMirrored<UiFlex, ResidentFlex>
{
    public static string Column => ResidentColumns.Flexes;
    public static ResidentFlex Rest => default;

    public static ResidentFlex Of(in UiFlex f) =>
        new(f.Natural, f.Min, f.Max, f.Grow, ResidentFlex.IsFlex | (f.Stretch ? ResidentFlex.Stretches : 0));
}

internal readonly struct UiAnchorShape : IMirrored<UiAnchor, ResidentAnchor>
{
    public static string Column => ResidentColumns.Anchors;
    public static ResidentAnchor Rest => default;
    public static ResidentAnchor Of(in UiAnchor a) => new(a.Anchor, a.Pivot, a.Inset, ResidentAnchor.IsAnchored, 0);
}

internal readonly struct UiDropdownList : IMirrored<Dropdown, Vector2>
{
    public static string Column => ResidentColumns.DropdownLists;
    public static Vector2 Rest => Vector2.Zero;
    public static Vector2 Of(in Dropdown d) => d.Open ? d.ListSize : Vector2.Zero;
}

/// <summary>A viewport: 1, then how far down its content is scrolled.</summary>
internal readonly struct UiScroll : IMirrored<ScrollOffset, Vector2>
{
    public static string Column => ResidentColumns.Scrolls;
    public static Vector2 Rest => Vector2.Zero;
    public static Vector2 Of(in ScrollOffset scroll) => new(1, scroll.Value);
}
