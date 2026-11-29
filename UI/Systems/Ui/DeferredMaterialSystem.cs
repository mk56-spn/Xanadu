using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>Gives each shown <see cref="UiDeferred"/> node its material once the host has it ready, and takes its spinner away.</summary>
public sealed class DeferredMaterialSystem : QuerySystem<UiDeferred, Drawable>
{
    private readonly List<Entity> _ready = [];

    protected override void OnUpdate()
    {
        _ready.Clear();
        Query.EachEntity(new FindReady(Query.Store, _ready));
        // Out of the query: the material and the spinner's removal change the nodes' shapes.
        foreach (Entity entity in _ready)
        {
            CanvasMaterial material = entity.GetComponent<UiDeferred>().Material;
            entity.RemoveComponent<UiDeferred>();
            UiNode.Wrap(entity).Busy(false).Fill(Colors.White).With(new UiMaterial(material));
        }
    }

    private readonly struct FindReady(EntityStore store, List<Entity> ready) : IEachEntity<UiDeferred, Drawable>
    {
        public void Execute(ref UiDeferred deferred, ref Drawable _, int id)
        {
            if (HostPlatform.MaterialReady(deferred.Material))
                ready.Add(store.GetEntityById(id));
        }
    }
}
