using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Model.Ecs.Components;
using Xanadu.Ui.Ecs;
using Xanadu.Ui.Ecs.Ui;
using Position = Xanadu.Core.Position;

namespace Xanadu.Logic.Editor;

/// <summary>
/// Reads the one editor entity and the chrome and overlays around it. Pointer
/// tools all start by asking the same questions — is an editor open, is a panel
/// under the pointer, is a modal in the way — so those live here once.
/// </summary>
public sealed class EditorSceneQuery(EntityStore entities)
{
    public EntityStore Store { get; } = entities;

    /// <summary>The first entity carrying a component, or default when there is none.</summary>
    public static Entity First<T>(EntityStore store) where T : struct, IComponent
    {
        foreach (Entity entity in store.Query<T>().Entities)
            return entity;

        return default;
    }

    /// <summary>The first entity carrying both components, or default when there is none.</summary>
    public static Entity First<T1, T2>(EntityStore store)
        where T1 : struct, IComponent
        where T2 : struct, IComponent
    {
        foreach (Entity entity in store.Query<T1, T2>().Entities)
            return entity;

        return default;
    }

    /// <summary>The first entity carrying all three components, or default when there is none.</summary>
    public static Entity First<T1, T2, T3>(EntityStore store)
        where T1 : struct, IComponent
        where T2 : struct, IComponent
        where T3 : struct, IComponent
    {
        foreach (Entity entity in store.Query<T1, T2, T3>().Entities)
            return entity;

        return default;
    }

    /// <summary>The editor entity, or default when none is open.</summary>
    public Entity Editor()
    {
        foreach (Entity entity in Store
                     .Query<PlayfieldView, Playfield, Playhead, NoteSelection>()
                     .Entities)
        {
            return entity;
        }

        return default;
    }

    /// <summary>True while a warning or a scene confirmation sits over the editor.</summary>
    public bool IsModalOpen() =>
        Store.Query<WarningPopup>().Count > 0 || Store.Query<SceneConfirmation>().Count > 0;

    /// <summary>True when a control that takes input covers the screen point.</summary>
    public bool IsOverPanel(Vector2 screenPosition) =>
        Store.Query<Laid>().AllTags(Tags.Get<TakesInput>()).EachEntity(new Covers(Store, screenPosition)).Found;

    public bool IsOverNoteBar(Vector2 screenPosition) =>
        Store.Query<Laid>().AllTags(Tags.Get<EditorNoteBarPanel>()).EachEntity(new Covers(Store, screenPosition)).Found;

    /// <summary>Whether any of the entities' laid-out boxes covers the point.</summary>
    private struct Covers(EntityStore store, Vector2 point) : IEachEntity<Laid>
    {
        public bool Found;

        public void Execute(ref Laid laid, int id) => Found |= UiLayout.Box(store.GetEntityById(id)).HasPoint(point);
    }
}
