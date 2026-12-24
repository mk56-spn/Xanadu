using System;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>
/// A scene's entities edited in the running world, on the GPU: spawned from the palette, put before a sibling, copied with
/// numbers of their own, and undone by the group an act's edits share.
/// </summary>
[TestFixture]
public sealed class SpineSceneEditGpuTests
{
    private const string Numbered = SceneBlocks.NumberPrefix + "Menu";
    private const uint Shape = 77, Page = 0x2000;

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // The probe: the panel's id, how many children it has, whether a Quit is alive, then each child's number, size, id and children.
    private static readonly string Source = $$"""
        component Size { uint n; }
        component At { float x; }
        component Line { uint4 chars[2]; uint count; half2 edge; }
        prefab Box { Size(1); }
        scene Menu
        {
            Box Panel
            {
                Size(5);
                Box Quit { Size(6); Box { } }
                Box { Size(7); }
            }
        }
        singleton Probe { uint panel; uint count; uint quits; uint shaped; uint4 kids[8]; uint4 line; }

        void Start() { Menu(); }
        void Frame() { Zero(); Quits(); Look(); }
        void Zero() { Probe.quits = 0; Probe.shaped = 0; for (uint i = 0; i < 8; i++) Probe.kids[i] = uint4(0, 0, 0, 0); }
        void Quits(Entity e, in Size s, Quit) { Probe.quits++; if (has<Line>(e)) { Line l = get<Line>(e); Probe.line = uint4(l.chars[0].y, l.chars[1].x, uint(l.edge.x), uint(l.edge.y)); } }
        void Look(Entity e, in Size s, Panel)
        {
            Probe.panel = e.id;
            Probe.count = childCount(e);
            for (uint i = 0; i < min(childCount(e), 8); i++)
            {
                Entity kid = childAt(e, i);
                uint number = has<{{Numbered}}>(kid) ? get<{{Numbered}}>(kid).number : 999;
                if (has<{{Numbered}}>(kid) && get<{{Numbered}}>(kid).shape == {{Shape}}) Probe.shaped++;
                Probe.kids[i] = uint4(number, get<Size>(kid).n, kid.id, childCount(kid));
            }
        }
        Entity {{ScenePalette.Spawner}}(uint entry)
        {
            Entity made = ENTITY_NONE;
            if (entry == 0) made = cmd.Spawn(Box, Size(20));
            if (entry == 1) made = cmd.Spawn(Box, Size(21));
            return made;
        }
        """;

    private readonly record struct Kid(uint Number, uint Size, uint Id, uint Children);

    private sealed class Menu(FrameProbe world, SpinePlan plan)
    {
        private uint[] _seen = [];

        public uint Panel => _seen[0];
        public uint[] Line => _seen[36..40];
        public uint Quits => _seen[2];

        /// <summary>How many of the children have the shape the edits give.</summary>
        public uint Shaped => _seen[3];
        public Kid[] Kids => [.. Enumerable.Range(0, (int)Math.Min(_seen[1], 8)).Select(i => new Kid(_seen[4 + i * 4], _seen[5 + i * 4], _seen[6 + i * 4], _seen[7 + i * 4]))];
        public uint[] Numbers => [.. Kids.Select(k => k.Number)];
        public SpineEdits.Status Status => SpineEdits.StatusOf(world.World.Bridge.ReadOutbox(new OutboxId<uint>(SpineEdits.Outbox)))!.Value;

        public Menu Edit(params SpineEdit[] edits)
        {
            uint[] rows = SpineEdits.Rows(plan, edits);
            Assert.That(rows, Has.Length.EqualTo(edits.Length * SpineEdits.RowWords), "every edit names what the plan has");
            if (rows.Length > 0)
                rows.CopyTo(world.World.Bridge.WriteInbox(new InboxId<uint>(SpineEdits.Inbox), rows.Length));
            _seen = world.Run(2);
            return this;
        }
    }

    private static void Play(Action<Menu> body)
    {
        SpinePlan plan = SpineBackend.CompileFrames([("menu.xs", Source)], watch: true);
        FrameProbe.Play(plan, world =>
        {
            world.World.Bridge.ReadOutbox(new OutboxId<uint>(SpineEdits.Outbox));
            body(new Menu(world, plan).Edit());
        });
    }

    [Test]
    public void AWidgetOfThePaletteGoesBeforeASiblingWithItsNumberAndComesBackTheSame() => Play(menu =>
    {
        Assert.That(menu.Numbers, Is.EqualTo(new uint[] { 1, 3 }));
        uint second = menu.Kids[1].Id;
        menu.Edit(SpineEdit.Place(1, menu.Panel, second, Numbered, 4096, Shape, group: 5), SpineEdit.Set(SpineEdit.Last, "Size", "n", new Vector4(30f), 5));
        Assert.That(menu.Numbers, Is.EqualTo(new uint[] { 1, 4096, 3 }));
        Assert.That(menu.Shaped, Is.EqualTo(1u));
        Kid made = menu.Kids[1];
        Assert.That(made.Size, Is.EqualTo(30u), "the edit after it was of it");
        Assert.That(menu.Status.LastId, Is.EqualTo(made.Id));

        menu.Edit(SpineEdit.Undo(5), SpineEdit.Undo(5));
        Assert.That(menu.Numbers, Is.EqualTo(new uint[] { 1, 3 }));
        menu.Edit(SpineEdit.Redo(5), SpineEdit.Redo(5));
        Assert.That(menu.Kids[1], Is.EqualTo(made), "the same entity in the same place");

        menu.Edit(SpineEdit.Place(0, menu.Panel, SpineEdit.None, Numbered, 4097, Shape, group: 6));
        Assert.That(menu.Numbers, Is.EqualTo(new uint[] { 1, 4096, 3, 4097 }), "no sibling given: last");
        Assert.That(menu.Kids[3].Size, Is.EqualTo(20u));
    });

    [Test]
    public void AMoveBeforeASiblingLandsThereFromEitherSide() => Play(menu =>
    {
        menu.Edit(SpineEdit.Place(0, menu.Panel, SpineEdit.None, Numbered, 4096, Shape, group: 1));
        (uint first, uint second, uint third) = (menu.Kids[0].Id, menu.Kids[1].Id, menu.Kids[2].Id);
        Assert.That(menu.Edit(SpineEdit.MoveBefore(first, menu.Panel, third, 2)).Numbers, Is.EqualTo(new uint[] { 3, 1, 4096 }));
        Assert.That(menu.Edit(SpineEdit.MoveBefore(third, menu.Panel, second, 3)).Numbers, Is.EqualTo(new uint[] { 4096, 3, 1 }));
        Assert.That(menu.Edit(SpineEdit.MoveBefore(third, menu.Panel, SpineEdit.None, 4)).Numbers, Is.EqualTo(new uint[] { 3, 1, 4096 }));
        Assert.That(menu.Edit(SpineEdit.Undo(4), SpineEdit.Undo(3), SpineEdit.Undo(2)).Numbers, Is.EqualTo(new uint[] { 1, 3, 4096 }));
    });

    [Test]
    public void ACopyForTheSceneHasNumbersOfItsOwnAndNoName() => Play(menu =>
    {
        menu.Edit(SpineEdit.Copy(menu.Kids[0].Id, Page, 1));
        Assert.That(menu.Numbers, Is.EqualTo(new uint[] { 1, 1 ^ Page, 3 }));
        Assert.That((menu.Kids[1].Size, menu.Kids[1].Children), Is.EqualTo((6u, 1u)), "with its values and what is in it");
        Assert.That(menu.Quits, Is.EqualTo(1u), "the name stays the first one's");
        menu.Edit(SpineEdit.Undo(1), SpineEdit.Redo(1));
        Assert.That(menu.Numbers, Is.EqualTo(new uint[] { 1, 1 ^ Page, 3 }));
        menu.Edit(SpineEdit.Duplicate(menu.Kids[0].Id));
        Assert.That((menu.Numbers[1], menu.Quits), Is.EqualTo((999u, 2u)), "any other duplicate is all it was but the scene's");
    });

    [Test]
    public void AnUndoOfAGroupTakesNoOthersEditAndSaysSoWhenItMust() => Play(menu =>
    {
        uint quit = menu.Kids[0].Id;
        menu.Edit(SpineEdit.Set(quit, "Size", "n", new Vector4(40f), 1) with { Ticket = 1, Must = true });
        Assert.That((menu.Status.Group, menu.Status.Ticket, menu.Status.Missed), Is.EqualTo((1u, 1u, 0u)));
        menu.Edit(SpineEdit.Undo(9) with { Ticket = 2 });
        Assert.That((menu.Kids[0].Size, menu.Status.Missed), Is.EqualTo((40u, 0u)));
        menu.Edit(SpineEdit.Undo(9) with { Ticket = 3, Must = true }, SpineEdit.Undo(1) with { Ticket = 4, Must = true });
        Assert.That((menu.Kids[0].Size, menu.Status.Missed), Is.EqualTo((6u, 3u)));
    });

    [Test]
    public void AFieldIsSetByItsWordsAPartOfALargeOneAtATime() => Play(menu =>
    {
        uint quit = menu.Kids[0].Id, halves = BitConverter.HalfToUInt16Bits((Half)12f) | (uint)BitConverter.HalfToUInt16Bits((Half)5f) << 16;
        menu.Edit(SpineEdit.SetWords(quit, "Line", "chars[0]", [1, 0xFFFFFFFE, 3, 4]) with { Group = 1 },
            SpineEdit.SetWords(quit, "Line", "chars[1]", [7, 0, 0, 0]) with { Group = 2 }, SpineEdit.SetWords(quit, "Line", "edge", [halves]) with { Group = 3 });
        Assert.That(menu.Line, Is.EqualTo(new uint[] { 0xFFFFFFFE, 7, 12, 5 }));
        menu.Edit(SpineEdit.Undo(3), SpineEdit.Undo(2));
        Assert.That(menu.Line, Is.EqualTo(new uint[] { 0xFFFFFFFE, 0, 0, 0 }));
    });

    [Test]
    public void ARenumberedEntityStaysAsItWasAndTheJournalForgets() => Play(menu =>
    {
        uint quit = menu.Kids[0].Id;
        menu.Edit(SpineEdit.Set(quit, "Size", "n", new Vector4(40f), 1), SpineEdit.Renumber(quit, Numbered, 12, Shape));
        Assert.That(menu.Status.Count, Is.EqualTo(1u), "a new number is no edit to undo");
        menu.Edit(SpineEdit.Forget(), SpineEdit.Undo());
        Assert.That((menu.Kids[0].Number, menu.Kids[0].Size), Is.EqualTo((12u, 40u)));
    });
}
