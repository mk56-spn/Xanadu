using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>How XSlang orders a stack's systems: readers after writers, and <c>after</c> between two writers of one thing.</summary>
[TestFixture]
public sealed class XsOrderTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static string[] Order(string source)
    {
        StackBuild plan = SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)])).Build!.Shape;
        return [.. plan.Schedule.OfType<BuildCall>().Select(call => plan.Passes[call.Pass].Name)];
    }

    private const string Counting = """
        import xanadu;

        list float values[64];
        resource uint total;

        system tally AFTER_TALLY each i < 64 writes total
        {
            InterlockedAdd(total, 1);
        }

        system reset AFTER_RESET each i < 64 writes values, total
        {
            values[i] = 0;
            if (i == 0)
                total = 0;
        }

        system fill after tally each i < 64 reads total writes values
        {
            values[i] = total;
        }

        float4 shade(ItemInput i) { return values[0]; }
        """;

    [Test]
    public void AfterOrdersWritersDirectlyOrThroughOthers() =>
        Assert.That(Order(Counting.Replace("AFTER_TALLY", "after reset").Replace("AFTER_RESET", "")), Is.EqualTo(new[] { "reset", "tally", "fill" }));

    [Test]
    public void AReaderPutBeforeAWriterReadsWhatItWillChange() =>
        Assert.That(Order(Counting.Replace("AFTER_TALLY", "after reset").Replace("AFTER_RESET", "after fill").Replace("system fill after tally each", "system fill each")),
            Is.EqualTo(new[] { "fill", "reset", "tally" }));

    [Test]
    public void TwoWritersWithNothingBetweenThemAreRefused() =>
        Assert.That(() => Order(Counting.Replace("AFTER_TALLY", "").Replace("AFTER_RESET", "")),
            Throws.InvalidOperationException.With.Message.Contains("say which goes first with after"));

    [Test]
    public void AfterAnUnknownSystemIsRefused() =>
        Assert.That(() => Order(Counting.Replace("AFTER_TALLY", "after resets").Replace("AFTER_RESET", "")),
            Throws.InvalidOperationException.With.Message.Contains("resets, which isn't a system"));
}
