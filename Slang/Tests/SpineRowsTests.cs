using System;
using System.Linq;
using System.Runtime.InteropServices;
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

        var list = SpineRows.Find(plan, "count.lanes")!;
        Assert.That((list.Type, list.Rows, list.Layout.Stride), Is.EqualTo(("int", 2L, 4)));
        Assert.That(list.Layout.Fields.Single().Kind, Is.EqualTo(ScalarKind.Int));
        Assert.That(list.Requested, Is.Not.EqualTo("count.lanes"));

        var pool = SpineRows.Find(plan, "hits")!;
        Assert.That(pool.Rows, Is.EqualTo(8L));
        Assert.That(pool.Layout.Fields.Select(f => (f.Name, f.Offset, f.Kind, f.Columns)), Is.EqualTo(new[]
        {
            ("who.id", 0, ScalarKind.Uint, 1), ("who.gen", 4, ScalarKind.Uint, 1),
            ("at", 8, ScalarKind.Float, 3), ("score", 20, ScalarKind.Int, 1),
        }));
        Assert.That(SpineRows.Find(plan, "nothing"), Is.Null);
    }

    [Test]
    public void AComponentsRowIsItsEntityThenItsFieldsAndATagsTheEntityAlone()
    {
        const string src = """
            component Speck { float2 at; int mark; }
            tag Odd;
            system setup once { let e = spawn; add Speck(at: float2(1.0, 2.0)) to e; add Odd to e; }
            """;
        SpinePlan plan = SpineBackend.Compile([("kinds.xs", src)], guardLoops: true);

        SpineRowSource speck = SpineRows.Find(plan, "Speck")!;
        Assert.That(speck.Rows, Is.Null, "only the GPU knows how many entities have it");
        Assert.That(speck.Layout.Stride, Is.EqualTo(20), "the id, then the component's row as the world keeps it");
        Assert.That(speck.Layout.Fields.Select(f => (f.Name, f.Offset, f.Kind, f.Columns)), Is.EqualTo(new[]
        {
            ("entity", 0, ScalarKind.Uint, 1), ("at", 4, ScalarKind.Float, 2), ("mark", 12, ScalarKind.Int, 1),
        }));
        SpineRowSource odd = SpineRows.Find(plan, "Odd")!;
        Assert.That((odd.Layout.Stride, odd.Layout.Fields.Single().Name), Is.EqualTo((4, "entity")));
        Assert.That(SpineGraph.Of(plan).Resources.Select(r => r.Name).Where(SpineKindRows.Owns), Is.Empty, "the IDE's own list isn't the author's");
        Assert.That(SpineRows.Find(SpineBackend.Compile([("kinds.xs", src)]), "Speck"), Is.Null, "a game build can't read them out");
    }

    [Test]
    public void AnEventsRowsComeInTheOrderItsKeysSayWhateverOrderTheyWereWrittenIn()
    {
        SpinePlan plan = SpineBackend.Compile([("hit.xs", """
            event Hit { uint at; }
            system fire each i < 4 { emit Hit(at: i); }
            """)]);
        SpineRowSource hit = SpineRows.Find(plan, "Hit")!;
        Assert.That((hit.Rows, hit.Capacity, hit.Layout.Stride), Is.EqualTo(((long?)null, (int?)SpineEvents.DefaultCapacity, 4)));
        Assert.That(hit.Dropped, Is.True, "nothing consumes it, so its emits keep nothing");

        // Three rows written in the order 7, 5, 6; their keys: (system, thread, emit, place).
        byte[] answer = new byte[hit.KeysAt + 3 * SpineRows.KeyBytes];
        var words = MemoryMarshal.Cast<byte, uint>(answer.AsSpan());
        words[0] = 3;
        (words[4], words[5], words[6]) = (7u, 5u, 6u);
        int keys = (int)hit.KeysAt / 4;
        uint[][] key = [[0u, 2u, 0u, 0u], [0u, 0u, 0u, 1u], [0u, 1u, 0u, 2u]];
        for (int k = 0; k < 3; k++)
            key[k].CopyTo(words.Slice(keys + k * 4, 4));

        (long rows, byte[] bytes) = SpineRows.Unpack(hit, answer);
        Assert.That(rows, Is.EqualTo(3));
        Assert.That(MemoryMarshal.Cast<byte, uint>(bytes).ToArray(), Is.EqualTo(new[] { 5u, 6u, 7u }));
    }

    [Test]
    public void ALeafWiderThanFourWordsIsCutIntoColumnsOfFour()
    {
        var layout = SpineRows.Layout(64, new System.Collections.Generic.Dictionary<string, SpineFieldSlot> { ["m"] = new(0, 64) });

        Assert.That(layout.Fields.Select(f => (f.Name, f.Offset, f.Columns)),
            Is.EqualTo(new[] { ("m[0]", 0, 4), ("m[1]", 16, 4), ("m[2]", 32, 4), ("m[3]", 48, 4) }));
    }
}
