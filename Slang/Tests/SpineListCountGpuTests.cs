using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>A <c>pool List</c> counts the rows it holds and no others: past full, over a live reload, and through its file.</summary>
[TestFixture]
[NonParallelizable] // The shader data store is one for the process.
public sealed class SpineListCountGpuTests
{
    private IShaderDataStore? _store;

    [SetUp]
    public void UseTheLibrary()
    {
        SpineBackend.LibraryPath = ShippedLibrary.Path;
        _store = ShaderData.Store;
    }

    [TearDown]
    public void PutTheStoreBack() => ShaderData.Use(_store);

    private static SpinePlan Compile(string name, string source) => SpineBackend.CompileFrames([(name, source)]);

    [TestCase("pool List items { type: uint, rows: 8 }", "items.add(i + 1u)", "items.count", "0u")]
    [TestCase("pool List items[2] { type: uint, rows: 8 }", "items.addTo(1u, i + 1u)", "items.countOf(1u)", "items.countOf(0u)")]
    public void AddsAFullListDropsAreNotCountedOnceItGrows(string pool, string add, string count, string other) =>
        FrameProbe.Play(Compile("list_full.xs", $$"""
            {{pool}}
            singleton Probe { uint count; uint rows; uint other; }

            void Frame()
            {
                if (frameIndex == 0u)
                    Fill();
                Look();
            }
            [Threads(20)] void Fill(uint i) { {{add}}; }
            [Threads(1)] void Look(uint i)
            {
                Probe.count = {{count}};
                Probe.rows = items.rows;
                Probe.other = {{other}};
            }
            """), world =>
        {
            uint[] p = world.Run(6);

            Assert.That(p[1], Is.GreaterThan(8u), "the list grew");
            Assert.That(p[0], Is.EqualTo(8u), "the rows that were kept");
            Assert.That(p[2], Is.Zero, "a slot nothing was added to");
        });

    private static string Reloaded(string fields, string row) => $$"""
        struct Item { {{fields}} }
        pool List items { type: Item, rows: 8 }
        singleton Probe { uint count; }

        void Frame()
        {
            if (frameIndex == 0u)
                Fill();
            Look();
        }
        [Threads(5)] void Fill(uint i) { Item item = { {{row}} }; items.add(item); }
        [Threads(1)] void Look(uint i) { Probe.count = items.count; }
        """;

    [Test]
    public void AReloadKeepsTheCountOnlyWithTheRows()
    {
        SpinePlan plan = Compile("list_reload.xs", Reloaded("uint a;", "i"));
        SpinePlan retyped = Compile("list_reload.xs", Reloaded("uint a; uint b;", "i, i"));
        FrameProbe.Play(plan, world =>
        {
            Assert.That(world.Run(2)[0], Is.EqualTo(5u));
            world.World.Load(plan, keep: true);
            Assert.That(world.Run(2)[0], Is.EqualTo(5u), "the same rows, kept");
            world.World.Snapshot(0);
            world.Run(3);
            world.World.Load(retyped, keep: true);
            Assert.That(world.Run(2)[0], Is.Zero, "rows of another type, dropped");
            Assert.That(world.World.Restore(0), Is.True);
            Assert.That(world.Run(2)[0], Is.Zero, "a snapshot of the old rows brings back no count");
        }, retyped);
    }

    private const string Saved = """
        pool List items { type: uint, rows: 4, file: "one" }
        pool List lanes[3] { type: uint2, rows: 4, file: "many" }
        singleton Probe { uint count; uint sum; uint lane0; uint lane1; uint lane2; uint first; uint last; }

        void Frame()
        {
            if (frameIndex == 0u && items.count == 0u)
                Fill();
            if (frameIndex == 4u && items.count == 4u)
                More();
            Look();
        }
        [Threads(4)] void Fill(uint i)
        {
            items.add(i + 1u);
            if (i < 3u)
                lanes.addTo(0u, uint2(i, 10u));
            if (i < 1u)
                lanes.addTo(2u, uint2(7u, 70u));
        }
        [Threads(6)] void More(uint i) { items.add(5u); }
        [Threads(1)] void Look(uint i)
        {
            if (frameIndex == 2u && items.count == 4u)
                items.ensure(10u);
            uint total = 0u;
            for (uint k = 0u; k < items.count; k++)
                total += items[k];
            Probe.count = items.count;
            Probe.sum = total;
            Probe.lane0 = lanes.countOf(0u);
            Probe.lane1 = lanes.countOf(1u);
            Probe.lane2 = lanes.countOf(2u);
            Probe.first = lanes.slot(0u)[2].x;
            Probe.last = lanes.slot(2u)[0].y;
        }
        """;

    [Test]
    public void AListsFileKeepsEachSlotsCount()
    {
        var store = new Files();
        ShaderData.Use(store);
        SpinePlan plan = Compile("list_file.xs", Saved);
        // 1 + 2 + 3 + 4, and six fives in the rows it grew by
        uint[] whole = [10u, 40u, 3u, 0u, 1u, 2u, 70u];
        FrameProbe.Play(plan, world =>
        {
            Assert.That(world.Run(8)[..7], Is.EqualTo(whole), "before it is saved");
            Assert.That(world.World.SaveBuffers(), Is.EqualTo(2));
            world.Run(3);
            Assert.That(store.Saved["one"].Rows, Is.EqualTo(10), "the used rows only");
        });
        FrameProbe.Play(plan, world => Assert.That(world.Run(2)[..7], Is.EqualTo(whole), "a new world, from the files"));
    }

    [Test]
    public void AHostsFillOfAListCountsItsRows() =>
        FrameProbe.Play(Compile("list_host.xs", """
            pool List items { type: uint, rows: 8 }
            singleton Probe { uint count; uint last; }
            void Frame() { Look(); }
            [Threads(1)] void Look(uint i) { Probe.count = items.count; Probe.last = items[2]; }
            """), world =>
        {
            world.World.Bridge.SetBuffer("items", MemoryMarshal.AsBytes<uint>([4u, 5u, 6u]));
            Assert.That(world.Run(2)[..2], Is.EqualTo(new uint[] { 3u, 6u }));
        });

    private sealed class Files : IShaderDataStore
    {
        public Dictionary<string, ShaderDataRows> Saved { get; } = new(StringComparer.Ordinal);

        public ShaderDataRows? Read(string name) => Saved.GetValueOrDefault(name);

        public string? Write(string name, ShaderDataRows rows)
        {
            Saved[name] = rows;
            return null;
        }

        public byte[]? ReadAsset(string path) => null;
    }
}
