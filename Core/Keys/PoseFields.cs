namespace Xanadu.Core.Keys;

/// <summary>
/// The pose every placed thing lets clips key, whatever it is (a level item, a UI node): where it is (added to its
/// own place), how it is turned and sized, and how see-through (multiplied).
/// </summary>
public static class PoseFields
{
    public const string X = "x";
    public const string Y = "y";
    public const string Rotation = "rotation";
    public const string Scale = "scale";
    public const string Opacity = "opacity";

    public static readonly KeyField[] All =
    [
        new(X, KeyValueKind.Number, KeyCombine.Add, "move x"),
        new(Y, KeyValueKind.Number, KeyCombine.Add, "move y"),
        new(Rotation, KeyValueKind.Angle, KeyCombine.Add, "turn"),
        new(Scale, KeyValueKind.Number, KeyCombine.Multiply, "size"),
        new(Opacity, KeyValueKind.Number, KeyCombine.Multiply, "alpha"),
    ];

    /// <summary>The value that changes nothing: no move or turn, full size and full opacity.</summary>
    public static float Neutral(string field) => field is Scale or Opacity ? 1f : 0f;
}
