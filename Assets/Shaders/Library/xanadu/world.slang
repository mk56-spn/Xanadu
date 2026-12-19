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
// is born or dies, so a handle to a dead one reads as dead even after its place is born again.
//
// The world is an archetype store. Every distinct set of components and tags an entity holds is an
// archetype; its entities' components lie in one heap of words, the archetype's rows together and
// each component a packed column (SoA). Rows run archetype by archetype, so a system runs a thread a
// row and a whole warp asks the same archetype whether it holds what the system takes. Tags are only
// in the archetype's set: they take no room per entity. However many kinds the stacks declare, the
// world is the same few lists.
//
// What changes an entity's set waits for the end of the group (the world's command buffer): spawn,
// despawn, tag, untag, remove, and set of a component it doesn't hold yet. A system never sees an
// entity come, go or change archetype under it. Setting a component it holds writes it in place, at
// once. At the group's end the flush settles every waiting change and lays the heap out again (a
// group that changed nothing leaves it as it was); the last change said about a kind wins.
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

/// What a [Component] struct is to the world: its kind's number, made by the build.
public interface IComponent
{
    static uint id();
};

/// What a [Tag] struct is to the world: its kind's number, made by the build.
public interface ITag
{
    static uint id();
};

/// How many words a T takes in its column (scalar layout: a float3 is 3).
public uint wordsOf<T>() => uint(sizeof(T)) / 4;

/// Rounded up to 4 words (16 bytes), so every column and payload slot starts 16-byte aligned (SpirvAlignment).
uint align4(uint words) => (words + 3u) & ~3u;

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

/// The most kinds (components and tags) one archetype holds.
public static const uint KINDS = 16;

/// The most archetypes the world holds.
public static const uint ARCHETYPES = 256;

/// A heap's words for each place the world holds.
public static const uint WORDS_EACH = 32;

/// No archetype, row or command.
static const uint NO = 0xFFFFFFFFu;

/// A place's flag in a flush: born this group, so it has nothing to carry over.
static const uint BORN = 0x80000000u;

/// One set of kinds and where its entities lie: rows start..start+count, words from base, each
/// kind's column after the ones before it (count rows of its size each). Kinds are in order of number.
public struct Archetype
{
    public uint kinds;                        // how many it holds
    public uint words;                        // one row's words, every component's together
    public uint count;                        // its entities
    public uint start;                        // its first row
    public uint base;                         // its first word in the heap
    public uint wasCount;                     // the same, before the last flush laid the heap out again
    public uint wasStart;
    public uint wasBase;
    public uint ids[KINDS];                   // each kind's number
    public uint sizes[KINDS];                 // each kind's words; 0 for a tag
};

/// A change waiting for the group's end.
public struct WorldCommand
{
    public uint place;
    public uint generation;
    public uint kind;                         // SPAWN, DESPAWN, ADD or REMOVE
    public uint id;                           // the kind added or removed
    public uint words;                        // an added component's words (0 for a tag)
    public uint payload;                      // where its value waits
    public uint next;                         // the place's change before this one + 1, 0 for none
    public uint pad;
};

static const uint SPAWN = 1, DESPAWN = 2, ADD = 3, REMOVE = 4;

/// What waits for the group's end, and which heap is the live one.
public struct WorldTally
{
    public uint commands;
    public uint payload;
    public uint side;
    public uint pad;
};

/// A set of kinds being worked out: numbers in order, each with its words.
struct KindSet
{
    uint count;
    uint ids[KINDS];
    uint sizes[KINDS];

    int find(uint id)
    {
        for (uint j = 0; j < count; j++)
            if (ids[j] == id)
                return int(j);
        return -1;
    }

    [mutating]
    void add(uint id, uint words)
    {
        if (find(id) >= 0 || count >= KINDS)
            return;
        uint j = count;
        while (j > 0 && ids[j - 1] > id)
        {
            ids[j] = ids[j - 1];
            sizes[j] = sizes[j - 1];
            j--;
        }
        ids[j] = id;
        sizes[j] = words;
        count++;
    }

    [mutating]
    void drop(uint id)
    {
        int at = find(id);
        if (at < 0)
            return;
        for (uint j = uint(at); j + 1 < count; j++)
        {
            ids[j] = ids[j + 1];
            sizes[j] = sizes[j + 1];
        }
        count--;
    }

    /// Its hash, never 0 (0 marks a free archetype).
    uint hash()
    {
        uint h = 2166136261u;
        for (uint j = 0; j < count; j++)
            h = (h ^ ids[j]) * 16777619u;
        return h | 1u;
    }
};

/// The world's store: each place's generation and home, the archetypes, the heap (two sides: a flush
/// lays the next out from the last), each row's place, and what waits for the group's end.
/// The build declares the one world in every stack that uses it, [Shared] [Size(n)] World world;.
[Block(n)]
public struct World
{
    public uint n;
    [Size(n)] List<uint> generations;         // odd while the place's entity lives
    Slots(n) places;
    [Size(n)] List<uint2> homes;              // a live place's archetype and row
    [Size(n)] List<uint2> rows;               // each row's place and archetype, archetype by archetype
    [Size(256)] List<Archetype> archetypes;
    [Size(256)] List<uint> hashes;            // each archetype's set's hash, 0 while free
    [Size(256)] List<uint> fills;             // in a flush: the rows each archetype takes
    [Size(n * 32)] List<uint> heapA;
    [Size(n * 32)] List<uint> heapB;
    [Size(n)] List<uint> heads;               // each place's newest waiting change + 1, 0 for none
    [Size(n)] List<uint2> moving;             // in a flush: the archetype a place goes to and its row in it
    [Size(n * 4)] List<WorldCommand> commands;
    [Size(n * 8)] List<uint> payload;         // the waiting components' values
    Stored<WorldTally> tally;
    [Copies] Stored<uint> live;               // how many rows: what systems run over

    /// The places the world holds.
    public property uint capacity => n;

    /// Itself: how WorldReach names a stack's world, whose bare name the namespace world shares (a call tells them apart).
    public World itself() => this;

    /// Whatever lives or last lived at place i.
    public Entity at(uint i) => Entity(i, generations[i]);

    /// How many lived at the last group's end.
    public property uint count => live;

    /// Row k: its place and its archetype, k < count.
    public uint2 row(uint k) => rows[k];

    /// Whether e lives: born, at the end of a group, and not dead since.
    public bool alive(Entity e) => e.index < n && (e.generation & 1u) != 0 && generations[e.index] == e.generation;

    /// Whether archetype a holds kind `id`.
    public bool holds(uint a, uint id)
    {
        uint kinds = archetypes[a].kinds;
        for (uint j = 0; j < kinds; j++)
            if (archetypes[a].ids[j] == id)
                return true;
        return false;
    }

    /// Row k's place in its archetype a.
    public uint local(uint a, uint k) => k - archetypes[a].start;

    /// The live heap's first word.
    uint64_t heap(uint side) => side == 0 ? uint64_t(heapA) : uint64_t(heapB);

    /// Where kind `id`'s column starts in archetype a's part of the heap, as `side` lays it out: in
    /// words from the heap's first (always 4-word / 16-byte aligned). `was` reads the layout before the last flush.
    uint columnAt(uint a, uint id, bool was)
    {
        uint at = was ? archetypes[a].wasBase : archetypes[a].base;
        uint count = was ? archetypes[a].wasCount : archetypes[a].count;
        uint kinds = archetypes[a].kinds;
        for (uint j = 0; j < kinds && archetypes[a].ids[j] != id; j++)
            at += align4(count * archetypes[a].sizes[j]);
        return at;
    }

    /// Archetype a's column of T (kind `id`): index it by a row's place in the archetype, local(a, k).
    public Ptr<T> column<T>(uint a, uint id) => Ptr<T>(heap(tally.side) + uint64_t(columnAt(a, id, false)) * 4);

    /// Whether e lives and holds a T.
    public bool has<T : IComponent>(Entity e) => alive(e) && holds(homes[e.index].x, T.id());

    /// Whether e lives and carries tag T.
    public bool tagged<T : ITag>(Entity e) => alive(e) && holds(homes[e.index].x, T.id());

    /// e's T, as last set; only for an e that has<T>.
    public T get<T : IComponent>(Entity e)
    {
        uint2 home = homes[e.index];
        return column<T>(home.x, T.id())[local(home.x, home.y)];
    }

    /// Sets e's T in place when it holds one and nothing else waits for it; otherwise gives it one at the
    /// group's end (a spawn not yet live takes it then too).
    public void set<T : IComponent>(Entity e, T value)
    {
        if (e.index >= n)
            return;
        if (heads[e.index] == 0 && has<T>(e))
        {
            uint2 home = homes[e.index];
            column<T>(home.x, T.id())[local(home.x, home.y)] = value;
            return;
        }
        uint words = wordsOf<T>();
        uint at;
        InterlockedAdd(tally.payload, align4(words), at);
        if (at + words > n * 8)
            return;
        Ptr<T>(uint64_t(payload) + uint64_t(at) * 4)[0] = value;
        record(e, ADD, T.id(), words, at);
    }

    /// Takes e's T away at the group's end.
    public void remove<T : IComponent>(Entity e) => record(e, REMOVE, T.id(), 0, 0);

    /// Tags e with T at the group's end.
    public void tag<T : ITag>(Entity e) => record(e, ADD, T.id(), 0, 0);

    /// Takes tag T off e at the group's end.
    public void untag<T : ITag>(Entity e) => record(e, REMOVE, T.id(), 0, 0);

    /// A new entity, live at the end of the group; none when the world is full.
    public Entity spawn()
    {
        uint place;
        if (!places.take(place))
            return Entity.none();
        Entity e = Entity(place, generations[place] + 1);
        record(e, SPAWN, 0, 0, 0);
        return e;
    }

    /// Kills e at the end of the group, with every component and tag it holds.
    public void despawn(Entity e)
    {
        if (alive(e))
            record(e, DESPAWN, 0, 0, 0);
    }

    /// A change for the group's end, onto its place's chain, newest first.
    void record(Entity e, uint kind, uint id, uint words, uint at)
    {
        if (e.index >= n)
            return;
        uint c;
        InterlockedAdd(tally.commands, 1, c);
        if (c >= n * 4)
            return;
        WorldCommand w;
        w.place = e.index;
        w.generation = e.generation;
        w.kind = kind;
        w.id = id;
        w.words = words;
        w.payload = at;
        w.pad = 0;
        uint was;
        InterlockedExchange(heads[e.index], c + 1, was);
        w.next = was;
        commands[c] = w;
    }

    /// Whether the group changed anything.
    property bool changed => tally.commands != 0;

    /// The archetype for this set: the one there, or a new one claimed; NO when the world has no room.
    uint claim(KindSet set)
    {
        uint h = set.hash();
        for (uint probe = 0; probe < 256; probe++)
        {
            uint a = (h + probe) & 255u;
            uint was;
            InterlockedCompareExchange(hashes[a], 0, h, was);
            if (was == h)
                return a;
            if (was != 0)
                continue;
            uint words = 0;
            archetypes[a].kinds = set.count;
            for (uint j = 0; j < KINDS; j++)
            {
                archetypes[a].ids[j] = j < set.count ? set.ids[j] : 0;
                archetypes[a].sizes[j] = j < set.count ? set.sizes[j] : 0;
                words += j < set.count ? set.sizes[j] : 0;
            }
            archetypes[a].words = words;
            return a;
        }
        return NO;
    }

    /// The flush, for place i: its waiting changes settled into where it goes (moving), its life into its generation.
    public void resolve(uint i)
    {
        if (!changed)
            return;
        uint gen = generations[i];
        bool was = (gen & 1u) != 0;
        uint head = heads[i];
        if (head == 0)
        {
            moving[i] = uint2(was ? homes[i].x : NO, 0);
            return;
        }

        bool born = false, died = false;
        uint bornAs = 0;
        for (uint c = head; c != 0; c = commands[c - 1].next)
        {
            WorldCommand w = commands[c - 1];
            if (w.kind == SPAWN && !was && !born)
            {
                born = true;
                bornAs = w.generation;
            }
            if (w.kind == DESPAWN && was && w.generation == gen)
                died = true;
        }

        if (died)
        {
            generations[i] = gen + 1;
            places.give(i);
        }
        if (died || (!was && !born))
        {
            moving[i] = uint2(NO, 0);
            return;
        }

        uint life = born ? bornAs : gen;
        if (born)
            generations[i] = bornAs;
        KindSet set;
        set.count = 0;
        if (!born)
        {
            uint from = homes[i].x;
            set.count = archetypes[from].kinds;
            for (uint j = 0; j < KINDS; j++)
            {
                set.ids[j] = archetypes[from].ids[j];
                set.sizes[j] = archetypes[from].sizes[j];
            }
        }

        // Newest first: the first change said about a kind is the last, and stands.
        KindSet handled;
        handled.count = 0;
        for (uint c = head; c != 0; c = commands[c - 1].next)
        {
            WorldCommand w = commands[c - 1];
            if (w.generation != life || (w.kind != ADD && w.kind != REMOVE) || handled.find(w.id) >= 0)
                continue;
            handled.add(w.id, 0);
            if (w.kind == ADD)
                set.add(w.id, w.words);
            else
                set.drop(w.id);
        }

        uint a = claim(set);
        if (a == NO)
        {
            generations[i] = life + 1;
            places.give(i);
        }
        moving[i] = uint2(a, born ? BORN : 0);
    }

    /// After resolve, for place i: its row in the archetype it goes to.
    public void seat(uint i)
    {
        if (!changed)
            return;
        uint2 m = moving[i];
        if (m.x == NO)
            return;
        uint at;
        InterlockedAdd(fills[m.x], 1, at);
        moving[i] = uint2(m.x, at | (m.y & BORN));
    }

    /// After count, from one thread: every archetype's rows and words laid out after the one before, on the other side.
    public void layOut()
    {
        if (!changed)
            return;
        uint row = 0, word = 0;
        for (uint a = 0; a < 256; a++)
        {
            if (hashes[a] == 0)
                continue;
            uint taken = fills[a];
            fills[a] = 0;
            archetypes[a].wasCount = archetypes[a].count;
            archetypes[a].wasStart = archetypes[a].start;
            archetypes[a].wasBase = archetypes[a].base;
            archetypes[a].count = taken;
            archetypes[a].start = row;
            archetypes[a].base = word;
            row += taken;
            uint kinds = archetypes[a].kinds;
            for (uint j = 0; j < kinds; j++)
                word += align4(taken * archetypes[a].sizes[j]);
        }
        live = row;
        tally.side = tally.side ^ 1u;
    }

    /// After layOut, for place i: its row written, its components carried to the new side (or taken
    /// from what waited), its home moved.
    public void move(uint i)
    {
        if (!changed)
            return;
        uint head = heads[i];
        heads[i] = 0;
        uint2 m = moving[i];
        if (m.x == NO)
            return;
        uint a = m.x, mine = m.y & ~BORN;
        bool born = (m.y & BORN) != 0;
        uint row = archetypes[a].start + mine;
        rows[row] = uint2(i, a);
        uint life = generations[i];
        uint2 home = homes[i];
        uint was = home.x;
        uint wasMine = born ? 0 : home.y - archetypes[was].wasStart;
        Ptr<uint> to = Ptr<uint>(heap(tally.side));
        Ptr<uint> from = Ptr<uint>(heap(tally.side ^ 1u));
        uint most = n * 32;
        uint col = archetypes[a].base;
        uint kinds = archetypes[a].kinds;
        for (uint j = 0; j < kinds; j++)
        {
            uint size = archetypes[a].sizes[j];
            uint id = archetypes[a].ids[j];
            uint at = col + mine * size;
            col += align4(archetypes[a].count * size);
            if (size == 0 || at + size > most)
                continue;
            uint waited = NO;
            for (uint c = head; c != 0 && waited == NO; c = commands[c - 1].next)
            {
                WorldCommand w = commands[c - 1];
                if (w.generation == life && w.id == id && (w.kind == ADD || w.kind == REMOVE))
                    waited = w.kind == ADD ? w.payload : NO - 1;
            }
            if (waited < NO - 1)
            {
                for (uint k = 0; k < size; k++)
                    to[at + k] = payload[waited + k];
            }
            else if (!born && holds(was, id))
            {
                uint source = columnAt(was, id, true) + wasMine * size;
                for (uint k = 0; k < size; k++)
                    to[at + k] = source + k < most ? from[source + k] : 0;
            }
            else
            {
                for (uint k = 0; k < size; k++)
                    to[at + k] = 0;
            }
        }
        homes[i] = uint2(a, row);
    }

    /// After move, from one thread: nothing waits any more.
    public void moved()
    {
        tally.commands = 0;
        tally.payload = 0;
    }
};

/// Unambiguous alias for `World` when another module (such as `ui.layout`) also defines a `World` struct.
public typealias EcsWorld = World;

/// How library code reaches the stack's world: the build exports it in every stack that has one.
public interface IWorldReach
{
    static World get();
};

/// The stack's world, for library code that isn't handed it: WorldReach.get().tagged<Stone>(e).
public extern struct WorldReach : IWorldReach;

public namespace world
{
    /// The group's end: every place's waiting changes settled into where it goes.
    [Pass(over: w.n)]
    public void flush(uint i, World w) => w.resolve(i);

    /// After flush: each place's row in its archetype.
    [Pass(over: w.n)]
    public void counted(uint i, World w) => w.seat(i);

    /// After counted: the archetypes laid out on the other side of the heap.
    [Pass(1, over: 1)]
    public void laid(uint i, World w) => w.layOut();

    /// After laid: every entity carried to its row on the new side.
    [Pass(over: w.n)]
    public void carried(uint i, World w) => w.move(i);

    /// After carried: nothing waits.
    [Pass(1, over: 1)]
    public void flushed(uint i, World w) => w.moved();
}
