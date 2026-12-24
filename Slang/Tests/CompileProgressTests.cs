using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>What a compile says of itself, and that one stopped, stuck or failed never takes the next one with it.</summary>
[TestFixture]
[NonParallelizable]
public sealed class CompileProgressTests
{
    private TimeSpan _stuckAfter;

    [SetUp]
    public void Keep() => _stuckAfter = CompileLimits.StuckAfter;

    [TearDown]
    public void PutBack() => CompileLimits.StuckAfter = _stuckAfter;

    [Test]
    public void AStepCountsItsPartsAndNamesTheLast()
    {
        var progress = new CompileProgress();
        progress.Begin("Compiling", ["a", "b", "c", "d", "e"]);
        progress.Done("b");
        Assert.That(progress.Doing, Is.EqualTo("Compiling, 1 of 5"));
        progress.Done("a");
        Assert.That(progress.Doing, Is.EqualTo("Compiling, 2 of 5: c"));
    }

    [Test]
    public void OneWaitingForAnotherSaysWhatThatOneSays()
    {
        using var begun = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        var once = new CompileOnce<int>(() =>
        {
            CompileProgress.Current!.Begin("Slow");
            begun.Set();
            go.Wait();
            return 7;
        });
        Task<int> first = Task.Run(once.Get);
        begun.Wait();
        var second = new CompileProgress();
        Task<int> waits = Task.Run(() => second.Run(once.Get));
        Assert.That(() => second.Doing, Is.EqualTo("Slow").After(2000, 5));
        go.Set();
        Assert.That((first.Result, waits.Result), Is.EqualTo((7, 7)));
        Assert.That(second.Doing, Is.EqualTo("Reading the code"), "its own again");
    }

    [Test]
    public void OneStoppedIsMadeAgainForWhoeverStillWantsIt()
    {
        using var begun = new ManualResetEventSlim();
        CompileOnce<string>? kept = null;
        object turn = new();
        int made = 0;
        string Get()
        {
            return CompileOnce<string>.Get(() =>
            {
                lock (turn)
                    return kept is { Dead: false } ? kept : kept = new CompileOnce<string>(() =>
                    {
                        if (Interlocked.Increment(ref made) > 1)
                            return "made";
                        begun.Set();
                        CompileProgress.Current!.Stop.WaitHandle.WaitOne();
                        CompileProgress.Current.Begin("Next");
                        return "went on though stopped";
                    });
            }, failed => { lock (turn) if (kept == failed) kept = null; });
        }

        CompileProgress stopped = new(), wants = new();
        Task<string> first = Task.Run(() => stopped.Run(Get));
        begun.Wait();
        Task<string> second = Task.Run(() => wants.Run(Get));
        Thread.Sleep(30);
        stopped.Cancel();
        Assert.That(second.Result, Is.EqualTo("made"));
        Assert.That(() => first.GetAwaiter().GetResult(), Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public void OneThatHangsIsNobodysToWaitFor()
    {
        CompileLimits.StuckAfter = TimeSpan.FromMilliseconds(100);
        using var never = new ManualResetEventSlim();
        var hangs = new CompileOnce<int>(() => { never.Wait(); return 0; });
        Task<int> waits = Task.Run(hangs.Get);
        Assert.That(hangs.Dead, Is.False);
        Assert.That(() => hangs.Dead, Is.True.After(2000, 10));
        never.Set();
        waits.Wait();
        Assert.That(hangs.Dead, Is.False, "it came through after all");
    }

    [Test]
    public void AStoppedCompileOfAWorldLeavesTheNextOneWhole()
    {
        SpineBackend.LibraryPath = ShippedLibrary.Path;
        // A number no other run has, so nothing of it is kept from one.
        string source = $"module stops;\nsingleton Probe {{ uint a; }}\nvoid Count() {{ Probe.a = {Environment.TickCount64 & 0xFFFFFF}u; }}\nvoid Frame() {{ Count(); }}\n";
        SpinePlan Compile() => SpineBackend.CompileFrames([("stops.xs", source)]);
        var stopped = new CompileProgress();
        stopped.Cancel();
        Assert.That(() => stopped.Run(Compile), Throws.InstanceOf<OperationCanceledException>());
        Assert.That(new CompileProgress().Run(Compile).Doll1Steps, Is.Not.Empty);
    }
}
