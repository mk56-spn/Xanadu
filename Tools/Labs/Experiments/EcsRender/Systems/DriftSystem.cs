using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Labs.Experiments.EcsRender.Systems;

internal sealed class DriftSystem : QuerySystem<Position, UiRotation, Drift>
{
    protected override void OnUpdate()
    {
        float time = Tick.time;
        foreach (var (placed, turns, drifts, entities) in Query.Chunks)
        {
            Span<Position> place = placed.Span;
            Span<UiRotation> turn = turns.Span;
            Span<Drift> drift = drifts.Span;
            for (int i = 0; i < entities.Length; i++)
            {
                ref readonly Drift d = ref drift[i];
                (float sin, float cos) = MathF.SinCos(d.Phase + time * d.Speed);
                place[i].Value = d.Home + new Vector2(cos, sin) * d.Radius;
                turn[i].Radians = time * d.Speed;
            }
        }
    }
}
