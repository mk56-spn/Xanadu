using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The explorer's tree (<see cref="WorkspaceExplorer"/>): every place, the open stack opened out with its files as the
/// session shows them (<see cref="StackFilesShown"/>), the stacks with edits and their pictures. What it asks comes as
/// signals on its <see cref="Entity"/>, heard by the shelf and the session.
/// </summary>
internal sealed class ExplorerSystem : BaseSystem, IDisposable
{
    private readonly EntityStore _store;
    private readonly WorkspaceExplorer _explorer;
    private readonly HashSet<string> _unsaved = new(StringComparer.Ordinal);
    private readonly ArchetypeQuery<Name> _stacks;

    public ExplorerSystem(EntityStore store, ShaderToolLayout ui) =>
        (_store, _explorer, _stacks) = (store, new WorkspaceExplorer(ui.ExplorerSlot), store.Query<Name>().AllTags(Tags.Get<ShelvedStack>()));

    /// <summary>The explorer's own entity, which its signals are emitted on.</summary>
    public Entity Entity => _explorer.Entity;

    protected override void OnUpdateGroup()
    {
        Entity session = Session.Shown(_store);
        if (session.IsNull)
            return;
        StackFilesShown files = session.GetComponent<StackFilesShown>();
        _unsaved.Clear();
        _stacks.EachEntity(new Edited(_store, _unsaved));
        Entity places = Shelf.Places(_store);
        _explorer.Show(places.GetComponent<ShaderPlaces>().Value, Shelf.PathOf(Session.Stack(session)), files.Looks, files.Open,
            _unsaved, () => Shelf.All(_store).ToDictionary(Shelf.PathOf, ShaderGrid.ThumbOf),
            ProjectSystem.Open(_store), places.GetComponent<ShaderPlaces>().Packages);
    }

    public void Dispose() => _explorer.Dispose();

    /// <summary>The paths of the stacks holding edits.</summary>
    private readonly record struct Edited(EntityStore Store, HashSet<string> Into) : IEachEntity<Name>
    {
        public void Execute(ref Name name, int id)
        {
            if (StackFiles.Of(Store.GetEntityById(id), FilesState.Edited) is not null)
                Into.Add(name.Value);
        }
    }
}
