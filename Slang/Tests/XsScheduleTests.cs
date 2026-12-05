using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XSlang's schedule beyond data order: <c>repeat r &lt; n</c>, <c>when v</c> on systems and present, and frame draws after present.</summary>
[TestFixture]
public sealed class XsScheduleTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static StackBuild Plan(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)])).Build!.Shape;

    private const string Rounds = """
        import xanadu;

        list float values[2 * 64];
        uniform int rounds = 3;

        system fill each i < 64 writes values
        {
            values[i] = i;
        }

        system blur after fill repeat r < rounds each i < 64 writes values
        {
            uint from = (r & 1) * 64, to = (1 - (r & 1)) * 64;
            values[to + i] = values[from + i] * 0.5;
        }

        float4 shade(ItemInput i) { return values[0]; }
        """;

    [Test]
    public void ARepeatIsALoopHandingItsRound()
    {
        StackBuild plan = Plan(Rounds);
        BuildLoop loop = plan.Schedule.OfType<BuildLoop>().Single();
        Assert.That(loop.Variable, Is.EqualTo("r"));
        BuildCall call = (BuildCall)loop.Body.Single();
        Assert.That(plan.Passes[call.Pass].Name, Is.EqualTo("blur"));
        Assert.That(plan.Passes[call.Pass].Parameters.Select(parameter => parameter.Name), Is.EqualTo(new[] { "r" }));
        Assert.That(call.Arguments, Has.Length.EqualTo(1));
    }

    [Test]
    public void ARepeatOverPixelsIsRefused() =>
        Assert.That(() => Plan("""
            import xanadu;
            image float4 shown;
            system paint repeat r < 2 each pixel px in shown { px.value = r; }
            present(shown);
            """), Throws.InvalidOperationException.With.Message.Contains("repeats, which is built for systems over numbers"));

    private const string Either = """
        import xanadu;

        image float4 soft scale 0.5;
        image float4 sharp;
        uniform int coarse = 0;

        system blur each pixel px in soft { px.value = 1; }
        system edge when coarse == 0 each pixel px in sharp reads soft { px.value = soft[px.at / 2]; }

        system band once
        {
            ItemVertex corner(uint k) { return item.corner(k); }
            raster 4 corners of corner as strip
            each fragment ItemInput f { merge float4(1, 1, 1, 0.5) into frame; }
        }

        present(soft) when coarse != 0;
        present(sharp) when coarse == 0;
        """;

    [Test]
    public void WhenBranchesSystemsAndPresents()
    {
        StackBuild plan = Plan(Either);
        string[] branched = [.. plan.Schedule.OfType<BuildBranch>().Select(branch => branch.Yes.Single() switch
        {
            BuildCall call => plan.Passes[call.Pass].Name,
            BuildDraw draw => plan.Passes[draw.Pass].Name,
            _ => "",
        })];
        Assert.That(branched, Is.EquivalentTo(new[] { "edge", "present_soft", "present_sharp" }));
    }

    [Test]
    public void AFrameDrawLandsOnWhatIsPresented()
    {
        StackBuild plan = Plan(Either);
        string[] order = [.. plan.Schedule.Select(step => step switch
        {
            BuildBranch { Yes: [BuildDraw draw] } => plan.Passes[draw.Pass].Name,
            BuildDraw draw => plan.Passes[draw.Pass].Name,
            _ => "",
        })];
        Assert.That(System.Array.IndexOf(order, "band"), Is.GreaterThan(System.Array.IndexOf(order, "present_sharp")));
    }
}
