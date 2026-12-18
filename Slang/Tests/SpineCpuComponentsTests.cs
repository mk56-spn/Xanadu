using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>The plan's own steps: every step but the one every plan gets to play the CPU's component writes back.</summary>
internal static class SpinePlanSteps
{
    public static List<Doll1Step> OwnSteps(this SpinePlan plan) =>
        [.. plan.Doll1Steps.Where(s => s.Name != SpineCpuComponents.Step)];
}

/// <summary>
/// The CPU writes components by name (Docs/xslang/spine.md §8.6): every plan gets the records and words inboxes and a
/// first step that plays them back, and knows where each component's fields sit in its row.
/// </summary>
[TestFixture]
public sealed class SpineCpuComponentsTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Src = """
        component Tint { float4 colour; float pixels; uint2 cell; int signed; }
        tag Lit;

        system fade
            each entity e (inout Tint t)
        {
            t.colour.a *= 0.5;
        }
        """;

    [Test]
    public void EveryPlanPlaysTheCpusWritesBackFirst()
    {
        SpinePlan plan = SpineBackend.Compile([("tint.xs", Src)]);

        Assert.That(plan.Doll1Steps[0].Name, Is.EqualTo(SpineCpuComponents.Step));
        Assert.That(plan.Doll1Steps[0].Records, Is.True);
        SpineInboxSlot records = plan.Inboxes.Single(i => i.Name == SpineCpuComponents.Records);
        Assert.That(records.Stride, Is.EqualTo(Unsafe.SizeOf<SpineCpuRecord>()));
        Assert.That(plan.Inboxes.Single(i => i.Name == SpineCpuComponents.Words).Stride, Is.EqualTo(4));
    }

    [Test]
    public void AComponentsFieldsAreFoundByName()
    {
        SpinePlan plan = SpineBackend.Compile([("tint.xs", Src)]);

        SpineComponentSlot tint = plan.Components.Single(c => c.Name == "Tint");
        Assert.That(tint.Fields["colour"], Is.EqualTo(new SpineFieldSlot(0, 16)));
        Assert.That(tint.Fields["pixels"], Is.EqualTo(new SpineFieldSlot(16, 4)));
        Assert.That(tint.Fields["cell"], Is.EqualTo(new SpineFieldSlot(20, 8, Whole: true)));
        Assert.That(tint.Fields["signed"], Is.EqualTo(new SpineFieldSlot(28, 4, Whole: true, Signed: true)));
        Assert.That(tint.Stride, Is.EqualTo(32));
    }
}
