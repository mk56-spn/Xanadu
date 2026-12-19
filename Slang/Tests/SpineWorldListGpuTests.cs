using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The world listed for the IDE's WORLD tree (<see cref="SpineWorldList"/>): an IDE build lists a page of the living
/// entities in their tree's order, what it has, only in a frame the host asks for it, however many there are; the open
/// branches, the filter, an archetype and a revealed entity decide which show.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineWorldListGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // A root r with children a then b; a has a Speck, b is Odd; d is spawned and despawned, so it isn't listed.
    private const string Few = """
        component Speck { float2 at; }
        tag Odd;
        outbox uint4 ids[1];

        system setup once {
            list uint built[4];
            if (built[0] == 0u) {
                built[0] = 1u;
                let r = spawn;
                let a = spawn;
                let b = spawn;
                let d = spawn;
                add Speck(at: float2(1.0, 2.0)) to a;
                add Odd to b;
                add child a to r;
                add child b to r;
                despawn d;
                built[1] = r.id;
                built[2] = a.id;
                built[3] = b.id;
            }
            ids[0] = uint4(built[1], built[2], built[3], 0u);
        }
        """;

    // 20 groups of 1,000: child i under group i / 1000, every seventh Odd; the first of each group has a child of its own.
    private const int Groups = 20, Each = 1000;
    private const string Many = """
        component Speck { float2 at; }
        tag Odd;
        tag Group;
        tag Leaf;
        outbox uint4 ids[1];

        system setup once {
            list uint done[1];
            list Entity groups[20];
            if (done[0] == 0u) {
                for (uint g = 0u; g < 20u; g++) { let e = spawn; add Group to e; groups[g] = e; }
                done[0] = 1u;
                return;
            }
            if (done[0] == 2u) return;
            done[0] = 2u;
            for (uint i = 0u; i < 20000u; i++) {
                let e = spawn;
                add Speck(at: float2(i, 0.0)) to e;
                if (i % 7u == 0u) add Odd to e;
                add child e to groups[i / 1000u];
                if (i % 1000u == 0u) { let leaf = spawn; add Leaf to leaf; add child leaf to e; }
            }
        }
        """;

    /// <summary>A world of <paramref name="source"/> an IDE would run, asked for pages.</summary>
    private sealed class Lister(ISpineWorld world, SpinePlan plan, Action<long> frame)
    {
        private uint _number;
        private long _run;

        public void Frame() => frame(_run++);

        public (SpineListing Page, List<SpineArchetypeListed> Archetypes) List(uint first = 0, uint[]? open = null, string filter = "",
            uint archetype = 0, uint selected = 0, uint reveal = 0)
        {
            uint[] words = SpineWorldList.Words(plan, new SpineWorldRequest(++_number, first, open ?? [], filter, archetype, selected, reveal, true));
            words.CopyTo(world.Bridge.WriteInbox(new InboxId<uint>(SpineWorldList.Request), words.Length));
            world.Bridge.RequestBuffer(SpineWorldList.Page);
            world.Bridge.RequestBuffer(SpineWorldList.Archetypes);
            Frame();
            uint[] result = Words(SpineWorldList.Page);
            Assert.That(SpineWorldList.Read(plan, result, _number + 1), Is.Null, "a page answers its own ask only");
            SpineListing page = SpineWorldList.Read(plan, result, _number)!;
            Assert.That(page, Is.Not.Null);
            return (page, SpineWorldList.ReadArchetypes(plan, Words(SpineWorldList.Archetypes), page.Archetypes));
        }

        private uint[] Words(string list) => [.. MemoryMarshal.Cast<byte, uint>(world.Bridge.TakeBuffer(list))];

        public uint[] Ids()
        {
            world.Bridge.ReadOutbox(new OutboxId<uint>("ids"));
            Frame();
            return world.Bridge.ReadOutbox(new OutboxId<uint>("ids")).ToArray();
        }

        public uint[] Unasked()
        {
            world.Bridge.RequestBuffer(SpineWorldList.Page);
            Frame();
            return Words(SpineWorldList.Page);
        }
    }

    private static void Run(string source, Action<Lister> test)
    {
        SpinePlan plan = SpineBackend.Compile([("list.xs", source)], guardLoops: true);
        Assert.That(SpineWorldList.In(plan), Is.True, "an IDE build lists its world");
        GpuSpine.Require().Run(device =>
        {
            using ISpineWorld world = SpineWorlds.Create(device);
            using Texture target = Texture.Create2D(device, "spine:list-test-target", 64, 64, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            world.Load(plan);
            var lister = new Lister(world, plan, run =>
            {
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run);
            });
            for (int i = 0; i < 4; i++)
                lister.Frame();
            test(lister);
            return 0;
        });
    }

    [Test]
    public void AGameBuildHasNoListing() =>
        Assert.That(SpineWorldList.In(SpineBackend.Compile([("list.xs", Few)])), Is.False);

    [Test]
    public void AnRequestedFrameListsTheLivingWithTheirTreeAndKinds() => Run(Few, world =>
    {
        Assert.That(world.Unasked().Max(), Is.Zero, "nothing listed unasked");
        uint[] made = world.Ids();
        (uint r, uint a, uint b) = (made[0], made[1], made[2]);

        SpineListing closed = world.List().Page;
        Assert.That(closed.Entities.Select(e => e.Id), Does.Contain(r).And.Not.Contains(a), "a folded branch hides what is under it");
        Assert.That(closed.Entities.Single(e => e.Id == r), Has.Property("Branch").True.And.Property("Open").False);

        (SpineListing page, List<SpineArchetypeListed> archetypes) = world.List(open: [r + 1], selected: b + 1);
        List<SpineListed> rows = [.. page.Entities];
        int at = rows.FindIndex(e => e.Id == r);
        Assert.That(rows.Skip(at).Take(3).Select(e => e.Id), Is.EqualTo(new[] { r, a, b }), "children follow their parent in their order");
        Assert.That(page.Shown, Is.EqualTo(closed.Shown + 2));
        Assert.That(page.Total, Is.EqualTo(page.Shown), "the despawned one isn't counted");
        Assert.That((rows[at].Parent, rows[at + 1].Parent, rows[at + 2].Parent), Is.EqualTo(((uint?)null, (uint?)at, (uint?)at)));
        Assert.That((rows[at].Depth, rows[at + 2].Depth), Is.EqualTo((0, 1)));
        Assert.That(page.Selected, Is.EqualTo((uint)at + 2));
        Assert.That(rows[at + 1].Components, Does.Contain("Speck"));
        Assert.That(rows[at + 2].Tags, Is.EqualTo(new[] { "Odd" }));
        Assert.That(rows[at].Components, Does.Not.Contain("Speck"));
        Assert.That(archetypes.Sum(x => x.Count), Is.EqualTo(page.Total));
        Assert.That(archetypes.Single(x => x.Tags.Contains("Odd")).Count, Is.EqualTo(1));
    });

    [Test]
    public void EveryPageOfABigWorldIsInOrder() => Run(Many, world =>
    {
        SpineListing roots = world.List().Page;
        Assert.That(roots.Total, Is.EqualTo(Groups * (Each + 1) + Groups));
        uint[] groups = [.. roots.Entities.Where(e => e.Tags.Contains("Group")).Select(e => e.Id)];
        Assert.That(groups, Has.Length.EqualTo(Groups).And.Ordered);
        Assert.That(roots.Shown, Is.EqualTo(Groups));

        var rows = new List<SpineListed>();
        uint[] open = [.. groups.Select(id => id + 1)];
        do
        {
            SpineListing page = world.List((uint)rows.Count, open).Page;
            Assert.That(page.Shown, Is.EqualTo(Groups * (Each + 1)));
            // The last page is full: it starts as far on as still fills it.
            rows.AddRange(page.Entities.Skip(rows.Count - (int)page.First));
            Assert.That(page.Entities, Has.Count.EqualTo(SpineWorldList.PageRows));
        } while (rows.Count < Groups * (Each + 1));
        Assert.That(rows.Select(e => e.Id).Distinct().Count(), Is.EqualTo(rows.Count));
        for (int g = 0; g < Groups; g++)
        {
            int at = g * (Each + 1);
            Assert.That(rows[at].Id, Is.EqualTo(groups[g]));
            Assert.That(rows.Skip(at + 1).Take(Each).All(e => e.Parent == at && e.Depth == 1), Is.True);
            Assert.That(rows.Skip(at + 1).Take(Each).Select(e => e.Id), Is.Ordered);
            Assert.That(rows[at + 1].Branch, Is.True, "the first child has a leaf");
        }
    });

    [Test]
    public void AFilterKeepsWhatHoldsItAndTheParentsAbove() => Run(Many, world =>
    {
        SpineListing leaves = world.List(filter: "leaf").Page;
        Assert.That(leaves.Shown, Is.EqualTo(3 * Groups), "each leaf under its parent under its group");
        Assert.That(leaves.Entities.Where(e => e.Held).All(e => e.Tags.Contains("Leaf") && e.Depth == 2), Is.True);

        int odd = (Groups * Each + 6) / 7;
        Assert.That(world.List(filter: "speck odd").Page.Shown, Is.EqualTo(odd + Groups), "every word has to be held");

        uint id = leaves.Entities[2].Id;
        SpineListing one = world.List(filter: $"#{id}").Page;
        Assert.That(one.Entities.Where(e => e.Held).Select(e => e.Id), Does.Contain(id));
        Assert.That(one.Entities.Where(e => e.Held).All(e => $"{e.Id}".StartsWith($"{id}")), Is.True);
        string digits = $"{id}"[1..];
        SpineListing some = world.List(filter: digits).Page;
        Assert.That(some.Entities.Where(e => e.Held), Is.Not.Empty.And.All.Matches<SpineListed>(e => $"{e.Id}".Contains(digits)));
        Assert.That(world.List(filter: "nothing").Page.Shown, Is.Zero);
    });

    [Test]
    public void AnArchetypeKeepsItsEntitiesAndARevealTurnsToItsPage() => Run(Many, world =>
    {
        List<SpineArchetypeListed> archetypes = world.List().Archetypes;
        Assert.That(archetypes.Select(a => a.Count), Is.Ordered.Descending);
        SpineArchetypeListed odd = archetypes.Single(a => a.Tags.Contains("Odd"));
        Assert.That(odd.Count, Is.EqualTo((Groups * Each + 6) / 7));
        SpineListing kept = world.List(archetype: odd.Key).Page;
        Assert.That(kept.Shown, Is.EqualTo(odd.Count + Groups));
        Assert.That(kept.Entities.Where(e => e.Held).All(e => e.Tags.Contains("Odd")), Is.True);

        SpineListing leaves = world.List(first: 3 * Groups, filter: "leaf").Page;
        SpineListed leaf = leaves.Entities[^1];
        Assert.That(leaf.Tags, Does.Contain("Leaf"));
        SpineListing shown = world.List(reveal: leaf.Id + 1).Page;
        int at = shown.Entities.ToList().FindIndex(e => e.Id == leaf.Id);
        Assert.That(at, Is.Not.Negative, "the page holds it, its parents open");
        Assert.That(shown.Revealed, Is.EqualTo(leaf.Id + 1));
        Assert.That(shown.Parents, Has.Count.EqualTo(2));
        Assert.That(shown.Parents[0], Is.EqualTo(shown.Entities[(int)(shown.Entities[at].Parent! - shown.First)].Id + 1));
    });
}
