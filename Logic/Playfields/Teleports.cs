using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;

namespace Xanadu.Logic.Playfields;

/// <summary>Where the body ends up moving from one point to the next: at a teleporter's exit if it came into the entry, else where it went.</summary>
public static class Teleports
{
    public static Vector2 Through(EntityStore store, Vector2 from, Vector2 to, double clock) =>
        store.Query<Teleporter>().Each(new Take(from, to, clock)).At;

    private struct Take(Vector2 from, Vector2 to, double clock) : IEach<Teleporter>
    {
        public Vector2 At = to;
        private bool _taken;

        public void Execute(ref Teleporter teleporter)
        {
            if (!_taken && Teleporters.Takes(teleporter, from, to, clock))
            {
                At = teleporter.Exit;
                _taken = true;
            }
        }
    }
}
