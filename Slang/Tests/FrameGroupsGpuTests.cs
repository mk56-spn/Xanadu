using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A frame list's <c>[Groups]</c> system on the GPU, its threads sharing memory and waiting for each other, and what a
/// part of a prefab is made with (Docs/xslang/frame-lists.md §5.1): names its module reaches through an alias, and the
/// declared defaults of the fields not given.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class FrameGroupsGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // Each group counts its threads together, then every thread reads the count and the one before it wrote.
    private const string Groups = """
        singleton Probe { uint threads; uint agreed; uint groups; uint sum; }
        pool Buffer seen[1] { type: uint, rows: 4 };
        void Frame() { Share(); Read(); }

        [Groups(3, 64)]
        void Share(uint group, uint thread, Probe p)
        {
            groupshared uint counted;
            groupshared uint slots[64];
            if (thread == 0u) counted = 0u;
            GroupMemoryBarrierWithGroupSync();
            uint was;
            InterlockedAdd(counted, 1u, was);
            slots[thread] = thread * (group + 1u);
            GroupMemoryBarrierWithGroupSync();
            p.threads++;
            if (counted == 64u && slots[(thread + 1u) & 63u] == ((thread + 1u) & 63u) * (group + 1u)) p.agreed++;
            if (thread == 0u) InterlockedAdd(seen.slot(0u)[group], group + 5u, was);
        }

        void Read(Probe p) { for (uint i = 0u; i < 3u; i++) { p.sum = p.sum * 10u + seen.slot(0u)[i]; p.groups++; } }
        """;

    [Test]
    public void AGroupsThreadsShareMemoryAndWait() =>
        Assert.That(FrameProbe.Run(SpineBackend.CompileFrames([("groups.xs", Groups)]), frames: 1), Is.EqualTo(new uint[] { 192, 192, 3, 567 }));

    private const string Library = """
        module lib.parts;
        public const uint Wide = 7u;
        public component Shape { uint way = 1u; float gap = 2.0; float across = 3.0; }
        public component Bare { uint left = 9u; }
        public prefab Base { Shape(Wide); Bare; }
        """;

    private const string World = """
        module world.main;
        using lib.parts as parts;
        tag One;
        tag Two;
        prefab Named : parts.Base { parts.Shape(gap: 5.0); One; }
        singleton Placed : parts.Base { parts.Shape(parts.Wide, 6.0); Two; }
        singleton Probe { uint base; uint bare; uint named; uint placed; uint added; }
        void Start() { Make(); }
        void Frame() { SeeBase(); SeeNamed(); SeeAdded(); SeePlaced(); }
        void Make(Probe p) { cmd.Spawn(parts.Base); cmd.Spawn(Named); cmd.Spawn(parts.Shape(across: 8.0)); }
        uint all(parts.Shape s) { return s.way * 100u + uint(s.gap) * 10u + uint(s.across); }
        void SeeBase(in parts.Shape s, in parts.Bare b, !One, !Two, Probe p) { p.base += all(s); p.bare += b.left; }
        void SeeNamed(in parts.Shape s, One, Probe p) { p.named += all(s); }
        void SeeAdded(in parts.Shape s, !One, !parts.Bare, Probe p) { p.added += all(s); }
        void SeePlaced(Placed s, Probe p) { p.placed = s.way * 100u + uint(s.gap) * 10u + uint(s.across); }
        """;

    [Test]
    public void APrefabsPartKeepsItsTypesDefaults()
    {
        uint[] probe = FrameProbe.Run(SpineBackend.CompileFrames([("world/main.xs", World), ("lib/parts.xs", Library)]), frames: 1);
        Assert.That(probe, Is.EqualTo(new uint[] { 723, 9, 153, 763, 128 }));
    }
}
