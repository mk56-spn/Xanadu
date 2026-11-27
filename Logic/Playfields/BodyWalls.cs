using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;

namespace Xanadu.Logic.Playfields;

/// <summary>The walls round the body: the fixed floor, the ceiling and both sides of the field.</summary>
public static class BodyWalls
{
    /// <summary>
    /// The floor and the field's edges are walls: they stop the body, killing
    /// its speed into them; true when the body was moving into one.
    /// </summary>
    public static bool Contain(ref CurveBody body, Playfield playfield)
    {
        bool stopped = false;
        float half = PlayRules.BodyWidth / 2;
        float halfHeight = PlayRules.BodyHeight / 2;
        float floor = PlayRules.FloorY(playfield) - halfHeight;
        if (body.Position.Y > floor)
        {
            stopped |= body.Velocity.Y > 0f;
            body.Position.Y = floor;
            body.Velocity.Y = MathF.Min(body.Velocity.Y, 0f);
        }

        if (body.Position.Y < halfHeight)
        {
            stopped |= body.Velocity.Y < 0f;
            body.Position.Y = halfHeight;
            body.Velocity.Y = MathF.Max(body.Velocity.Y, 0f);
        }

        if (body.Position.X < half)
        {
            stopped |= body.Velocity.X < 0f;
            body.Position.X = half;
            body.Velocity.X = MathF.Max(body.Velocity.X, 0f);
        }

        if (body.Position.X > playfield.Width - half)
        {
            stopped |= body.Velocity.X > 0f;
            body.Position.X = playfield.Width - half;
            body.Velocity.X = MathF.Min(body.Velocity.X, 0f);
        }

        return stopped;
    }
}
