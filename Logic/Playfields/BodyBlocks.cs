using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;

namespace Xanadu.Logic.Playfields;

/// <summary>The level's blocks against the body (pushed out, as by the field's walls) and against lines (the ranger's far bolt).</summary>
public sealed class BodyBlocks(EntityStore store)
{
    private readonly ArchetypeQuery<Block> _blocks = store.Query<Block>();

    /// <summary>
    /// Pushes the body out of any block it moved into from <paramref name="before"/>, killing its speed
    /// into the block, as the field's walls do. True when it was moving into one.
    /// </summary>
    public bool Contain(ref CurveBody body, Vector2 before)
    {
        Push push = _blocks.Each(new Push(body.Position, before));
        if (push.Total == Vector2.Zero)
            return false;

        body.Position = push.At;
        bool stopped = false;
        if (push.Total.X != 0f && MathF.Sign(push.Total.X) != MathF.Sign(body.Velocity.X) && body.Velocity.X != 0f)
        {
            stopped = true;
            body.Velocity.X = 0f;
        }

        if (push.Total.Y != 0f && MathF.Sign(push.Total.Y) != MathF.Sign(body.Velocity.Y) && body.Velocity.Y != 0f)
        {
            stopped = true;
            body.Velocity.Y = 0f;
        }

        return stopped;
    }

    /// <summary>How far a line from <paramref name="from"/> going <paramref name="way"/> runs before a block, up to <paramref name="reach"/>.</summary>
    public float Clear(Vector2 from, Vector2 way, float reach) => _blocks.Each(new First(from, way, reach)).Reach;

    private struct Push(Vector2 at, Vector2 before) : IEach<Block>
    {
        public Vector2 At = at;
        public Vector2 Total;

        public void Execute(ref Block block)
        {
            Vector2 out_ = Blocks.PushOut(block, At, before);
            At += out_;
            Total += out_;
        }
    }

    private struct First(Vector2 from, Vector2 way, float reach) : IEach<Block>
    {
        public float Reach = reach;

        public void Execute(ref Block block)
        {
            if (Blocks.Along(block, from, way, Reach) is { } hit)
                Reach = MathF.Min(Reach, hit);
        }
    }
}
