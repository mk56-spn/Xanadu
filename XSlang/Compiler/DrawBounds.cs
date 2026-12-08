namespace XSlang.Compiler;

/// <summary>
/// The rect a fragment-only entity covers: x, y, width, height in its target's pixels, drawn as one quad over exactly
/// that rect. An entity with no geometry (no <c>DynamicMesh</c> for a corner system, no meshlet, no <c>DrawRect</c>) draws
/// nothing. Joins every program that has fragment systems.
/// </summary>
public static class DrawBounds
{
    public const string Rect = "DrawRect";

    public static SpineComponent RectComponent { get; } = new(Rect, IsPublic: true, "float4 rect;", Line: 0, SourceLabel: "spine");
}
