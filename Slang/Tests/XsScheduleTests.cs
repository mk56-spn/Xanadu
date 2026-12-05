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
        [Default(3)] uniform int rounds;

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

        [Scale(0.5)] image float4 soft;
        image float4 sharp;
        [Default(0)] uniform int coarse;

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

    private const string Picking = """
        import xanadu;

        list float4 bars[256];
        block Commands next[1];

        system clear each i < 256 writes bars { bars[i] = 0; }
        system pick once writes next { next.set(0, 1, uint3(2, 1, 1)); next.use(1); }
        system cool after clear launched by next each i < 256 in groups of 32 writes bars { bars[i] = 1; }
        system warm after clear launched by next each i < 256 in groups of 32 writes bars { bars[i] = 2; }

        float4 shade(ItemInput i) { return bars[0]; }
        """;

    [Test]
    public void SystemsOneBlockLaunchesAreOnePickedStep()
    {
        StackBuild plan = Plan(Picking);
        BuildPicked picked = plan.Schedule.OfType<BuildPicked>().Single();
        Assert.That(picked.Passes.Select(pass => plan.Passes[pass].Name), Is.EqualTo(new[] { "cool", "warm" }));
        Assert.That(plan.Buffers[picked.Commands].Name, Is.EqualTo("next_words"));
        string[] order = [.. plan.Schedule.Select(step => step is BuildCall call ? plan.Passes[call.Pass].Name : step is BuildPicked ? "picked" : "")];
        Assert.That(System.Array.IndexOf(order, "picked"), Is.GreaterThan(System.Array.IndexOf(order, "pick")));
    }

    [Test]
    public void LaunchedByAnythingButCommandsIsRefused() =>
        Assert.That(() => Plan(Picking.Replace("launched by next each i < 256 in groups of 32 writes bars { bars[i] = 2; }", "launched by bars each i < 256 writes bars { bars[i] = 2; }")),
            Throws.InvalidOperationException.With.Message.Contains("isn't a block Commands"));

    private const string Round = """
        import xanadu;

        list float values[64];
        list float spare[64];

        system a repeat jump < 3 each i < 64 writes values { values[i] += 1; }
        system b after a repeat jump < 3 each i < 64 reads values writes spare { spare[i] = values[i]; }
        system c after b repeat jump < 3 each i < 64 reads spare writes values { values[i] = spare[i] * 0.5; }

        float4 shade(ItemInput i) { return values[0]; }
        """;

    [Test]
    public void SystemsOfOneRoundAreOneLoop()
    {
        StackBuild plan = Plan(Round);
        BuildLoop loop = plan.Schedule.OfType<BuildLoop>().Single();
        Assert.That(loop.Body.Cast<BuildCall>().Select(call => plan.Passes[call.Pass].Name), Is.EqualTo(new[] { "a", "b", "c" }));
    }
}
