using System;
using System.Linq;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Serialisation.Scenes;
using Xanadu.Spine;
using Xanadu.Slang.Spine;
using static Xanadu.Slang.Tests.SpineSceneTestHost;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Scenes at scale on the GPU (Docs/xslang/spine.md §9.4i): 100,000 entities with a component save in chunked outbox
/// responses (more than one 8,192-word response) and load back in chunks across frames with the same values and count.
/// </summary>
[TestFixture]
public sealed class SpineSceneScaleGpuTests
{
    private const int Entities = 100_000;
    private const int PerFrame = 1_000;
    private const int SeedFrames = Entities / PerFrame;

    private const string SourceSave = """
        indexed component SceneId { uint scene; }
        [Saved] component Small { uint v; }
        system spawn_batch once {
            if (frameIndex >= 100u) return;
            for (uint i = 0u; i < 1000u; i++) {
                let e = spawn;
                add SceneId(scene: 1u) to e;
                add Small(v: i) to e;
            }
        }
        """;

    private const string SourceLoad = """
        indexed component SceneId { uint scene; }
        [Saved] component Small { uint v; }
        outbox uint totals[2];
        system stats once {
            list uint sums[2];
        }
        system reset once {
            stats.sums[0] = 0u;
            stats.sums[1] = 0u;
        }
        system count each entity e (in Small s, in SceneId sc) {
            uint was;
            InterlockedAdd(stats.sums[0], 1u, was);
            InterlockedAdd(stats.sums[1], s.v, was);
        }
        system dump once {
            totals[0] = stats.sums[0];
            totals[1] = stats.sums[1];
        }
        """;

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void HundredThousandEntitiesRoundTripInChunks()
    {
        SpinePlan planSave = SpineBackend.Compile([("save.xs", SourceSave)]);
        SpinePlan planLoad = SpineBackend.Compile([("load.xs", SourceLoad)]);
        uint expectedSum = (uint)((Entities / 1000) * (999 * 1000 / 2));
        var totalsId = new OutboxId<uint>("totals");

        (int Chunks, long Words, uint Count, uint FirstV, uint LastV, uint LoadedCount, uint LoadedSum, int LoadFrames) = GpuSpine.Require().Run([planSave, planLoad], device =>
        {
            using Texture target = Target(device);
            int chunks;
            long wordsCount;
            uint count, firstV, lastV;
            using (ISpineWorld worldSave = SpineWorlds.Create(device))
            {
                worldSave.Load(planSave);
                long run = 0;
                for (int f = 0; f < SeedFrames + 1; f++) Frame(device, worldSave, target, ref run);
                (uint[]? words, SpineScene.Response? error, int made) = Save(device, worldSave, target, ref run, 1u, 1u);
                Assert.That(error, Is.Null, error is { } e ? SpineScene.Describe(e) : "");
                wordsCount = words!.Length;
                chunks = made;
                SceneDocument doc = SceneBinary.ReadWords(words);
                count = (uint)doc.Entities.Count;
                firstV = doc.Entities[0].Components.Single(c => c.Name == "Small").Fields[0].Words[0];
                lastV = doc.Entities[^1].Components.Single(c => c.Name == "Small").Fields[0].Words[0];

                using ISpineWorld worldLoad = SpineWorlds.Create(device);
                worldLoad.Load(planLoad);
                worldLoad.Bridge.ReadOutbox(totalsId);
                long runLoad = 0;
                for (int f = 0; f < 2; f++) Frame(device, worldLoad, target, ref runLoad);
                SpineScene.Response loaded = Load(device, worldLoad, target, ref runLoad, 2u, SpineScene.OpLoad, 1u, 0u, words, chunkSize: 65536);
                Assert.That(loaded.Ok, Is.True, SpineScene.Describe(loaded));
                Assert.That(loaded.A, Is.EqualTo((uint)Entities));
                for (int f = 0; f < 3; f++) Frame(device, worldLoad, target, ref runLoad);
                ReadOnlySpan<uint> totals = worldLoad.Bridge.ReadOutbox(totalsId);
                return (chunks, wordsCount, count, firstV, lastV, totals[0], totals[1], (int)runLoad);
            }
        });
        Assert.That(Chunks, Is.GreaterThan(1), "a 100,000-entity file streams in several outbox chunks");
        Assert.That(Words, Is.GreaterThan(SpineScene.OutboxWords), "the file is larger than one outbox response");
        Assert.That(Count, Is.EqualTo((uint)Entities));
        Assert.That(FirstV, Is.EqualTo(0u));
        Assert.That(LastV, Is.EqualTo(999u));
        Assert.That(LoadedCount, Is.EqualTo((uint)Entities));
        Assert.That(LoadedSum, Is.EqualTo(expectedSum));
        Assert.That(LoadFrames, Is.GreaterThan(2), "the load takes several frames");
    }
}
