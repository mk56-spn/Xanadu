using Friflo.Engine.ECS;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Rendering.Kept;

/// <summary>
/// The GPU state each material's stack keeps between frames, as one entity per material
/// (MaterialComponents.cs): its graph's buffers and images. Forgetting a
/// material deletes its entity and lets go of all of it at once.
/// </summary>
internal sealed class MaterialStore : IDisposable
{
    private readonly EntityStore _store;
    private readonly ArchetypeQuery<BuildBuffers> _builds;

    public MaterialStore(EntityStore store)
    {
        _store = store;
        _builds = _store.Query<BuildBuffers>();
    }

    /// <summary>The material's entity, or null when nothing was kept for it.</summary>
    public Entity Find(CanvasMaterial? material)
    {
        if (material is null)
            return default;
        Entities found = _store.ComponentIndex<UiMaterial, CanvasMaterial>()[material];
        return found.Count > 0 ? found[0] : default;
    }

    /// <summary>The material's entity, made the first time it is asked for.</summary>
    public Entity For(CanvasMaterial material)
    {
        Entity entity = Find(material);
        return entity.IsNull ? _store.CreateEntity(new UiMaterial(material)) : entity;
    }

    public Buffer[]? Built(CanvasMaterial? material) =>
        Find(material) is { IsNull: false } entity && entity.TryGetComponent(out BuildBuffers built) ? built.Buffers : null;

    /// <summary>Whether this is the first time <paramref name="frame"/> the material's compute runs; marks it run.</summary>
    public bool FirstRun(CanvasMaterial material, long frame)
    {
        Entity entity = For(material);
        if (entity.TryGetComponent(out RanFrame ran) && ran.Frame == frame)
            return false;
        entity.AddComponent(new RanFrame(frame));
        return true;
    }

    /// <summary>Lets go of everything kept for the material (its effect was dropped or recompiled away).</summary>
    public void Forget(CanvasMaterial material)
    {
        Entity entity = Find(material);
        if (entity.IsNull)
            return;
        if (entity.TryGetComponent(out BuildBuffers built))
            Release(built);
        HeldImages.Release(entity);
        entity.DeleteEntity();
    }

    /// <summary>Lets go of the material's own buffers; its <c>[Shared]</c> lists are the frame's, and stay.</summary>
    public static void Release(BuildBuffers built)
    {
        for (int k = 0; k < built.Buffers.Length; k++)
            if (built.Effect.Compiled.Build?.Shape.Buffers[k].Shared != true)
                built.Buffers[k].Dispose();
        built.DrawArgs?.Dispose();
        built.DispatchArgs?.Dispose();
        foreach (MoonWorks.Graphics.TransferBuffer? report in built.Reports ?? [])
            report?.Dispose();
    }

    public void Dispose()
    {
        _builds.Each(new DisposeBuilds());
        _store.Query<UiMaterial>().EachEntity(new DisposeHeld(_store));
    }

    private struct DisposeHeld(EntityStore store) : IEachEntity<UiMaterial>
    {
        public void Execute(ref UiMaterial material, int id) => HeldImages.Release(store.GetEntityById(id));
    }

    private struct DisposeBuilds : IEach<BuildBuffers>
    {
        public void Execute(ref BuildBuffers built) => Release(built);
    }
}
