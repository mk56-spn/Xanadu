using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Indexes in a frame list on the GPU (Docs/xslang/frame-lists.md §8.1): a lookup sees what the calls before it did.</summary>
[TestFixture]
public sealed class FrameIndexGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // Every way an index changes, each read in the same frame: spawned, written in place, through a helper, removed, deleted.
    private const string Source = """
        indexed component Lane { uint index; }
        link component Holder { Entity of; }
        tag Moved;
        singleton Probe {
            uint start; uint spawned; uint counted; uint written; uint added; uint removed; uint deleted; uint held; uint loose; uint again; uint gated;
        }

        void Start() { Make(); Begin(); }
        void Frame()
        {
            if (Probe.again == 0u) { Make(); SeeSpawned(); SeeCounted(); Shift(); SeeWritten(); Change(); SeeAdded(); Drop(); SeeRemoved(); Cut(); SeeDeleted(); Hold(); SeeHeld(); Free(); SeeLoose(); }
            if (inLane(3u) == 0u) Gated();
            Last();
        }

        uint inLane(uint lane) { return indexCount<Lane>(lane); }
        void move(Entity e, uint lane) { cmd.Add(e, Lane(lane), Moved); }

        [Threads(600)] void Make(uint i) { cmd.Spawn(Lane(i % 4u)); }
        void Begin() { Probe.start = inLane(1u); }
        [Where(Lane == 1u)] void SeeSpawned(in Lane l) { Probe.spawned++; }
        [Threads(indexCount<Lane>(2u))] void SeeCounted(uint i) { Probe.counted++; }
        void Shift(ref Lane l) { if (l.index == 1u) l.index = 2u; }
        void SeeWritten() { Probe.written = inLane(1u) * 1000u + inLane(2u); }
        void Change(Entity e, in Lane l) { if (l.index == 0u) move(e, 1u); }
        [Where(Lane == 1u)] void SeeAdded(in Lane l, Moved) { Probe.added++; }
        void Drop(Entity e, Moved) { cmd.Remove(e, Lane); }
        void SeeRemoved() { Probe.removed = inLane(1u); }
        void Cut(Entity e, in Lane l) { if (l.index == 3u) cmd.Delete(e); }
        void SeeDeleted() { Probe.deleted = inLane(3u) * 1000u + inLane(2u); }
        void Hold(Entity e, in Lane l, !Holder) { Entity first = indexEntity<Lane>(2u, 0u); if (first.id != e.id) cmd.Add(e, Holder(first)); }
        void SeeHeld() { Probe.held = incomingCount<Holder>(indexEntity<Lane>(2u, 0u)); }
        void Free() { cmd.Delete(indexEntity<Lane>(2u, 0u)); }
        void SeeLoose(in Lane l, !Holder) { Probe.loose++; }
        void Gated() { Probe.gated++; }
        void Last() { Probe.again = 1u; }
        """;

    [Test]
    public void ALookupSeesWhatTheCallsBeforeItDid()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("index.xs", Source)]);
        // 300 a lane: half from Start, half from the frame. The second frame changes nothing.
        Assert.That(FrameProbe.Run(plan, frames: 2), Is.EqualTo(new uint[] { 150, 300, 300, 600, 300, 0, 600, 599, 599, 1, 2 }));
    }

    [Test]
    public void ASingletonsPartsAreInTheIndexesFromTheStart()
    {
        const string source = """
            indexed component Lane { uint index; }
            component Size { uint a; uint b = 7; }
            tag Marked;
            uint twice(uint of) { return 2u * of; }
            singleton Probe { uint lane; uint size; uint marked; uint plain; uint last = 9; }
            singleton First { Lane(3u); Size(twice(4u)); Marked; }
            singleton Second { Size; Lane(3u); }
            void Start() { Look(); }
            void Look() { Probe.lane = indexCount<Lane>(3u); }
            void Frame() { See(); }
            void See(Entity e, in Size s, Marked) { Probe.size = 10u * s.a + s.b; Probe.marked += e.id == First.id ? 1u : 100u; Probe.plain = get<Size>(Second).b; }
            """;
        Assert.That(FrameProbe.Run(SpineBackend.CompileFrames([("index.xs", source)]), frames: 1), Is.EqualTo(new uint[] { 2, 87, 1, 7, 9 }));
    }

    [Test]
    public void AnIndexIsBuiltOnlyWhereItMayHaveChanged()
    {
        const string source = """
            indexed component Lane { uint index; }
            singleton Probe { uint a; uint b; uint c; }
            void Frame() { One(); Two(); Count(); Make(); Three(); }
            void One() { Probe.a = indexCount<Lane>(1u); }
            void Two() { Probe.b = indexCount<Lane>(1u); }
            void Count(in Lane l) { Probe.c++; }
            void Make() { cmd.Spawn(Lane(1u)); }
            void Three() { Probe.c = indexCount<Lane>(1u); }
            """;
        SpinePlan plan = SpineBackend.CompileFrames([("index.xs", source)]);
        Assert.That(plan.Doll1Steps.Count(s => s.Name == SpineIndex.BuildStep("Lane") || s.Name == SpineIndex.BuildStep("Lane", 1)), Is.EqualTo(2));
        Assert.That(plan.Doll1Steps.Any(s => s.Name == SpineIndex.BuildStep("Lane", 2)), Is.False);
    }

    [Test]
    public void ALooksIndexIsBuiltAfterTheLastCall()
    {
        const string source = """
            indexed component Lane { uint index; }
            prefab Bar { DrawRect(float4(0, 0, 4, 1)); DrawOrder(0); }
            singleton Probe { uint a; }
            void Frame() { See(); Make(); }
            void See() { Probe.a = indexCount<Lane>(1u); }
            void Make() { cmd.Spawn(Lane(1u)); }
            colour BarLook(Bar, Pixel px) { return float4(float(indexCount<Lane>(1u)), 0.0, 0.0, 1.0); }
            """;
        string[] steps = [.. SpineBackend.CompileFrames([("index.xs", source)]).Doll1Steps.Select(s => s.Name)];
        int make = System.Array.FindIndex(steps, s => s.StartsWith("Make__"));
        Assert.That(System.Array.IndexOf(steps, SpineIndex.BuildStep("Lane")), Is.InRange(0, make));
        Assert.That(System.Array.IndexOf(steps, SpineIndex.BuildStep("Lane", 1)), Is.GreaterThan(make));
    }
}
