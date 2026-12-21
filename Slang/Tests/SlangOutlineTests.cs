using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>The outline finds what a file declares at its top, where each name is and the lines each spans.</summary>
[TestFixture]
public sealed class SlangOutlineTests
{
    private const string Code = """
        import xanadu;
        static const uint CELLS = 64; // a comment { with a brace
        [Size(CELLS)] List<uint> steps;
        Stored<Rounds> book;
        struct Rounds
        {
            uint ring[2];
        };

        /// From one thread.
        [Pass(1, groups: 1)]
        void seed(uint i)
        {
            steps[0] = 0;
        }

        float4 shade(ItemInput i) : SV_Target { return 1; }
        """;

    [Test]
    public void FindsEveryTopDeclarationInOrder() =>
        Assert.That(SlangOutline.Find(Code).Select(entry => entry.Name), Is.EqualTo(new[] { "CELLS", "steps", "book", "Rounds", "seed", "shade" }));

    [Test]
    public void APassSpansItsAttributeToItsClosingBrace()
    {
        OutlineEntry seed = SlangOutline.Find(Code).Single(entry => entry.Name == "seed");
        Assert.That((seed.Line, seed.Column, seed.FirstLine, seed.LastLine), Is.EqualTo((11, 5, 10, 14)));
    }

    [Test]
    public void TheLineInsideABodyIsItsFunctions()
    {
        var outline = SlangOutline.Find(Code);
        Assert.That(SlangOutline.At(outline, 13)?.Name, Is.EqualTo("seed"));
        Assert.That(SlangOutline.At(outline, 2)?.Name, Is.EqualTo("steps"));
        Assert.That(SlangOutline.At(outline, 15), Is.Null);
    }

    [Test]
    public void FindsXSlangSystemsComponentsTagsAndFragmentFunctions()
    {
        const string xs = """
            image float4 shown;
            component Spark { float age; };
            tag Alive;
            float3 lit(float3 rgb) => rgb * 1.2;
            system draw each i < 4
            {
                raster quad
                each fragment ItemInput f
                {
                    merge boxLook(f) into frame;
                }
            }
            float4 boxLook(ItemInput i) { return float4(lit(1), 1); }
            """;

        var outline = SlangOutline.Find(xs);
        Assert.That(outline.Select(e => (e.Name, e.Kind)), Is.EqualTo(new[]
        {
            ("shown", OutlineKind.Global),
            ("Spark", OutlineKind.Type),
            ("Alive", OutlineKind.Type),
            ("lit", OutlineKind.Function),
            ("draw", OutlineKind.System),
            ("boxLook", OutlineKind.Fragment),
        }));
    }

    [Test]
    public void FragmentFunctionInAnotherFileIsStillMarkedFragment()
    {
        const string caller = "system draw each i < 1 { raster quad each fragment ItemInput f { merge look(f) into frame; } }";
        const string look = "float4 look(ItemInput i) { return 1; }";
        var outline = SlangOutline.Find(look, [caller]);
        Assert.That(outline.Single().Kind, Is.EqualTo(OutlineKind.Fragment));
    }

    [Test]
    public void FindsEachFragmentBlockLineSpans()
    {
        const string xs = """
            system draw each i < 4
            {
                raster quad
                each fragment ItemInput f
                {
                    merge 1 into frame;
                }
            }
            """;

        Assert.That(SlangOutline.FragmentBlocks(xs), Is.EqualTo(new[] { (3, 6) }));
    }

    [Test]
    public void FindsFrameListPrefabsSingletonsBoxesAndLooks()
    {
        const string frames = """
            inbox uint4 asks[4];
            outbox uint4 answers[4];
            prefab Screen { FillsTarget; DrawOrder(0); }
            singleton Canvas : Screen { }
            singleton State { uint count; }
            void Frame() { Tick(); }
            void Tick() { State.count++; }
            colour CanvasLook(Canvas, Pixel px) { return float4(px.uv, 0, 1); }
            """;

        var outline = SlangOutline.Find(frames);
        Assert.That(outline.Select(e => (e.Name, e.Kind)), Is.EqualTo(new[]
        {
            ("asks", OutlineKind.Global),
            ("answers", OutlineKind.Global),
            ("Screen", OutlineKind.Type),
            ("Canvas", OutlineKind.Global),
            ("State", OutlineKind.Global),
            ("Frame", OutlineKind.Function),
            ("Tick", OutlineKind.Function),
            ("CanvasLook", OutlineKind.Fragment),
        }));
    }

    [Test]
    public void MarksCallsInListsAsStepsButNotInSystems()
    {
        const string frames = """
            singleton Count { uint n; }
            void Frame()
            {
                Update();
                ui.Layout();
            }
            void Update()
            {
                Helper();
                Count.n++;
            }
            void Helper() { }
            """;

        Assert.That(SlangOutline.ListStepLines(frames), Is.EqualTo(new[] { 3, 4 }));
    }
}
