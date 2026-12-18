using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The WORLD tree's rows for the IDE's world (<c>Assets/Shaders/Spine/ide/world.xs</c>): while its tab is in front, the
/// shown game's Spine world is listed (<see cref="SpineListings"/>), and each listing, or a new pick, becomes rows
/// (<see cref="WorldTreeRows"/>) sent when they changed. A row picked there comes back as an ask that
/// <see cref="GameAsks"/> carries out on INSPECT's pick, which the next rows show as the current one.
/// </summary>
internal sealed class WorldTreeSystem(EntityStore store, IdeWorld world) : BaseSystem
{
    private readonly WorldTreeRows _rows = new();
    private SpineListings? _listings;
    private (uint Version, uint Picked) _shown = (uint.MaxValue, 0);

    protected override void OnUpdateGroup()
    {
        Entity session = Session.Shown(store);
        SpinePreview? spine = !session.IsNull && session.GetComponent<ShaderPreview>().View is EffectPreview { Spine.Active: true } fx ? fx.Spine : null;
        if (!ReferenceEquals(spine?.Listings, _listings))
        {
            _listings?.Wanted = false;
            (_listings, _shown) = (spine?.Listings, (uint.MaxValue, 0));
        }
        if (spine is null)
        {
            if (world.EntitiesTotal is not null)
                (world.Entities, world.EntitiesTotal, world.EntitiesNumber) = ([], null, world.EntitiesNumber + 1);
            return;
        }
        spine.Listings.Wanted = world.WorldShows;
        if (spine.Listings.Listing is not { } listing)
            return;
        (uint, uint) now = (spine.Listings.Version, spine.Inspection.Entity);
        if (now == _shown)
            return;
        _shown = now;
        bool changed = _rows.Show(listing, spine.Inspection.Entity);
        if (changed || world.EntitiesTotal != listing.Total)
            (world.Entities, world.EntitiesTotal, world.EntitiesNumber) = (_rows.Rows, listing.Total, world.EntitiesNumber + 1);
    }
}
