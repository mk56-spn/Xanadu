using System.Runtime.InteropServices;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// The columns the UI mirrors into a resident tree, a component each (Docs/render-graph.md "UI layout and hits on the
/// GPU"), named as the canvas stack's lists (Assets/Shaders/Engine/canvas/lists.slang). The CPU owns them: they go up.
/// </summary>
public static class ResidentColumns
{
    /// <summary><see cref="Xanadu.Core.Position"/>: where the UI puts it in its parent, when no stack or anchor places it.</summary>
    public const string Positions = "positions";

    /// <summary><c>Rectangle</c>, as min x, y and max x, y: the box the UI asks for, in its own space, when nothing sizes it.</summary>
    public const string Boxes = "boxes";

    /// <summary><c>Laid</c>'s box, as its recording was drawn against: its drawings follow the difference from the box layout gives it.</summary>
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

    /// <summary><c>UiContainer</c>: how it lays out its children.</summary>
    public const string Containers = "containers";

    /// <summary><c>UiFlex</c>: how it sizes in its parent's stack.</summary>
    public const string Flexes = "flexes";

    /// <summary><c>UiAnchor</c>: the point of its parent's box it sticks to.</summary>
    public const string Anchors = "anchors";

    /// <summary><c>Dropdown</c>: the size of its list while open (zero shut), which its stack makes room for.</summary>
    public const string DropdownLists = "dropdownLists";

    /// <summary><c>ScrollOffset</c>: a viewport, and how far down its content is scrolled.</summary>
    public const string Scrolls = "scrolls";

    /// <summary>The <c>LayoutIgnore</c> tag: 1 when its parent's stack leaves it out.</summary>
    public const string IgnoresLayout = "ignoresLayout";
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

/// <summary>A container as the canvas stack's <c>Container</c> (layout.slang): its kind and alignment, its gaps, padding and skew.</summary>
[StructLayout(LayoutKind.Sequential)]
public record struct ResidentContainer(uint Flags, uint Main, uint Cross, uint Columns, float Padding, float Spacing, float RowSpacing, float Skew)
{
    public const uint IsContainer = 1, Horizontal = 2, Grid = 4, AutoWidth = 8, AutoHeight = 16, KeepsTop = 32, KeepsLeft = 64;
    public const uint AlignStart = 0, AlignCenter = 1, AlignEnd = 2, AlignStretch = 3;
}

/// <summary>How a node sizes in its parent's stack, as the canvas stack's <c>Flex</c>: natural, min and max, grow, stretch.</summary>
[StructLayout(LayoutKind.Sequential)]
public record struct ResidentFlex(Vector2 Natural, Vector2 Min, Vector2 Max, float Grow, uint Flags)
{
    public const uint IsFlex = 1, Stretches = 2;
}

/// <summary>A node stuck to a point of its parent's box, as the canvas stack's <c>Anchor</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
public record struct ResidentAnchor(Vector2 Point, Vector2 Pivot, Vector2 Inset, uint Flags, float Unused)
{
    public const uint IsAnchored = 1;
}
