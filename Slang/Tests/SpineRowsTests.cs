using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// DATA reads a Spine world's lists and pools by their rows' leaves (Docs/engine.md §4): the plan knows where each leaf
/// of a list's or pool's row sits, nested structs flattened, and <see cref="SpineRows"/> turns them into DATA's columns.
/// </summary>
[TestFixture]
public sealed class SpineRowsTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Src = """
        struct Hit { Entity who; float3 at; int score; };
        pool Buffer hits[2] { type: Hit, rows: 4 };

        system count
            once
        {
            list uint seen[3];
            list int lanes[2];
            seen[0] += 1u;
            hits[0].score = -1;
        }
        """;

    [Test]
    public void APoolsRowLeavesAreFoundByNameNestedOnesFlattened()
    {
        SpinePlan plan = SpineBackend.Compile([("rows.xs", Src)]);

        SpineBufferSlot hits = plan.Buffers.Single(b => b.Name == "hits");
        Assert.That(hits.Fields["who.id"], Is.EqualTo(new SpineFieldSlot(0, 4, Whole: true)));
        Assert.That(hits.Fields["who.gen"], Is.EqualTo(new SpineFieldSlot(4, 4, Whole: true)));
        Assert.That(hits.Fields["at"], Is.EqualTo(new SpineFieldSlot(8, 12)));
        Assert.That(hits.Fields["score"], Is.EqualTo(new SpineFieldSlot(20, 4, Whole: true, Signed: true)));
    }

    [Test]
    public void AListOfNoStructIsOneLeafNamedNothing()
    {
        SpinePlan plan = SpineBackend.Compile([("rows.xs", Src)]);

        SpineListSlot seen = plan.Lists.Single(l => l.Shown == "count.seen");
        Assert.That(seen.Fields.Keys, Is.EqualTo(new[] { "" }));
        Assert.That(seen.Fields[""], Is.EqualTo(new SpineFieldSlot(0, 4, Whole: true)));
    }

    [Test]
    public void DataFindsAListByItsSourceNameAndAPoolByItsOwn()
    {
        SpinePlan plan = SpineBackend.Compile([("rows.xs", Src)]);

        var list = SpineRows.Find(plan, "count.lanes")!.Value;
        Assert.That((list.Type, list.Rows, list.Layout.Stride), Is.EqualTo(("int", 2L, 4)));
        Assert.That(list.Layout.Fields.Single().Kind, Is.EqualTo(ScalarKind.Int));
        Assert.That(list.Asked, Is.Not.EqualTo("count.lanes"));

        var pool = SpineRows.Find(plan, "hits")!.Value;
        Assert.That(pool.Rows, Is.EqualTo(8L));
        Assert.That(pool.Layout.Fields.Select(f => (f.Name, f.Offset, f.Kind, f.Columns)), Is.EqualTo(new[]
        {
            ("who.id", 0, ScalarKind.Uint, 1), ("who.gen", 4, ScalarKind.Uint, 1),
            ("at", 8, ScalarKind.Float, 3), ("score", 20, ScalarKind.Int, 1),
        }));
        Assert.That(SpineRows.Find(plan, "nothing"), Is.Null);
    }

    [Test]
    public void ALeafWiderThanFourWordsIsCutIntoColumnsOfFour()
    {
        var layout = SpineRows.Layout(64, new System.Collections.Generic.Dictionary<string, SpineFieldSlot> { ["m"] = new(0, 64) });

        Assert.That(layout.Fields.Select(f => (f.Name, f.Offset, f.Columns)),
            Is.EqualTo(new[] { ("m[0]", 0, 4), ("m[1]", 16, 4), ("m[2]", 32, 4), ("m[3]", 48, 4) }));
    }
}
