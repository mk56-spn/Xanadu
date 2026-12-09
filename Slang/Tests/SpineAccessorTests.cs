using NUnit.Framework;
using Xanadu.Slang.Spine;
using XSlang;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Content reads and writes components through <c>get/has/at/set&lt;T&gt;(e)</c> (Docs/xslang/spine.md §10.4), in system
/// bodies and in helper functions alike, so it never sees how the world is stored.
/// </summary>
[TestFixture]
public sealed class SpineAccessorTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void AccessorsCompileInBodiesAndHelpers()
    {
        const string src = """
            component Node { uint parent; float2 size; }
            component Laid { float4 box; }
            tag Hovered;

            float2 grow(uint id, float by)
            {
                if (!has<Node>(id)) return float2(0.0, 0.0);
                at<Node>(id)->size *= by;
                Laid l = get<Laid>(id);
                l.box.zw += by;
                set<Laid>(id, l);
                return get<Node>(id).size;
            }

            system lay each entity e (in Node n)
            {
                float2 s = grow(e.id, has<Hovered>(e) ? 2.0 : 1.0);
                if (has<Node>(n.parent)) at<Node>(n.parent)->size += s;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("lay.xs", src)]);

        Assert.That(plan.Doll1Steps, Has.Count.EqualTo(1));
    }

    [Test]
    public void ATagHoldsNoValueToGet()
    {
        const string src = """
            component Node { uint parent; }
            tag Hovered;
            system look each entity e (in Node n) { uint x = get<Hovered>(e) ? 1u : 0u; }
            """;

        XsError error = Assert.Throws<XsError>(() => SpineBackend.Compile([("look.xs", src)]))!;
        Assert.That(error.Problem, Does.Contain("Hovered is a tag"));
    }
}
