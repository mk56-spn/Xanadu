using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using XSlang;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A plain loop of spawns run as threads (Docs/xslang/frame-lists.md §5.5) makes the entities, ids and all, that one
/// thread makes: out of ids never used, out of ones given back, and out of both.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpawnLoopGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    /// <param name="serial">What a round also does, to keep the loop one thread's.</param>
    private static string Source(string serial) => $$"""
        const uint Many = 300u;
        component Slot { uint index; }
        component Again { uint index; }
        component Kid { Entity parent; uint index; }
        singleton Work { uint done; uint serial; }
        singleton Probe { uint first[300]; uint again[600]; uint made; uint kids; }

        void Start() { for (uint i = 0u; i < Many; i++) { cmd.Spawn(Slot(i)); {{serial}} } }
        void Frame()
        {
            if (Work.done == 0u) { See(); Drop(); More(); SeeMore(); SeeKids(); }
            if (Work.done == 9u) More();
            Done();
        }
        void See(Entity e, in Slot s) { Probe.first[s.index] = e.id; }
        void Drop(Entity e, in Slot s) { if (s.index == 17u) cmd.Delete(e); }
        void More()
        {
            uint shift = 1u;
            for (uint i = 0u; i < Many; i++) {
                Entity e = cmd.Spawn(Again(i + shift));
                cmd.SpawnChild(e, Kid(e, i));
                {{serial}}
            }
        }
        void SeeMore(Entity e, in Again a) { Probe.again[a.index - 1u] = e.id; Probe.made++; }
        void SeeKids(Entity e, in Kid k) { Probe.kids += parentOf(e).id == k.parent.id ? 1u : 0u; Probe.again[300u + k.index] = e.id; }
        void Done() { Work.done = 1u; }
        """;

    private static uint[] Run(string serial) => FrameProbe.Run(SpineBackend.CompileFrames([("loop.xs", Source(serial))]), frames: 3);

    /// <summary>How many loops of the source run as threads.</summary>
    private static int Threaded(string serial) => FrameCompiler.CompileFrontEnd([("loop.xs", Source(serial))], []).Ir!.Doll1Systems
        .Count(s => s.Domain is IndexDomain);

    [Test]
    public void ThreadsMakeWhatTheLoopWould()
    {
        uint[] threads = Run(""), loop = Run("Work.serial += 1u;");

        Assert.That((Threaded(""), Threaded("Work.serial += 1u;")), Is.EqualTo((3, 0)), "Start, and More from both its calls");
        Assert.That(threads, Is.EqualTo(loop), "every entity has the id the loop gives it");
        Assert.That(threads.Take(300).Distinct().Count(), Is.EqualTo(300));
        Assert.That(threads[300], Is.EqualTo(threads[17]), "the id given back is the first used again");
        Assert.That((threads[900], threads[901]), Is.EqualTo((300u, 300u)), "all made, each child on its own parent");
    }
}
