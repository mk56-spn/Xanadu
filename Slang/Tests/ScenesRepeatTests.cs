using System;
using System.IO;
using System.Linq;
using System.Numerics;
using MoonWorks.Input;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Measures whether a scene of the user's plays the same each time (Docs/xslang/frame-lists.md §7.1), by hand:
/// <c>XANADU_SCENE=learn.physics dotnet test Slang/Tests --filter FullyQualifiedName~ScenesRepeat</c>.
/// <c>XANADU_SCENE_RUNS</c> says how often each way of running it is tried, <c>XANADU_SCENE_SECONDS</c> how long.
/// </summary>
[TestFixture, Explicit]
public sealed class ScenesRepeatTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void ASceneIsTheSameEachTime()
    {
        string scene = Environment.GetEnvironmentVariable("XANADU_SCENE") ?? "learn.physics";
        int runs = int.Parse(Environment.GetEnvironmentVariable("XANADU_SCENE_RUNS") ?? "3");
        double seconds = double.Parse(Environment.GetEnvironmentVariable("XANADU_SCENE_SECONDS") ?? "4");
        int often = int.Parse(Environment.GetEnvironmentVariable("XANADU_SCENE_SAMPLES") ?? "1"); // a second, up to 4
        double from = double.Parse(Environment.GetEnvironmentVariable("XANADU_SCENE_FROM") ?? "0");
        string spine = Path.Combine(ShippedLibrary.Path, "..", "Spine");
        string probe = Environment.GetEnvironmentVariable("XANADU_SCENE_ROOT") ?? spine;
        SpinePipelineCache.Root = Path.Combine(ShippedLibrary.RunCache, "pipelines");
        SpinePlan plan = SpineModules.CompileFrames(scene, probe);
        // A crate is grabbed and thrown, and a ball is thrown twice.
        TimedInput[] input =
        [
            At(0.3103, InputChange.Move, 0, 150, 980), At(0.7001, InputChange.Down, 0, 150, 980),
            .. Enumerable.Range(1, 40).Select(i => At(0.7001 + 0.00713 * i, InputChange.Move, 0, 150 + 9 * i, 980 - 12 * i)),
            At(1.0211, InputChange.Up, 0, 510, 500), Key(1.2507, InputChange.Down), Key(1.3307, InputChange.Up), Key(2.0003, InputChange.Down), Key(2.0411, InputChange.Up),
        ];
        double[] samples = [.. Enumerable.Range(1, (int)seconds * often).Select(s => s / (double)often).Where(s => s >= from)];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        WorldRuns.Seen first = WorldRuns.Run(plan, WorldRuns.Even(240, seconds), samples, input);
        TestContext.Progress.WriteLine($"{clock.Elapsed.TotalSeconds:0}s 240 fps, the first");
        string only = Environment.GetEnvironmentVariable("XANADU_SCENE_ONLY") ?? "";
        void Try(string how, double[] ends, int late = 2, int copies = 1)
        {
            if (only.Length > 0 && !$",{only},".Contains($",{how},"))
                return;
            int same = 0, tried = 0;
            string? difference = null;
            for (int r = 0; r < runs; r++)
                foreach (WorldRuns.Seen seen in WorldRuns.Together(plan, copies, ends, samples, input, late))
                {
                    tried++;
                    if (first.Differs(seen) is not { } differs) { same++; continue; }
                    if (difference is null) TestContext.Progress.WriteLine($"{clock.Elapsed.TotalSeconds:0}s {how}, try {tried} is not the same; {differs}");
                    difference ??= differs;
                }
            TestContext.Progress.WriteLine($"{clock.Elapsed.TotalSeconds:0}s {how}: {same} of {tried} the same{(difference is null ? "" : $"; {difference}")}");
        }
        Try("240 fps", WorldRuns.Even(240, seconds));
        Try("240 fps, 3 in flight", WorldRuns.Even(240, seconds), late: 3);
        Try("60 fps", WorldRuns.Even(60, seconds));
        Try("30 fps", WorldRuns.Even(30, seconds));
        Try("uneven", WorldRuns.Uneven(1, seconds), late: 2);
        Try("stalls", WorldRuns.Uneven(2, seconds, 0.4), late: 2);
        Try("3 copies", WorldRuns.Even(60, seconds), copies: 3);
    }

    private static TimedInput At(double seconds, InputChange change, int button, float x, float y) =>
        new(InputDevice.Mouse, change, button, WorldRuns.Ticks(seconds), new Vector2(x, y));

    private static TimedInput Key(double seconds, InputChange change) => new(InputDevice.Keyboard, change, 44, WorldRuns.Ticks(seconds), new Vector2(510, 500));
}
