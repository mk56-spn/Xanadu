using System.Linq;
using NUnit.Framework;
using XSlang;
using XSlang.Compiler;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>How many rows a declaration has when its size is another module's constant, and what is said when it can't be worked out.</summary>
[TestFixture]
[Parallelizable(ParallelScope.Self)]
public sealed class FrameSizeTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Sizes = "module sizes; public const uint Most = 4096;";

    private static SpinePlan Compile(string game, params string[] others) =>
        SpineBackend.CompileFrames([("game.xs", game), .. others.Select((text, i) => ($"other{i}.xs", text))]);

    [TestCase("sizes.Most", 4096)]
    [TestCase("2 * sizes.Most + 1", 8193)]
    public void ASizeIsReadThroughAnAlias(string size, int rows)
    {
        SpinePlan plan = Compile($$"""
            module game;
            using sizes as sizes;
            outbox uint report[{{size}}];
            pool Buffer kept { type: uint, rows: {{size}} };
            void Frame() { Fill(); }
            void Fill() { report[0] = 1; kept[0] = 1; }
            """, Sizes);

        Assert.That(plan.Outboxes.Single(o => o.Name == "report").Capacity, Is.EqualTo(rows));
        Assert.That(plan.Buffers.Single(b => b.Name == "kept").Rows, Is.EqualTo(rows));
    }

    [Test]
    public void EachModulesOwnConstantIsItsOwn()
    {
        SpinePlan plan = Compile("""
            module game;
            using other as other;
            const uint Most = 8;
            outbox uint report[Most];
            pool Buffer kept { type: uint, rows: Most };
            void Frame() { Fill(); other.Go(); }
            void Fill() { report[0] = 1; kept[0] = 1; }
            """, "module other; const uint Most = 512; pool Buffer more { type: uint, rows: Most }; public void Go() { Fill(); } void Fill() { more[0] = 1; }");

        Assert.That(plan.Outboxes.Single(o => o.Name == "report").Capacity, Is.EqualTo(8));
        Assert.That(plan.Buffers.Where(b => b.Name is "kept" or "more").Select(b => (b.Name, b.Rows)), Is.EquivalentTo(new[] { ("kept", 8), ("more", 512) }));
    }

    [Test]
    public void AConstantCanComeFromModulesThatUseEachOther()
    {
        SpinePlan plan = Compile("""
            module game;
            using sizes as sizes;
            public const uint Base = 3;
            public const uint Whole = sizes.Most + 1;
            outbox uint report[sizes.Twice];
            void Frame() { Fill(); }
            void Fill() { report[0] = 1; }
            """, "module sizes; using game as game; public const uint Most = game.Base * 7; public const uint Twice = game.Whole * 2;");

        Assert.That(plan.Outboxes.Single(o => o.Name == "report").Capacity, Is.EqualTo(44));
    }

    [Test]
    public void AnOutboxWhoseSizeCantBeWorkedOutIsAnError() =>
        Assert.That(() => Compile("module game;\nstatic const uint Many = foo(3, 4);\noutbox uint report[Many];\nvoid Frame() { Fill(); }\nvoid Fill() { report[0] = 1; }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("outbox report: size 'Many' isn't a whole-number constant").And.Message.Contains("game.xs(3)"));

    [Test]
    public void ConstantExpressionsSupportModShiftMinMaxAndSurfaceSize()
    {
        SpinePlan plan = Compile("""
            module game;
            using sizes as sizes;
            const uint W = max(sizes.Most >> 3, 256);
            const uint H = min(W, 128 + (W % 64));
            outbox uint report[max(3, 4) + (17 % 5)];
            pool Surface canvas[1] { size: (W, H), format: rgba8 };
            void Frame() { Fill(); }
            void Fill() { report[0] = 1; }
            """, Sizes);

        Assert.That(plan.Outboxes.Single(o => o.Name == "report").Capacity, Is.EqualTo(6));
        SpineSurfacePool canvas = plan.SurfacePools.Single(p => p.Name == "canvas");
        Assert.That(canvas.ScreenSized, Is.False);
        Assert.That(canvas.Width, Is.EqualTo(512));
        Assert.That(canvas.Height, Is.EqualTo(128));
    }
}
