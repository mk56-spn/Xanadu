using System;
using System.Diagnostics;

namespace Xanadu.Slang.Spine;

// TEMPORARY timing probe (remove before finishing).
internal static class SpineProbe
{
    public static readonly bool On = Environment.GetEnvironmentVariable("XANADU_SPINE_TIMES") == "1";
    private static long _t = Stopwatch.GetTimestamp();
    public static void Start() => _t = Stopwatch.GetTimestamp();
    public static void Mark(string what)
    {
        if (!On) return;
        long now = Stopwatch.GetTimestamp();
        Console.Error.WriteLine($"  [{what}] {Stopwatch.GetElapsedTime(_t, now).TotalMilliseconds:F0} ms");
        _t = now;
    }
    public static void Note(string s) { if (On) Console.Error.WriteLine("    " + s); }
}
