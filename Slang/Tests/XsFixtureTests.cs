using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XSlang's <c>fixture name { … }</c>: the host's inputs written in the stack, run only when the IDE asks.</summary>
[TestFixture]
public sealed class XsFixtureTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Hosted = """
        import xanadu;

        struct Shown { float2 at; float4 colour; };
        inbox Shown looks;
        outbox uint seen[];
        [Default(0)] uniform int lookCount;
        uniform float2 shift;

        system count once out seen
        {
            seen[0] = uint(lookCount);
        }

        system placed each n < lookCount in looks
        {
            ItemVertex corner(uint k)
            {
                ItemVertex v = item.corner(k);
                v.position += looks[n].at + shift;
                return v;
            }
            raster 4 corners of corner as strip

            each fragment ItemInput f
            {
                merge looks[n].colour into frame;
            }
        }
        """;

    private const string Fixture = """
        fixture three
        {
            lookCount = 3;
            shift = float2(4, 5);
            looks[3];
            seen[2];

            system lay each i < 3 out looks
            {
                Shown s;
                s.at = float2(i * 10, 0);
                s.colour = float4(1);
                looks[i] = s;
            }
        }
        """;

    private static string Composed() =>
        ShaderStack.Compose("xs", [new StackFile("graph.xs", Hosted), new StackFile("fixture.xs", Fixture)]);

    private static StackBuild Plan(string body) => SlangShaders.CompileEffectBody("xs", body).Build!.Shape;

    [Test]
    public void UnaskedTheFixtureIsGone()
    {
        StackBuild plan = Plan(Composed());

        Assert.That(plan.Passes.Select(pass => pass.Name), Does.Not.Contain("lay"));
        Assert.That(plan.Buffers.Single(buffer => buffer.Name == "looks").Host);
        Assert.That(plan.Buffers.Single(buffer => buffer.Name == "seen").HostSized);
    }

    [Test]
    public void OnRequestItFillsTheHostsListsAtItsSizes()
    {
        StackBuild plan = Plan(FixtureNodes.Request(Composed(), "three"));

        Assert.That(plan.Passes.Select(pass => pass.Name), Does.Contain("lay"));
        BuildBuffer looks = plan.Buffers.Single(buffer => buffer.Name == "looks");
        Assert.That((looks.Host, looks.Cached, looks.Count), Is.EqualTo((false, true, 3L)));
        Assert.That(plan.Buffers.Single(buffer => buffer.Name == "seen").Count, Is.EqualTo(2));
    }

    [Test]
    public void ItsValuesAreTheUniformsStartingValues()
    {
        ShaderParam[] values = SlangShaders.CompileEffectBody("xs", FixtureNodes.Request(Composed(), "three")).Params;

        Assert.That(values.Single(value => value.Name == "lookCount").Default.X, Is.EqualTo(3));
        Assert.That(values.Single(value => value.Name == "shift").Default, Is.EqualTo(new System.Numerics.Vector4(4, 5, 0, 0)));
    }

    [Test]
    public void TheIdeListsIt() =>
        Assert.That(FixtureNodes.Of(Composed()).Single(), Is.EqualTo(new StackFixture("three", [("looks", "3"), ("seen", "2")]))
            .Using<StackFixture>((a, b) => a.Name == b.Name && a.Sizes.SequenceEqual(b.Sizes)));

    [Test]
    public void SizingWhatTheStackDoesntDeclareIsRefused() =>
        Assert.That(() => Plan(FixtureNodes.Request(ShaderStack.Compose("xs",
                [new StackFile("graph.xs", Hosted), new StackFile("fixture.xs", Fixture.Replace("seen[2];", "missing[2];"))]), "three")),
            Throws.InstanceOf<System.Exception>().With.Message.Contains("sizes missing, which the stack doesn't declare"));
}
