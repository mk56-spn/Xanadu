// xanadu.world: the one GPU world every stack shares (Docs/gpu-ecs-plan.md). Entities live on the
// GPU and stay there; a stack adds components, tags and systems to it, never a store of its own.
//
//     [Component] struct Particle { float2 position; float2 velocity; };   // a column in the world
//     [Tag] struct Fountain {};                                            // a stamp in the world
//
//     [System(Sim)] [With(Fountain)]
//     void step(Entity e, inout Particle p)      // once a frame for each live entity holding both
//     {
//         p.position += p.velocity * dt;
//         if (p.position.y > 400) world.despawn(e);
//     }
//
//     Entity e = world.spawn();                  // from any pass: live from the end of the group
//     world.set(e, Particle(…));                 // its components, before or after
//     world.tag<Fountain>(e);
//     Particle p = world.get<Particle>(e);       // any entity's, through its handle
//     if (world.alive(e) && world.has<Particle>(e)) …
//
// An entity is a place and a generation: the generation is odd while it lives and moves on when it
// is born or dies, so a handle to a dead one reads as dead even after its place is born again. A
// component or tag holds the generation it was set for (its stamp), so a death drops every one of
// them at once, whichever stack declared it.
//
// Spawning and despawning wait for the end of the group (the world's command buffer): a system
// never sees an entity come or go under it. Setting a component or tag takes effect at once; two
// threads setting the same one of the same entity leave either's.
//
// The groups a frame runs, in order, for every open stack at once: each stack's Sim systems run
// together, then the world flushes once. A system says which with [System(Sim)]; one that doesn't
// runs in Sim. A stack's own group says where it goes, [Group(after: Sim)] struct Collide {}; or
// [Group(before: Geometry)], and goes after them all when it says neither.
module world;
import xanadu.math;
import xanadu.store;
import xanadu.stage;

/// A group of systems the world runs in turn: [Group(after: Sim)] struct Name {};, [Group(before: X)], or [Group] for last.
[__AttributeUsage(_AttributeTargets.Struct)]
public struct GroupAttribute {};

/// A struct that is a column of the world: [Component] struct Name { … };.
[__AttributeUsage(_AttributeTargets.Struct)]
public struct ComponentAttribute {};

/// A struct that is a tag of the world, a stamp each entity carries or not: [Tag] struct Name {};.
[__AttributeUsage(_AttributeTargets.Struct)]
public struct TagAttribute {};

// The library's groups, under groups. so their names stay free: a system names one bare, [System(Sim)].
public namespace groups
{
    [Group] public struct Init {};        // makes what the world starts with
    [Group] public struct Input {};       // the camera, picking, orders
    [Group] public struct Sim {};         // what moves, fights, is born and dies
    [Group] public struct Geometry {};    // what is drawn where
    [Group] public struct Material {};    // what the drawn pixels are made of
    [Group] public struct Screen {};      // light, shadow and post
    [Group] public struct Overlay {};     // what draws over it all
}

/// One entity of the world: its place and the generation it was born as.
public struct Entity
{
    public uint index;
    public uint generation;

    public __init(uint index, uint generation) { this.index = index; this.generation = generation; }

    /// The handle to nothing.
    public static Entity none() => Entity(0xFFFFFFFFu, 0);

    /// Whether this is the handle to nothing (or a spawn the full world turned away).
    public property bool isNone => index == 0xFFFFFFFFu;

    /// A random number in 0..1 for this entity's life and salt: new every life, the same all through it.
    public float random(uint salt) => float(randomBits(uint3(index, generation, salt)) >> 8u) * (1.0 / 16777216.0);
};

/// What a [Component] struct is to the world: its column and its stamps, made by the build.
public interface IComponent
{
    static List<This> column();
    static List<uint> stamps();
};

/// What a [Tag] struct is to the world: its stamps, made by the build.
public interface ITag
{
    static List<uint> stamps();
};

/// Births at a steady rate, the fraction carried from frame to frame: keep one in a Stored, step it
/// once a frame from one thread, and spawn `due` that frame.
///
///     Stored<Births> births;
///     births.step(2500, MOST);              // one thread: this frame's share of 2500 a second
///     if (i < births.due) world.spawn() …   // a thread a birth
public struct Births
{
    public float owed;
    public uint due;

    /// This frame's births at `perSecond`, at most `most`; what can't be born now never piles up.
    [mutating]
    public void step(float perSecond, uint most)
    {
        float now = owed + perSecond * dt;
        due = min(uint(now), most);
        owed = min(now - due, float(most));
    }
};

/// How many spawns and despawns wait for the group's end.
public struct WorldTally
{
    public uint born;
    public uint died;
};

/// The world's store: every place's generation, the free places, and what waits for the group's end.
/// The build declares the one world in every stack that uses it, [Shared] [Size(n)] World world;.
[Block(n)]
public struct World
{
    public uint n;
    [Size(n)] List<uint> generations;         // odd while the place's entity lives
    Slots(n) places;
    [Size(n)] List<Entity> born;              // spawned this group, live at its end
    [Size(n)] List<Entity> died;              // despawned this group, gone at its end
    Stored<WorldTally> tally;
    [Copies] Gathered<uint>(n) live;          // the live places, gathered at each group's end: what systems run over

    /// The places the world holds.
    public property uint capacity => n;

    /// Whatever lives or last lived at place i.
    public Entity at(uint i) => Entity(i, generations[i]);

    /// How many lived at the last group's end.
    public property uint count => live.count;

    /// The k-th live place at the last group's end, k < count.
    public uint living(uint k) => live[k];

    /// Whether e lives: born, at the end of a group, and not dead since.
    public bool alive(Entity e) => e.index < n && (e.generation & 1u) != 0 && generations[e.index] == e.generation;

    /// A new entity, live at the end of the group; none when the world is full.
    public Entity spawn()
    {
        uint place;
        if (!places.take(place))
            return Entity.none();
        Entity e = Entity(place, generations[place] + 1);
        uint at;
        InterlockedAdd(tally.born, 1, at);
        born[at] = e;
        return e;
    }

    /// Kills e at the end of the group, with every component and tag it holds.
    public void despawn(Entity e)
    {
        if (!alive(e))
            return;
        uint at;
        InterlockedAdd(tally.died, 1, at);
        if (at < n)
            died[at] = e;
    }

    /// Whether e lives and holds a T.
    public bool has<T : IComponent>(Entity e) => alive(e) && T.stamps()[e.index] == e.generation;

    /// e's T, as last set.
    public T get<T : IComponent>(Entity e) => T.column()[e.index];

    /// Gives e a T, or sets the one it holds. A spawn not yet live takes it too.
    public void set<T : IComponent>(Entity e, T value)
    {
        if (e.index >= n)
            return;
        T.column()[e.index] = value;
        T.stamps()[e.index] = e.generation;
    }

    /// Takes e's T away.
    public void remove<T : IComponent>(Entity e)
    {
        if (e.index < n && T.stamps()[e.index] == e.generation)
            T.stamps()[e.index] = 0;
    }

    /// Whether e lives and carries tag T.
    public bool tagged<T : ITag>(Entity e) => alive(e) && T.stamps()[e.index] == e.generation;

    /// Tags e with T. A spawn not yet live takes it too.
    public void tag<T : ITag>(Entity e)
    {
        if (e.index < n)
            T.stamps()[e.index] = e.generation;
    }

    /// Takes tag T off e.
    public void untag<T : ITag>(Entity e)
    {
        if (e.index < n && T.stamps()[e.index] == e.generation)
            T.stamps()[e.index] = 0;
    }

    /// The group's end, for waiting change i: a spawn goes live, a despawn dies and frees its place.
    public void settle(uint i)
    {
        if (i < min(tally.born, n))
        {
            Entity e = born[i];
            generations[e.index] = e.generation;
        }
        if (i < min(tally.died, n))
        {
            Entity e = died[i];
            uint was;
            InterlockedCompareExchange(generations[e.index], e.generation, e.generation + 1, was);
            if (was == e.generation)
                places.give(e.index);
        }
    }

    /// After settle, from one thread: nothing waits any more, and the live list starts again.
    public void settled()
    {
        tally.born = 0;
        tally.died = 0;
        live.clear();
    }

    /// After settled, for place i: listed if it lives.
    public void gather(uint i)
    {
        if ((generations[i] & 1u) != 0)
            live.add(i);
    }
};

public namespace world
{
    /// The group's end: every waiting spawn goes live and every waiting despawn dies.
    [Pass(over: w.n)]
    public void flush(uint i, World w) => w.settle(i);

    /// After flush: nothing waits.
    [Pass(1, over: 1)]
    public void flushed(uint i, World w) => w.settled();

    /// After flushed: the live places listed, for the next group's systems.
    [Pass(over: w.n)]
    public void gathered(uint i, World w) => w.gather(i);
}
