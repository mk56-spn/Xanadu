namespace XSlang.Compiler;

/// <summary>
/// The rect a fragment-only entity covers: x, y, width, height in its target's pixels, drawn as one quad over exactly
/// that rect, or over the part of it inside <c>cut</c> (min and max corners in the same pixels; everything unless said):
/// the look still sees the whole rect, so what is cut off is missing, not squashed. An entity wearing <c>FillsTarget</c> instead covers its whole target at the target's current size, read
/// on the GPU when it draws. An entity with no geometry (no <c>DynamicMesh</c> for a corner system, no meshlet, no
/// <c>DrawRect</c>, no <c>FillsTarget</c>) draws nothing. Both join every program that has fragment systems.
/// </summary>
public static class DrawBounds
{
    public const string Rect = "DrawRect";
    public const string Fill = "FillsTarget";

    public static SpineComponent RectComponent { get; } = new(Rect, IsPublic: true,
        "float4 rect; float4 cut = float4(-1e9, -1e9, 1e9, 1e9); float4 axes; float2 move; float4 outside;", Line: 0, SourceLabel: "spine");

    public static SpineTag FillTag { get; } = new(Fill, IsPublic: true, Line: 0, SourceLabel: "spine");
}
