// xanadu.store: what a stack keeps, by plain names.
//
//     list Part parts[256];                  // 256 parts, kept from frame to frame
//     resource uint drawn;                   // one uint to count with (InterlockedAdd(drawn, 1))
//     image float4 shown;                    // the item's box, colour
//     [Clear(1e30)] image float depth;       // one float a pixel, starting far away
//
// A list is read and written like an array (parts[i]); a library pass or schedule takes one as
// `List<uint> keys`. Many threads can add to one place at once with add, which hands back what
// it held before: the slot a thread fills when lists grow, or a tally when they don't.
//
//     uint slot = add(drawn, 1);             // the counter's one number
//     uint top = add(lists, ALIVE, 1);       // the number at lists[ALIVE]
//
// One value the stack keeps, a struct of its own, is a resource: read and written by its plain
// name, from any system, zero when made. Its uint fields take InterlockedAdd and friends.
//
//     struct Book { uint written; uint frame; float owed[4]; };
//     resource Book book;
//     book.frame += 1;                       // from one thread
//     InterlockedAdd(book.written, 1, slot); // from many
//
// A list's last frame is its [History]: the two swap once a frame, before the first system,
// so the list starts each frame with what it held two frames ago and the history with last frame's.
//
//     list float field[CELLS];               // this frame's, written whole
//     [History(field)] list float fieldBefore;  // last frame's, read
//
// Two blocks keep a list and its count under one name, so no header slots are numbered by hand:
//
//     block Slots free[CAP];                 // the free places in a pool of CAP, all free at first
//     block Gathered<uint> alive[CAP];       // a list threads add to, and how many it holds
//
//     uint slot;
//     if (free.take(slot)) pool[slot] = born; // a place, if one is free
//     free.give(i);                          // a place handed back
//     alive.add(i);                          // onto the end, safely from many threads
//     system draw each n < alive { … }       // drawn once for each it holds
//     alive.clear();                         // from one thread, before the system that adds
//
// Take and give in different systems: a place given back is ready to take from the next system on.
//
// An image is read and written at a pixel (shown[px.at]); its format comes from what it
// holds, so a float is precise and a float4 is a half-float colour. [Precise] and [Compact]
// before an image change that (Slang/Texels.cs has the table).
module store;
import xanadu.math;

/// A list of T the stack keeps on the GPU: `list T name[n];`, reached through its device
/// address (the build pushes every list's address; a system binds none of them). Its layout is scalar:
/// a float3 takes 12 bytes, as on the host.
public typealias List<T> = Ptr<T>;

/// One T the stack keeps on the GPU, used by its plain name: `resource T name;`.
public typealias Stored<T> = List<T>;

/// A picture the stack keeps, a T at each pixel: `image float4 name;`.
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

/// A list many threads add to at once, and how many it holds: `block Gathered<T> name[n];`.
/// Adding past n is turned away. Clear it from one thread before the system that adds. Its tally is
/// what `each i < name` draws by.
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

/// The free places in a pool of n, taken and given back by many threads at once: `block Slots name[n];`.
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

/// Systems the GPU picks and sizes: `block Commands name[n];` holds up to n commands, each naming
/// one of the `launched by name` systems (0 the first) and the workgroups it runs, every thread of
/// them. A system before the run writes them, from one thread:
///
///     next.set(0, hot ? 1 : 0, uint3(groups, 1, 1)); // the first command: system 1 or 0, on groups
///     next.use(1);                                    // how many run: set it every frame
///
/// and the GPU runs whatever it wrote, the CPU never knowing which (the device layer's generated
/// commands). The systems picked between touch no Image: they share one binding.
///
///     system cool launched by next each i < 64 { … }
///     system hot  launched by next each i < 64 { … }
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

/// Linearly interpolates a 1D lookup table stored at `values[start .. start + count)` at normalized `t` (0..1).
public float sampleLut(List<float> values, uint start, uint count, float t)
{
    if (count == 0)
        return 0.0;
    if (count == 1)
        return values[start];
    float f = saturate(t) * float(count - 1);
    uint a = min(uint(floor(f)), count - 1);
    uint b = min(a + 1, count - 1);
    return lerp(values[start + a], values[start + b], frac(f));
}

/// First index in `[0, count)` whose cumulative end `ends[i]` is strictly greater than `value`, or `count` when past all.
public uint findSpan(List<uint> ends, uint count, uint value)
{
    uint lo = 0, hi = count;
    while (lo < hi)
    {
        uint mid = (lo + hi) >> 1;
        if (ends[mid] <= value)
            lo = mid + 1;
        else
            hi = mid;
    }
    return lo;
}
