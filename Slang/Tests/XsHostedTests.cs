using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>
/// What a hosted stack (the canvas) needs, through the compile: a draw whose copies the host gives, groups the GPU
/// counts, a <c>when</c> that reads its round, textures, and a fixture saying a draw's copies and screen.
/// </summary>
[TestFixture]
public sealed class XsHostedTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source, string? fixture = null)
    {
        string body = ShaderStack.Compose("xs", fixture is null
            ? [new StackFile("graph.xs", source)]
            : [new StackFile("graph.xs", source), new StackFile("fixture.xs", fixture)]);
        return SlangShaders.CompileEffectBody("xs", fixture is null ? body : FixtureNodes.Ask(body, "four"));
    }

    private const string Hosted = """
        import xanadu;

        [Default(0)] uniform uint levels;
        [Default(0)] uniform uint marked;
        list float4 spots[];
        list uint tally[1];

        system count once writes tally { tally[0] = 2; }

        system spread after count each i in tally groups of 64 reads tally writes spots { spots[i] = float4(i); }

        system level after spread repeat d < levels when (marked & (1u << d)) != 0 each i < 64 writes spots { spots[i].x += d; }

        system dots after level each k given by host reads spots
        {
            ItemVertex corner(uint n) { ItemVertex v = item.corner(n); v.position += spots[k].xy; return v; }
            raster 4 corners of corner as strip

            each fragment ItemInput f
            {
                merge float4(1) into frame;
            }
        }
        """;

    [Test]
    public void TheHostGivesADrawsCopies() =>
        Assert.That(Compile(Hosted).Build!.Shape.Passes.Single(pass => pass.Name == "dots").Copies, Is.Null);

    [Test]
    public void GroupsCountedOnTheGpuAreAnIndirectDispatch()
    {
        BuildPass spread = Compile(Hosted).Build!.Shape.Passes.Single(pass => pass.Name == "spread");
        Assert.That((spread.Threads, spread.GroupsName, spread.Over), Is.EqualTo((64, "tally", (BuildExpression?)null)));
    }

    [Test]
    public void WhenOnARepeatAsksEachRound()
    {
        BuildLoop loop = Compile(Hosted).Build!.Shape.Schedule.OfType<BuildLoop>().Single();
        Assert.That(loop.Body.Single(), Is.InstanceOf<BuildBranch>());
    }

    [Test]
    public void HostCopiesOnASystemThatDoesntDrawAreRefused() =>
        Assert.That(() => Compile("import xanadu;\nlist float4 spots[4];\nsystem s each k given by host writes spots { spots[k] = 0; }\n"),
            Throws.InvalidOperationException.With.Message.Contains("given by the host, which is for draws"));

    [Test]
    public void TexturesAreTheHostsSamplersInOrder()
    {
        CompiledShader compiled = Compile("import xanadu;\ntexture notes;\n[Layers] texture pages;\n"
            + "float4 shade(ItemInput i) { return notes.Sample(i.uv) * pages.Sample(float3(i.uv, 0)); }\n");
        Assert.That(compiled.Samplers.Skip(3).Take(2), Is.EqualTo(new[] { "notes", "pages" }));
    }

    [Test]
    public void AFixtureSaysADrawsCopiesAndScreen()
    {
        const string fixture = """
            fixture four
            {
                dots.copies = 4;
                dots.screen = float2(640, 360);
                spots[4];
            }
            """;
        StackBuild plan = Compile(Hosted, fixture).Build!.Shape;
        BuildPass dots = plan.Passes.Single(pass => pass.Name == "dots");
        Assert.That(dots.Copies, Is.Not.Null);
    }
}
