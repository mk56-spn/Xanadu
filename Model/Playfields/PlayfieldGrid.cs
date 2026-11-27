using Xanadu.Model.Ecs.Components;

namespace Xanadu.Model.Playfields;

/// <summary>
/// The playfield's drawing grid, shared by the editor's snapping, the drawn
/// lines, and grid-sized items such as spikes.
/// </summary>
public static class PlayfieldGrid
{
    /// <summary>A grid cell's side, playfield units: 64, so 64 px on screen at play's default zoom (a unit is a stage pixel).</summary>
    public const float CellSize = 64f;

    /// <summary>True when a playfield point is inside the field.</summary>
    public static bool IsInside(Vector2 position, Playfield playfield) =>
        position.X >= 0 &&
        position.Y >= 0 &&
        position.X <= playfield.Width &&
        position.Y <= playfield.Height;

    /// <summary>The grid's cell, the same in every field: <see cref="CellSize"/> square, from the field's top-left corner.</summary>
    public static Vector2 Cell(Playfield playfield) => new(CellSize, CellSize);

    /// <summary>
    /// The grid crossing nearest <paramref name="point"/>, inside the field: where
    /// a point item such as a note lands with snapping on.
    /// </summary>
    public static Vector2 NearestCrossing(Vector2 point, Playfield playfield)
    {
        Vector2 cell = Cell(playfield);
        if (cell.X <= 0 || cell.Y <= 0)
            return point;

        return new Vector2(
            Math.Clamp(MathF.Round(point.X / cell.X) * cell.X, 0, playfield.Width),
            Math.Clamp(MathF.Round(point.Y / cell.Y) * cell.Y, 0, playfield.Height));
    }

    /// <summary>The top-left of the cell containing <paramref name="point"/>.</summary>
    public static Vector2 Snap(Vector2 point, Playfield playfield)
    {
        Vector2 cell = Cell(playfield);
        if (cell.X <= 0 || cell.Y <= 0)
            return point;

        return new Vector2(
            MathF.Floor(point.X / cell.X) * cell.X,
            MathF.Floor(point.Y / cell.Y) * cell.Y);
    }
}
