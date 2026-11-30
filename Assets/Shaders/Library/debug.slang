// debug: seeing inside a stack while it runs (`import debug;`), kept apart from the drawing library so its names never
// fight. In the shader IDE a call reports to OUTPUT, linked back to its line; everywhere else it compiles to nothing.
//
//     print("round {} found {}", book.round, found);   // from any pass, or shade, of a stack with a graph()
//     if (i == 17) print("cell {}", steps[i]);       // keep it to the threads you care about
//     check(at < CELLS, "cell {} is past the grid", at); // a problem on its line while any thread fails it
//
// A check counts the threads failing it each frame and keeps the first one's values: one problem per check, never a
// flood.
// Each `{}` takes the next value; values left over follow at the end. Up to four values: float, int, uint or bool,
// alone or as vectors of 2 to 4. A frame keeps its first 256 prints; OUTPUT says how many more there were.
// Slang/DebugNodes.cs rewrites the calls: nothing here is for a stack to call by these names.
module debug;

import xanadu.stage;

/// One value of a print: its kind (bits 0-1: 0 float, 1 int, 2 uint, 3 bool), its parts less one (bits 2-3), and its bits.
/// @hidden
public struct DebugArg
{
    public uint desc;
    public uint4 bits;
};

/// @hidden
public DebugArg debugArg(float v) { DebugArg a = { 0u, uint4(asuint(v), 0, 0, 0) }; return a; }
/// @hidden
public DebugArg debugArg(float2 v) { DebugArg a = { 4u, uint4(asuint(v), 0, 0) }; return a; }
/// @hidden
public DebugArg debugArg(float3 v) { DebugArg a = { 8u, uint4(asuint(v), 0) }; return a; }
/// @hidden
public DebugArg debugArg(float4 v) { DebugArg a = { 12u, asuint(v) }; return a; }
/// @hidden
public DebugArg debugArg(int v) { DebugArg a = { 1u, uint4(asuint(v), 0, 0, 0) }; return a; }
/// @hidden
public DebugArg debugArg(int2 v) { DebugArg a = { 5u, uint4(asuint(v), 0, 0) }; return a; }
/// @hidden
public DebugArg debugArg(int3 v) { DebugArg a = { 9u, uint4(asuint(v), 0) }; return a; }
/// @hidden
public DebugArg debugArg(int4 v) { DebugArg a = { 13u, asuint(v) }; return a; }
/// @hidden
public DebugArg debugArg(uint v) { DebugArg a = { 2u, uint4(v, 0, 0, 0) }; return a; }
/// @hidden
public DebugArg debugArg(uint2 v) { DebugArg a = { 6u, uint4(v, 0, 0) }; return a; }
/// @hidden
public DebugArg debugArg(uint3 v) { DebugArg a = { 10u, uint4(v, 0) }; return a; }
/// @hidden
public DebugArg debugArg(uint4 v) { DebugArg a = { 14u, v }; return a; }
/// @hidden
public DebugArg debugArg(bool v) { DebugArg a = { 3u, uint4(v ? 1u : 0u, 0, 0, 0) }; return a; }

/// Where a print stands in the ring: the slot claimed, or ~0 when the frame's ring is full (counted still).
/// @hidden
public static const uint DEBUG_HEAD = 4;
/// @hidden
public static const uint DEBUG_STRIDE = 18;
/// @hidden
public static const uint DEBUG_PRINTS = 256;

/// @hidden
uint debugClaim(List<uint> ring)
{
    uint at;
    InterlockedAdd(ring[0], 1u, at);
    return at < DEBUG_PRINTS ? DEBUG_HEAD + at * DEBUG_STRIDE : ~0u;
}

/// @hidden
void debugPut(List<uint> ring, uint at, uint k, DebugArg a)
{
    ring[at + 1] |= (a.desc | 16u) << (k * 8u);
    for (uint c = 0; c < 4; c++)
        ring[at + 2 + k * 4 + c] = a.bits[c];
}

/// @hidden
uint debugOpen(List<uint> ring, uint site)
{
    uint at = debugClaim(ring);
    if (at != ~0u)
    {
        ring[at] = site;
        ring[at + 1] = 0u;
    }
    return at;
}

/// @hidden
public void debugPrint(List<uint> ring, uint site) { debugOpen(ring, site); }
/// @hidden
public void debugPrint(List<uint> ring, uint site, DebugArg a)
{
    uint at = debugOpen(ring, site);
    if (at != ~0u) debugPut(ring, at, 0, a);
}
/// @hidden
public void debugPrint(List<uint> ring, uint site, DebugArg a, DebugArg b)
{
    uint at = debugOpen(ring, site);
    if (at == ~0u) return;
    debugPut(ring, at, 0, a);
    debugPut(ring, at, 1, b);
}
/// @hidden
public void debugPrint(List<uint> ring, uint site, DebugArg a, DebugArg b, DebugArg c)
{
    uint at = debugOpen(ring, site);
    if (at == ~0u) return;
    debugPut(ring, at, 0, a);
    debugPut(ring, at, 1, b);
    debugPut(ring, at, 2, c);
}
/// @hidden
public void debugPrint(List<uint> ring, uint site, DebugArg a, DebugArg b, DebugArg c, DebugArg d)
{
    uint at = debugOpen(ring, site);
    if (at == ~0u) return;
    debugPut(ring, at, 0, a);
    debugPut(ring, at, 1, b);
    debugPut(ring, at, 2, c);
    debugPut(ring, at, 3, d);
}

/// Counts a failing thread in the check's slot at `at`; the first of a frame leaves its values.
/// @hidden
uint debugFail(List<uint> checks, uint at, bool ok)
{
    if (ok)
        return 0u;
    uint before;
    InterlockedAdd(checks[at], 1u, before);
    if (before == 0u)
        checks[at + 1] = 0u;
    return before == 0u ? 1u : 0u;
}

/// @hidden
public void debugCheck(List<uint> checks, uint at, bool ok) { debugFail(checks, at, ok); }
/// @hidden
public void debugCheck(List<uint> checks, uint at, bool ok, DebugArg a)
{
    if (debugFail(checks, at, ok) == 0u) return;
    debugPut(checks, at, 0, a);
}
/// @hidden
public void debugCheck(List<uint> checks, uint at, bool ok, DebugArg a, DebugArg b)
{
    if (debugFail(checks, at, ok) == 0u) return;
    debugPut(checks, at, 0, a);
    debugPut(checks, at, 1, b);
}
/// @hidden
public void debugCheck(List<uint> checks, uint at, bool ok, DebugArg a, DebugArg b, DebugArg c)
{
    if (debugFail(checks, at, ok) == 0u) return;
    debugPut(checks, at, 0, a);
    debugPut(checks, at, 1, b);
    debugPut(checks, at, 2, c);
}
/// @hidden
public void debugCheck(List<uint> checks, uint at, bool ok, DebugArg a, DebugArg b, DebugArg c, DebugArg d)
{
    if (debugFail(checks, at, ok) == 0u) return;
    debugPut(checks, at, 0, a);
    debugPut(checks, at, 1, b);
    debugPut(checks, at, 2, c);
    debugPut(checks, at, 3, d);
}

/// What a debug call becomes outside the IDE: nothing.
/// @hidden
public void debugSkip() {}

