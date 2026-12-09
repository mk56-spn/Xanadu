using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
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

    public ExplorerSystem(EntityStore store, ShaderToolLayout ui) => (_store, _explorer) = (store, new WorkspaceExplorer(ui.ExplorerSlot));

    /// <summary>The explorer's own entity, which its signals are emitted on.</summary>
    public Entity Entity => _explorer.Entity;

    protected override void OnUpdateGroup()
    {
        Entity session = Session.Shown(_store);
        if (session.IsNull)
            return;
        StackFilesShown files = session.GetComponent<StackFilesShown>();
        var stacks = Shelf.All(_store);
        _explorer.Show(Shelf.Places(_store).GetComponent<ShaderPlaces>().Value, Shelf.PathOf(Session.Stack(session)), files.Looks, files.Open,
            stacks.Where(stack => StackFiles.Of(stack, FilesState.Edited) is not null).Select(Shelf.PathOf).ToHashSet(),
            stacks.ToDictionary(Shelf.PathOf, ShaderGrid.ThumbOf));
    }

    public void Dispose() => _explorer.Dispose();
}
