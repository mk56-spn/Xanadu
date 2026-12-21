using System.Collections.Generic;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The explorer's rows (<see cref="ExplorerRows"/>) for the IDE's world, whose EXPLORER tab draws them as a tree on the
/// GPU (<c>Assets/Shaders/Spine/ide/explorer.xs</c>): every place, the open stack opened out with its files as the
/// session shows them (<see cref="StackFilesShown"/>), the stacks with edits marked. What the world asks of a row
/// (<see cref="Requested"/>, from <see cref="GameBarSystem"/>) comes out as signals on <see cref="Entity"/>, heard by the
/// shelf and the session.
/// </summary>
internal sealed class ExplorerSystem : BaseSystem
{
    private readonly EntityStore _store;
    private readonly IdeWorld _world;
    private readonly ExplorerRows _rows = new();
    private readonly HashSet<string> _unsaved = new(StringComparer.Ordinal);
    private readonly ArchetypeQuery<Name> _stacks;
    private readonly List<IdeRequest> _requested = [];
    private uint _namedCount;

    public ExplorerSystem(EntityStore store, IdeWorld world)
    {
        (_store, _world, Entity, _stacks) = (store, world, store.CreateEntity(), store.Query<Name>().AllTags(Tags.Get<ShelvedStack>()));
        Entity.AddSignalHandler<NameNew>(signal => _rows.Name(signal.Event));
    }

    /// <summary>The explorer's own entity, which its signals are emitted on.</summary>
    public Entity Entity { get; }

    /// <summary>An explorer ask of the world's (<see cref="IdeRequest.Explore"/> … <see cref="IdeRequest.RemoveFile"/>), carried out in this system's turn.</summary>
    public void Requested(IdeRequest request) => _requested.Add(request);

    protected override void OnUpdateGroup()
    {
        foreach (IdeRequest request in _requested)
        {
            string? named = null;
            if (request.Verb == IdeRequest.Rename && _world.Named.Key == request.Key && _world.Named.Count != _namedCount)
                (named, _namedCount) = (_world.Named.Name, _world.Named.Count);
            _rows.Request(request, Entity, named);
        }
        _requested.Clear();

        Entity session = Session.Shown(_store);
        if (session.IsNull)
            return;
        StackFilesShown files = session.GetComponent<StackFilesShown>();
        _unsaved.Clear();
        _stacks.EachEntity(new Edited(_store, _unsaved));
        Entity places = Shelf.Places(_store);
        if (_rows.Show(places.GetComponent<ShaderPlaces>().Value, Shelf.PathOf(Session.Stack(session)), files.Looks, files.Open,
                _unsaved, ProjectSystem.Open(_store), places.GetComponent<ShaderPlaces>().Packages))
        {
            _world.Files = _rows.Rows;
            _world.FilesNumber++;
        }
    }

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
