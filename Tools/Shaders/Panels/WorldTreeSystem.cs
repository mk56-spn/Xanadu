using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang.Spine;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The WORLD panel's page for the IDE's world (<c>Assets/Shaders/Spine/ide/world.xs</c>): while its tab is in front, what
/// it wants (<see cref="IdeWorldTree.Query"/>) is asked of the shown game's Spine world (<see cref="SpineListings"/>), and
/// each listing, or a new pick, becomes rows (<see cref="WorldTreeRows"/>) sent when they changed. A row picked there
/// comes back as an ask that <see cref="GameRequests"/> carries out on INSPECT's pick. A pick's page is asked for
/// (<see cref="SpineListings.Reveal"/>) until the panel took it, once: the user may scroll and fold from there.
/// </summary>
internal sealed class WorldTreeSystem(EntityStore store, IdeWorld world) : BaseSystem
{
    private SpineListings? _listings;
    private (uint Version, uint Picked) _shown = (uint.MaxValue, 0);
    private SpineListing? _page;
    private IdeFileRow[] _rows = [], _archetypes = [];
    private uint _requested, _revealed;
    private bool _kept;

    protected override void OnUpdateGroup()
    {
        IdeWorldTree tree = world.Tree;
        Entity session = Session.Shown(store);
        SpinePreview? spine = !session.IsNull && session.GetComponent<ShaderPreview>().View is EffectPreview { Spine.Active: true } fx ? fx.Spine : null;
        if (!ReferenceEquals(spine?.Listings, _listings))
        {
            _listings?.Query = null;
            (_listings, _shown, _revealed) = (spine?.Listings, (uint.MaxValue, 0), 0);
        }
        if (spine is null)
        {
            if (tree.Listed)
                tree.Show(_page = null, _rows = [], 0, false);
            return;
        }
        SpineListings listings = spine.Listings;
        listings.Query = tree.Shows ? tree.Query : null;
        uint picked = spine.Inspection.Entity;
        if (picked == 0 || (_page?.Revealed == picked && tree.Taken))
            _revealed = picked;
        listings.Reveal = picked != _revealed ? picked : 0;
        if (listings.Listing is not { } listing || _shown == (listings.Version, picked))
            return;
        _shown = (listings.Version, picked);
        Show(tree, listing, picked, listings.ListedQuery?.Selected ?? 0, listings.ListedQuery is { Archetype: not 0 });
        if (listings.Archetypes is { } archetypes && WorldTreeRows.Of(archetypes, listing.Total) is var table && !WorldTreeRows.Same(table, _archetypes))
            tree.ShowArchetypes(_archetypes = table);
    }

    /// <summary>Sends <paramref name="listing"/>'s page when anything the panel shows of it changed.</summary>
    private void Show(IdeWorldTree tree, SpineListing listing, uint picked, uint requested, bool kept)
    {
        IdeFileRow[] rows = WorldTreeRows.Of(listing, picked);
        bool same = _page is { } was && tree.Listed && (requested, kept) == (_requested, _kept) && WorldTreeRows.Same(rows, _rows)
            && (was.First, was.Shown, was.Total, was.Selected, was.Archetypes, was.Revealed)
                == (listing.First, listing.Shown, listing.Total, listing.Selected, listing.Archetypes, listing.Revealed);
        if (!same)
            tree.Show(_page = listing, _rows = rows, _requested = requested, _kept = kept);
    }
}
