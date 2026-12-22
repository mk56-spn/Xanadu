using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// An entity spawned with all it is made of as one command (<see cref="SpineWholeSpawn"/>): each component has its own value
/// whatever order they are written in, and what the same call does to the entity after the spawn still comes after it.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class WholeSpawnGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void WhatComesAfterASpawnComesAfterIt()
    {
        uint[] seen = FrameProbe.Run(SpineBackend.CompileFrames([("whole.xs", """
            component First { uint a; }
            component Wide { float4 v; uint tail; uint more = 7; }
            component Last { uint z; }
            tag Marked;
            tag Bare;
            prefab Made { Last(9); Wide; Marked; First; }
            singleton Work { uint done; }
            singleton Probe { uint rows[64]; uint bare; uint made; }

            void Start()
            {
                Entity all = cmd.Spawn(Made, Wide(float4(1, 2, 3, 4), 5), First(11));
                Entity changed = cmd.Spawn(Made, First(12));
                cmd.Add(changed, Last(20));
                cmd.Remove(changed, Wide);
                Entity gone = cmd.Spawn(Made, First(13));
                cmd.Delete(gone);
                for (uint i = 0u; i < 3u; i++) if (i == 1u) cmd.Spawn(Last(30 + i), First(14));
                cmd.Spawn(Bare);
            }
            void Frame() { if (Work.done == 0u) { See(); SeeWide(); SeeMarked(); SeeBare(); } Done(); }
            void See(in First f, in Last l) { Probe.rows[f.a] = l.z; Probe.made++; }
            void SeeWide(in First f, in Wide w) { Probe.rows[16u + f.a] = uint(w.v.x + 10 * w.v.w) + 100u * w.tail + 1000u * w.more; }
            void SeeMarked(in First f, Marked) { Probe.rows[32u + f.a] = 1u; }
            void SeeBare(Entity e, Bare) { Probe.bare++; }
            void Done() { Work.done = 1u; }
            """)]), frames: 3);

        Assert.That(seen.Skip(11).Take(4), Is.EqualTo(new uint[] { 9, 20, 0, 31 }), "Last: the prefab's, the one added after, none, its own");
        Assert.That(seen.Skip(27).Take(4), Is.EqualTo(new uint[] { 7541, 0, 0, 0 }), "Wide: as written and its default; taken off again; none");
        Assert.That(seen.Skip(43).Take(4), Is.EqualTo(new uint[] { 1, 1, 0, 0 }), "Marked, by the prefab");
        Assert.That((seen[64], seen[65]), Is.EqualTo((1u, 3u)), "an entity of only a tag; one deleted as it was made is none");
    }
}
