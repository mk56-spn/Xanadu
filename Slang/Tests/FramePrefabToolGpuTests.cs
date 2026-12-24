using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// What an entity was made from as the shader IDE sees and changes it, on the GPU: listed, filtered by name, given and
/// taken by an edit, and put back by an undo.
/// </summary>
[TestFixture]
public sealed class FramePrefabToolGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Source = """
        component Size { uint n; }
        prefab Card { Size(1u); }
        prefab Leaf : Card { }
        prefab Other { Size(1u); }
        singleton Made { uint leaf; uint bare; }
        singleton Probe { uint leaf; uint bare; uint cards; uint leaves; uint others; uint sizes; uint addedCards; }

        void Start() { Make(); }
        void Frame() { Zero(); Cards(); Leaves(); Others(); Sizes(); Added1(); }
        void Make()
        {
            Entity l = cmd.Spawn(Leaf);
            Entity b = cmd.Spawn(Size(1u));
            Made.leaf = l.id; Made.bare = b.id;
        }
        void Zero() { Probe.leaf = Made.leaf; Probe.bare = Made.bare; Probe.cards = 0u; Probe.leaves = 0u; Probe.others = 0u; Probe.sizes = 0u; }
        void Cards(in Size s, Card) { Probe.cards++; }
        void Leaves(in Size s, Leaf) { Probe.leaves++; }
        void Others(in Size s, Other) { Probe.others++; }
        void Sizes(in Size s) { Probe.sizes++; }
        void Added1(Added<Card> a) { Probe.addedCards++; }
        """;

    private sealed class Tool(FrameProbe world, SpinePlan plan)
    {
        private uint _number;

        /// <summary>What Card, Leaf, Other and Size match after the edits.</summary>
        public (uint Cards, uint Leaves, uint Others, uint Sizes) Edit(params SpineEdit[] edits)
        {
            uint[] rows = SpineEdits.Rows(plan, edits);
            Assert.That(rows, Has.Length.EqualTo(edits.Length * SpineEdits.RowWords), "a prefab is edited by its name");
            rows.CopyTo(world.World.Bridge.WriteInbox(new InboxId<uint>(SpineEdits.Inbox), rows.Length));
            uint[] p = world.Run(2);
            return (p[2], p[3], p[4], p[5]);
        }

        public (SpineListing Page, List<SpineArchetypeListed> Archetypes) List(string filter = "")
        {
            uint[] words = SpineWorldList.Words(plan, new SpineWorldRequest(++_number, 0, ReadOnlyMemory<uint>.Empty, filter, ListArchetypes: true));
            words.CopyTo(world.World.Bridge.WriteInbox(new InboxId<uint>(SpineWorldList.Request), words.Length));
            world.World.Bridge.RequestBuffer(SpineWorldList.Page);
            world.World.Bridge.RequestBuffer(SpineWorldList.Archetypes);
            world.Run();
            SpineListing page = SpineWorldList.Read(plan, Taken(SpineWorldList.Page), _number)!;
            return (page, SpineWorldList.ReadArchetypes(plan, Taken(SpineWorldList.Archetypes), page.Archetypes));
        }

        private uint[] Taken(string list) => [.. MemoryMarshal.Cast<byte, uint>(world.World.Bridge.TakeBuffer(list))];
    }

    private static void Play(Action<FrameProbe, Tool> body)
    {
        SpinePlan plan = SpineBackend.CompileFrames([("tool.xs", Source)], watch: true);
        FrameProbe.Play(plan, world => body(world, new Tool(world, plan)));
    }

    [Test]
    public void AnEditGivesAndTakesAPrefabAndUndoPutsTheOldOneBack() => Play((world, tool) =>
    {
        uint[] made = world.Run(2);
        (uint leaf, uint bare) = (made[0], made[1]);
        Assert.That(tool.Edit(), Is.EqualTo((1u, 1u, 0u, 2u)));
        Assert.That(tool.Edit(SpineEdit.Tag(leaf, "Other", true)), Is.EqualTo((0u, 0u, 1u, 2u)), "one prefab an entity: Other in Leaf's place");
        Assert.That(tool.Edit(SpineEdit.Undo()), Is.EqualTo((1u, 1u, 0u, 2u)), "a Leaf again, not only no Other");
        Assert.That(tool.Edit(SpineEdit.Tag(leaf, "Card", false)), Is.EqualTo((0u, 0u, 0u, 2u)), "taking its base takes what it was made from");
        Assert.That(tool.Edit(SpineEdit.Undo()), Is.EqualTo((1u, 1u, 0u, 2u)));
        Assert.That(tool.Edit(SpineEdit.Tag(bare, "Card", true)), Is.EqualTo((2u, 1u, 0u, 2u)));
        Assert.That(tool.Edit(SpineEdit.Undo()), Is.EqualTo((1u, 1u, 0u, 2u)), "of none again");
        Assert.That(tool.Edit(SpineEdit.Redo()), Is.EqualTo((2u, 1u, 0u, 2u)));
    });

    [Test]
    public void ADuplicateAndADeleteUndoneAreOfTheSamePrefab() => Play((world, tool) =>
    {
        uint leaf = world.Run(2)[0];
        Assert.That(tool.Edit(SpineEdit.Duplicate(leaf)), Is.EqualTo((2u, 2u, 0u, 3u)));
        Assert.That(tool.Edit(SpineEdit.Delete(leaf)), Is.EqualTo((1u, 1u, 0u, 2u)));
        Assert.That(tool.Edit(SpineEdit.Undo()), Is.EqualTo((2u, 2u, 0u, 3u)));
    });

    [Test]
    public void TheListingNamesAndFindsAPrefab() => Play((world, tool) =>
    {
        uint[] made = world.Run(2);
        (SpineListing page, List<SpineArchetypeListed> archetypes) = tool.List();
        Assert.That(page.Entities.Single(e => e.Id == made[0]).Prefabs, Is.EqualTo(new[] { "Leaf", "Card" }));
        Assert.That(page.Entities.Single(e => e.Id == made[1]).Prefabs, Is.Empty);
        Assert.That(archetypes.Single(a => a.Prefabs.Contains("Leaf")).Count, Is.EqualTo(1));
        Assert.That(tool.List("card").Page.Entities.Where(e => e.Held).Select(e => e.Id), Is.EqualTo(new[] { made[0] }), "a Leaf is a Card");
        Assert.That(tool.List("other").Page.Entities.Where(e => e.Held), Is.Empty);
    });

    [Test]
    public void TheLastPrefabGivenStandsAndATakeOfAnotherLeavesIt() => Play((world, tool) =>
    {
        const int Mine = 3;
        void Give(string prefab) => world.World.Add(Mine, prefab, default(ReadOnlySpan<byte>));
        world.Run(2);
        world.World.Add(Mine, "Size", MemoryMarshal.AsBytes<uint>([5u]));
        Give("Card");
        Give("Leaf");
        world.World.Remove(Mine, "Other");
        Assert.That(tool.Edit(), Is.EqualTo((2u, 2u, 0u, 3u)), "Leaf came last, and it is no Other");
        Give("Other");
        world.World.Remove(Mine, "Card");
        Assert.That(tool.Edit(), Is.EqualTo((1u, 1u, 1u, 3u)));
        world.World.Remove(Mine, "Other");
        Assert.That(tool.Edit(), Is.EqualTo((1u, 1u, 0u, 3u)));
    });
}
