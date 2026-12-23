module engine.search;

// Shared binary search over sorted ranges.

/// The first index below `n` for which `found(i)` is true, or `n` when none is.
/// `found` must be false before the answer and true from it on.
public uint firstWhere<F : IFunc<bool, uint>>(uint n, F found)
{
    uint lo = 0, hi = n;
    while (lo < hi) {
        uint mid = lo + ((hi - lo) >> 1);
        if (found(mid)) hi = mid; else lo = mid + 1;
    }
    return lo;
}
