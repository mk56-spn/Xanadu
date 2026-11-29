using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Ui.Systems.Layout;

/// <summary>Shows every playing keyed clip as it is this frame (<see cref="UiClips"/>).</summary>
public sealed class UiClipSystem : QuerySystem<KeyPlayback>
{
    private readonly List<Entity> _playing = [];

    protected override void OnUpdate()
    {
        Query.EachEntity(new Collect(Query.Store, _playing));

        // Showing one may add tween targets, which the query can't be open for.
        foreach (Entity root in _playing)
            UiClips.Step(root);
        _playing.Clear();
    }

    private readonly record struct Collect(EntityStore Store, List<Entity> Found) : IEachEntity<KeyPlayback>
    {
        public void Execute(ref KeyPlayback playback, int id) => Found.Add(Store.GetEntityById(id));
    }
}
