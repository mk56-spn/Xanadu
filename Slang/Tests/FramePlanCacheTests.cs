using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Frame-list plans are cached on disk by <see cref="SpinePlanCache"/> (Docs/xslang/frame-lists.md §3): a warm compile
/// loads the cached plan and runs identically on the GPU, while different <c>watch</c>, <c>fuse</c> or source inputs
/// miss and store their own entries.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class FramePlanCacheTests
{
    private string _cache = "";
    private string? _previousCache;

    [SetUp]
    public void FreshCache()
    {
        SpineBackend.LibraryPath = ShippedLibrary.Path;
        _previousCache = SlangShaders.CacheFolder;
        _cache = Path.Combine(Path.GetTempPath(), "xanadu-frame-plan-cache-" + Guid.NewGuid().ToString("N"));
        SlangShaders.CacheFolder = _cache;
    }

    [TearDown]
    public void DropTheCache()
    {
        SlangShaders.CacheFolder = _previousCache;
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }

    private const string Source = """
        singleton Probe { uint starts; uint frames; uint seeded = 7; }
        [Scratch] singleton Work { uint last; }

        void Start() { Probe.starts++; }
        void Frame() { Tick(); }
        void Tick() { Probe.frames++; Work.last = Probe.frames; }
        """;

    private string[] CachedPlans()
    {
        string folder = Path.Combine(_cache, "spine_plans");
        return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.bin") : [];
    }

    [Test]
    public void CachedPlanRoundTripsAndRunsOnTheGpu()
    {
        SpinePlan cold = SpineBackend.CompileFrames([("cache_test.xs", Source)]);
        string[] afterCold = CachedPlans();
        Assert.That(afterCold, Has.Length.EqualTo(1), "cold compile writes one plan cache entry");
        DateTime written = File.GetLastWriteTimeUtc(afterCold[0]);

        SpinePlan warm = SpineBackend.CompileFrames([("cache_test.xs", Source)]);
        Assert.That(CachedPlans(), Is.EqualTo(afterCold));
        Assert.That(File.GetLastWriteTimeUtc(afterCold[0]), Is.EqualTo(written), "warm compile loads the existing file without rewriting it");

        Assert.That(warm.Doll1Steps.Select(s => (s.Name, s.Path, s.Start?.Module)), Is.EqualTo(cold.Doll1Steps.Select(s => (s.Name, s.Path, s.Start?.Module))));
        Assert.That(warm.Buffers.Select(b => (b.Name, b.Scratch)), Is.EqualTo(cold.Buffers.Select(b => (b.Name, b.Scratch))));
        Assert.That(warm.Modules, Is.EqualTo(cold.Modules));

        uint[] probe = FrameProbe.Run(warm, frames: 3, reloadAfter: 2);
        Assert.That(probe[..3], Is.EqualTo([1u, 3u, 7u]));
    }

    [Test]
    public void WatchAndSourceChangeMissTheCache()
    {
        SpineBackend.CompileFrames([("cache_test.xs", Source)], watch: false);
        Assert.That(CachedPlans(), Has.Length.EqualTo(1));

        SpineBackend.CompileFrames([("cache_test.xs", Source)], watch: true);
        Assert.That(CachedPlans(), Has.Length.EqualTo(2), "watch mode has its own cache key");

        SpineBackend.CompileFrames([("cache_test.xs", Source.Replace("= 7", "= 9"))], watch: false);
        Assert.That(CachedPlans(), Has.Length.EqualTo(3), "source edits invalidate the cache key");
    }

    [Test]
    public void KeyPathSeparatesFrameListAndOldSyntaxPrograms()
    {
        (string, string)[] files = [("same.xs", "component Pos { float2 at; }")];
        string? oldKey = SpinePlanCache.KeyPath(files, libraryPath: null, guardLoops: false, fuse: false, frames: false);
        string? frameKey = SpinePlanCache.KeyPath(files, libraryPath: null, guardLoops: false, fuse: false, frames: true);

        Assert.That(oldKey, Is.Not.Null);
        Assert.That(frameKey, Is.Not.Null);
        Assert.That(frameKey, Is.Not.EqualTo(oldKey));
    }
}
