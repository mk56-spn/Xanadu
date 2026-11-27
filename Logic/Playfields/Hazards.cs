using Friflo.Engine.ECS;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Playfields;

namespace Xanadu.Logic.Playfields;

/// <summary>What kills the body on touch: saws (<see cref="Saws.Cuts"/>) and spikes (<see cref="Spikes.Cuts"/>).</summary>
public sealed class Hazards(EntityStore store)
{
    private readonly ArchetypeQuery<Saw> _saws = store.Query<Saw>();
    private readonly ArchetypeQuery<Spike> _spikes = store.Query<Spike>();

    /// <summary>Whether anything deadly touches the body's box centred at <paramref name="body"/>.</summary>
    public bool Touch(Vector2 body) =>
        _saws.Each(new SawTouch(body)).Cut || _spikes.Each(new SpikeTouch(body)).Cut;

    private struct SawTouch(Vector2 body) : IEach<Saw>
    {
        public bool Cut;

        public void Execute(ref Saw saw) => Cut |= Saws.Cuts(saw, body);
    }

    private struct SpikeTouch(Vector2 body) : IEach<Spike>
    {
        public bool Cut;

        public void Execute(ref Spike spike) => Cut |= Spikes.Cuts(spike, body);
    }
}
