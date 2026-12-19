using System.Linq;
using NUnit.Framework;
using XSlang;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>How the Spine orders Doll 1 systems: <c>after</c> and event edges are the author's; data flow between two
/// writers of one thing keeps author order only where it doesn't reverse them.</summary>
[TestFixture]
public sealed class SpineOrderTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static string[] Order(string src) => [.. SpineBackend.Compile([("order.xs", src)]).Doll1Steps.Select(step => step.Name)];

    [Test]
    public void AfterWinsOverAuthorOrderBetweenTwoWriters()
    {
        const string src = """
            outbox uint seen[1];
            system second after first once { seen[0] = 2u; }
            system first once { seen[0] = 1u; }
            """;
        string[] order = Order(src);
        Assert.That(order.ToList().IndexOf("first"), Is.LessThan(order.ToList().IndexOf("second")));
    }

    [Test]
    public void AnEventConsumerWrittenFirstStillReceivesAnEmitterOrderedAfterALaterWriter()
    {
        // `receive` is written before `send`, and both write `seen`: author order alone would put `receive` first, against the
        // event edge tell -> sort -> hear, and `send` must also follow `start`, written last.
        const string src = """
            event Ping { uint value; }
            outbox uint seen[2];
            system receive each event p of Ping { seen[1] = p.value; }
            system send after start once { seen[0] = 1u; emit Ping(value: 3u); }
            system start once { seen[0] = 0u; seen[1] = 0u; }
            """;
        var order = Order(src).ToList();
        Assert.That(order.IndexOf("start"), Is.LessThan(order.IndexOf("send")));
        Assert.That(order.IndexOf("send"), Is.LessThan(order.IndexOf(SpineEvents.SortStep("Ping"))));
        Assert.That(order.IndexOf(SpineEvents.SortStep("Ping")), Is.LessThan(order.IndexOf("receive")));
    }

    [Test]
    public void ACycleOfAftersIsAnError()
    {
        const string src = """
            outbox uint seen[1];
            system ping after pong once { seen[0] = 1u; }
            system pong after ping once { seen[0] = 2u; }
            """;
        var error = Assert.Throws<XsError>(() => Order(src));
        Assert.That(error!.Message, Does.Contain("ordering cycle").And.Contain("ping").And.Contain("pong"));
    }
}
