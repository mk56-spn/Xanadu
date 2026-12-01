// xanadu.store: what a graph keeps, by plain names.
//
//     [Size(256)] List<Part> parts;          // 256 parts, kept from frame to frame
//     Stored<uint> drawn;                    // one uint to count with (InterlockedAdd(drawn, 1))
//     Image<float4> shown;                   // the item's box, colour
//     [Clear(1e30)] Image<float> depth;      // one float a pixel, starting far away
//
// A list is read and written like an array (parts[i]); a library pass or schedule takes one as
// `List<uint> keys`. Many threads can add to one place at once with add, which hands back what
// it held before: the slot a thread fills when lists grow, or a tally when they don't.
//
//     uint slot = add(drawn, 1);             // the counter's one number
//     uint top = add(lists, ALIVE, 1);       // the number at lists[ALIVE]
//
// One value the graph keeps, a struct of its own, is Stored: read and written by its plain name,
// from any pass or draw, zero when made. Its uint fields take InterlockedAdd and friends.
//
//     struct Book { uint written; uint frame; float owed[4]; };
//     Stored<Book> book;
//     book.frame += 1;                       // from one thread
//     InterlockedAdd(book.written, 1, slot); // from many
//
// A list's last frame is its [History]: the two swap once a frame, before the graph's first node,
// so the list starts each frame with what it held two frames ago and the history with last frame's.
//
//     [Size(CELLS)] List<float> field;       // this frame's, written whole
//     [History(field)] List<float> fieldBefore;  // last frame's, read
//
// Two blocks keep a list and its count under one name, so no header slots are numbered by hand:
//
//     [Size(CAP)] Slots free;                // the free places in a pool of CAP, all free at first
//     [Size(CAP)] Gathered<uint> alive;      // a list threads add to, and how many it holds
//
//     uint slot;
//     if (free.take(slot)) pool[slot] = born; // a place, if one is free
//     free.give(i);                          // a place handed back
//     alive.add(i);                          // onto the end, safely from many threads
//     [Draw(..., copies: alive)]             // drawn once for each it holds
//     alive.clear();                         // from one thread, before the pass that adds
//
// Take and give in different passes: a place given back is ready to take from the next pass on.
//
// An image is read and written at a pixel (shown[group.pixel]); its format comes from what it
// holds, so a float is precise and a float4 is a half-float colour. [Precise] and [Compact]
// before an image change that (Slang/Texels.cs has the table).
module store;
import xanadu.math;

/// A list of T the graph keeps on the GPU: [Size(n)] List<T> name;. With the device layer it is a
/// pointer (the build pushes every list's address; a pass binds none of them), else a bound buffer.
/// Either way its layout is scalar: a float3 takes 12 bytes, as on the host.
#ifdef XANADU_LIST_POINTERS
public typealias List<T> = Ptr<T>;
#else
public typealias List<T> = RWStructuredBuffer<T, ScalarDataLayout>;
#endif

/// One T the graph keeps on the GPU, used by its plain name: Stored<T> name;.
public typealias Stored<T> = List<T>;

/// A picture the graph keeps, a T at each pixel: Image<float4> name;.
public typealias Image<T : ITexelElement> = RWTexture2D<T>;
public typealias Image3D<T : ITexelElement> = RWTexture3D<T>;
public typealias ImageArray<T : ITexelElement> = RWTexture2DArray<T>;

// Counting in a List<uint>: free functions, as a pointer takes no methods. A Stored<uint> counts by
// InterlockedAdd(name, by, before), its plain name being its one number.

/// Adds by to the number at `at`, safely when many threads add at once; what it held before.
public uint add(List<uint> list, uint at, uint by)
{
    uint before;
    InterlockedAdd(list[at], by, before);
    return before;
}

/// Adds by to the first number; what it held before.
public uint add(List<uint> list, uint by) => add(list, 0, by);

/// Takes by from the number at `at`, safely when many threads take at once; what it held before.
public uint take(List<uint> list, uint at, uint by) => add(list, at, 0u - by);

/// Keeps the larger of the number at `at` and value; what it held before.
public uint keepLarger(List<uint> list, uint at, uint value)
{
    uint before;
    InterlockedMax(list[at], value, before);
    return before;
}

/// Keeps the smaller of the number at `at` and value; what it held before.
public uint keepSmaller(List<uint> list, uint at, uint value)
{
    uint before;
    InterlockedMin(list[at], value, before);
    return before;
}

/// A list many threads add to at once, and how many it holds: [Size(n)] Gathered<T> name;.
/// Adding past n is turned away. Clear it from one thread before the pass that adds. Its tally is
/// what copies: draws by.
[Block(n)]
public struct Gathered<T>
{
    public uint n;
    [Size(n)] List<T> items;
    [Copies] Stored<uint> tally;              // how many were added (may pass n while a full add backs out)

    /// The most it holds.
    public property uint capacity => n;

    /// How many it holds.
    public property uint count => min(tally, n);

    /// Puts value on the end; false when it was full.
    public bool add(T value)
    {
        uint place;
        return add(value, place);
    }

    /// Puts value on the end, at `place`; false when it was full.
    public bool add(T value, out uint place)
    {
        InterlockedAdd(tally, 1, place);
        if (place >= n)
        {
            InterlockedAdd(tally, 0u - 1u);
            return false;
        }
        items[place] = value;
        return true;
    }

    /// Empties it.
    public void clear() => tally = 0;

    /// The i-th it holds.
    public __subscript(uint i) -> T { get => items[i]; }

    /// Puts value at i. (A block reaches a stack as a value, so it is put, never assigned.)
    public void put(uint i, T value) => items[i] = value;
};

/// How a Slots stands: how many places were given back, and how many handed out fresh.
public struct SlotTally
{
    public uint back;       // places given back, stacked in the Slots' list
    public uint fresh;      // places handed out fresh, from 0 up
};

/// The free places in a pool of n, taken and given back by many threads at once: [Size(n)] Slots name;.
/// All n are free at first, in order from 0.
[Block(n)]
public struct Slots
{
    public uint n;
    [Size(n)] List<uint> given;               // the places given back, stacked
    Stored<SlotTally> tally;

    /// The places in the pool.
    public property uint capacity => n;

    /// How many are free.
    public property uint count => tally.back + n - min(tally.fresh, n);

    /// A free place into slot; false (slot 0) when none is.
    public bool take(out uint slot)
    {
        uint back;
        InterlockedAdd(tally.back, 0u - 1u, back);
        if (int(back) > 0)
        {
            slot = given[back - 1];
            return true;
        }
        InterlockedAdd(tally.back, 1);
        InterlockedAdd(tally.fresh, 1, slot);
        if (slot < n)
            return true;
        InterlockedAdd(tally.fresh, 0u - 1u);
        slot = 0;
        return false;
    }

    /// Hands place i back.
    public void give(uint i)
    {
        uint place;
        InterlockedAdd(tally.back, 1, place);
        given[place] = i;
    }

    /// Every place free again.
    public void reset()
    {
        tally.back = 0;
        tally.fresh = 0;
    }
};

/// How many events a frame wrote and how many last frame's holds: an Events' own count.
public struct EventTally
{
    public uint written;    // this frame's, counted as they're written (may pass the room)
    public uint heard;      // last frame's that were kept
};

/// Things that happen in one frame, read the next: [Size(n)] Events<T> name;. Many threads add
/// this frame's; every thread can read last frame's. Turn it once a frame, from one thread,
/// before anything adds (in the pass that plans the frame): this frame's become last frame's.
///
///     deaths.turn();                         // one thread, first
///     deaths.add(d);                         // many threads; false when the frame's room is full
///     for (uint k = 0; k < deaths.heard; k++) Death d = deaths[k];   // last frame's
[Block(n)]
public struct Events<T>
{
    public uint n;
    [Size(n)] List<T> items;                  // this frame's
    [History(items)] List<T> last;            // last frame's
    Stored<EventTally> tally;

    /// The most a frame keeps.
    public property uint capacity => n;

    /// How many of last frame's there are to read.
    public property uint heard => tally.heard;

    /// Adds e to this frame's; false when the frame's room is full.
    public bool add(T e)
    {
        uint slot;
        InterlockedAdd(tally.written, 1, slot);
        if (slot >= n)
            return false;
        items[slot] = e;
        return true;
    }

    /// Last frame's i-th.
    public __subscript(uint i) -> T { get => last[i]; }

    /// From one thread, before anything adds: this frame's become last frame's to read.
    public void turn()
    {
        tally.heard = min(tally.written, n);
        tally.written = 0;
    }
};

/// One place's life in a Lives: how old it is, how long it lasts and how often it was born.
public struct Life
{
    public float age;       // seconds since its birth; below 0 while its first waits to start
    public float lasts;     // seconds it lives
    public uint births;     // how often the place was born; 0 before its first

    /// Living this frame: born, and not still waiting to start.
    public property bool alive => births > 0 && age >= 0;

    /// How far through its life it is: 0 at birth, 1 at death.
    public property float lived => saturate(age / lasts);

    /// Seconds it has left.
    public property float left => max(lasts - age, 0);
};

/// What a T.born is handed: which place, which of its births, and how long the life lasts
/// (1 second unless born says, b.lasts = 2.5).
public struct Birth
{
    public uint place;
    public uint births;     // 1 for the place's first
    public float lasts;

    public __init(uint place, uint births) { this.place = place; this.births = births; lasts = 1; }

    /// A random number in 0..1 for this birth and salt: new every life, the same all through it.
    public float random(uint salt) => float(randomBits(uint3(place, births, salt)) >> 8u) * (1.0 / 16777216.0);
};

/// n places that live, die and are born again for ever: [Size(n)] Lives<Spark> sparks;. Spark
/// says how one is born, static Spark born(inout Birth b), and [Each] and [Draw(each: sparks)]
/// run over the living only. The first lives wait a random share of their length, so they don't
/// all start at once (Docs/render-graph.md "Each").
///
///     [Each] void move(inout Spark s, Life life) { … }    // once a frame for each living one
///     Spark s = sparks[i];                                 // place i, from any pass or draw
///     if (sparks.life(i).alive) …
[Block(n)]
public struct Lives<T>
{
    public uint n;
    [Size(n)] List<T> items;
    [Size(n)] List<Life> lives;

    /// The places it holds.
    public property uint capacity => n;

    /// The thing in place i.
    public __subscript(uint i) -> T { get => items[i]; }

    /// Place i's life.
    public Life life(uint i) => lives[i];
};

/// How a Pool's own run stands: the births owed (a fraction carries), due this frame, and made so far.
public struct PoolTally
{
    public float owed;
    public uint due;
    public uint births;
};

/// A pool of n things, each in a place of its own from birth to death, and the live ones this
/// frame: [Size(n)] Pool<T> name;. A T that is IPooled (xanadu.particles) runs on the pool's own
/// passes, nothing hand-written:
///
///     fountain.begin(RATE); fountain.bear(); fountain.retire();   // in graph()
///
/// or run it by hand: take a place for a birth, give it back at a death; list a thing as live
/// each frame it lives, after the frame's turn (one thread, first).
///
///     pool.turn();                           // one thread, first: no live ones listed yet
///     uint slot;
///     if (pool.take(slot)) pool.put(slot, born); // a birth, if a place is free
///     T now = pool[i];                       // thing i
///     pool.give(i);                          // a death: place i free from the next pass on
///     pool.live(i);                          // thing i lives this frame
///     uint i = pool.living(k);               // the k-th live one, k < pool.count
[Block(n)]
public struct Pool<T>
{
    public uint n;
    [Size(n)] List<T> items;
    Slots(n) places;                          // the free places
    [Copies] Gathered<uint>(n) alive;         // this frame's live ones: what copies: pool draws
    [Size(n)] List<uint> held;                // 1 where bear put a thing retire hasn't let go
    Stored<PoolTally> tally;                  // the own run's births

    /// The places in the pool.
    public property uint capacity => n;

    /// How many are listed as live this frame.
    public property uint count => alive.count;

    /// A free place into slot; false (slot 0) when none is.
    public bool take(out uint slot) => places.take(slot);

    /// Hands place i back.
    public void give(uint i) => places.give(i);

    /// Lists thing i as live this frame.
    public void live(uint i) => alive.add(i);

    /// The k-th live one's place.
    public uint living(uint k) => alive[k];

    /// From one thread, before anything lists: no live ones yet this frame.
    public void turn() => alive.clear();

    /// Thing i.
    public __subscript(uint i) -> T { get => items[i]; }

    /// Puts value in place i. (A block reaches a stack as a value, so it is put, never assigned.)
    public void put(uint i, T value) => items[i] = value;

    // The pool's own run (begin, bear, retire in xanadu.particles).

    /// From one thread, first: no live ones yet this frame, and `births` more owed; as many as fit are due.
    public void begin(float births)
    {
        alive.clear();
        float owed = tally.owed + births;
        tally.due = min(uint(owed), n);
        tally.owed = min(owed - tally.due, float(n));
    }

    /// How many births are due this frame.
    public property uint due => tally.due;

    /// A place for a birth, held until retired, and the birth's number (from 1); false when none is free.
    public bool bear(out uint slot, out uint number)
    {
        number = 0;
        if (!places.take(slot))
            return false;
        held[slot] = 1;
        InterlockedAdd(tally.births, 1, number);
        number += 1;
        return true;
    }

    /// Whether place i holds a thing born and not yet retired.
    public bool holds(uint i) => held[i] != 0;

    /// Place i's thing died: the place is free from the next pass on.
    public void retire(uint i)
    {
        held[i] = 0;
        places.give(i);
    }
};

/// Passes the GPU picks and sizes: [Size(n)] Commands name; holds up to n commands, each one of the
/// passes graph() names in name.run(…) (0 the first) and the workgroups it runs, every thread of
/// them (an over: turns none away). A pass before the run writes them, from one thread:
///
///     next.set(0, hot ? 1 : 0, uint3(groups, 1, 1)); // the first command: pass 1 or 0, on groups
///     next.use(1);                                    // how many run: set it every frame
///
/// and graph() runs whatever it wrote, the CPU never knowing which (the device layer's generated
/// commands). The passes picked between take no arguments and touch no Image: they share one binding.
///
///     pick();
///     next.run(cool, hot);
[Block(n)]
public struct Commands
{
    public uint n;
    [Size(4 + n * 8)] List<uint> words;       // how many run, three spare, then each 8-uint command (32 bytes)

    /// The most commands it holds.
    public property uint capacity => n;

    /// Command k: pass (its place in run's list) over compute or mesh workgroups. Past the capacity it is dropped.
    public void set(uint k, uint pass, uint3 groups)
    {
        if (k >= n)
            return;
        uint at = 4 + k * 8;
        words[at] = pass;
        words[at + 1] = groups.x;
        words[at + 2] = groups.y;
        words[at + 3] = groups.z;
    }

    /// Command k: draw pass (its place in run's list) with vertex/instance counts. Past the capacity it is dropped.
    public void draw(uint k, uint pass, uint vertices, uint instances = 1, uint firstVertex = 0, uint firstInstance = 0)
    {
        if (k >= n)
            return;
        uint at = 4 + k * 8;
        words[at] = pass;
        words[at + 1] = vertices;
        words[at + 2] = instances;
        words[at + 3] = firstVertex;
        words[at + 4] = firstInstance;
    }

    /// How many of the commands run, from the first; at most the capacity.
    public void use(uint count) => words[0] = min(count, n);
};
