using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// What code reads of the world on the GPU (Docs/xslang/frame-lists.md §5.3–§5.4): <c>Count&lt;T&gt;()</c> in a system,
/// a helper and a thread count, and a <c>min</c> or <c>max</c> of other values assigned to a field from many threads.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class FrameCountGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Source = """
        component Health { uint hp; }
        tag Hurt;
        prefab Body { Health; }
        singleton Probe { uint bodies; uint hurt; uint helper; uint threads; uint Count; uint least; uint most; }
        void Start() { Make(); }
        void Frame() { Read(); Thread(); Bound(); }
        [Threads(5)] void Make(uint i) { if (i < 2u) cmd.Spawn(Body, Hurt); else cmd.Spawn(Body); }
        uint twice() { return 2u * Count<Body>(); }
        void Read()
        {
            Probe.bodies = Count<Health>();
            Probe.hurt = Count<Hurt>();
            Probe.helper = twice();
            uint Count = 3u;
            if (Count < Probe.bodies) Probe.Count = Count;
        }
        [Threads(twice())] void Thread(uint i) { Probe.threads++; }
        [Threads(4)] void Bound(uint i)
        {
            if (i == 0u)
            {
                Probe.least = min(7u, 9u);
                Probe.most = max(2u, 8u);
            }
        }
        """;

    [Test]
    public void CodeCountsEntitiesAndAssignsBounds() =>
        Assert.That(FrameProbe.Run(SpineBackend.CompileFrames([("count.xs", Source)]), frames: 1), Is.EqualTo(new uint[] { 5, 2, 10, 10, 3, 7, 8 }));
}
