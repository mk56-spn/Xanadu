using System.Linq;
using NUnit.Framework;
using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Events and indexed and link components: how they are written, and what their declarations refuse.</summary>
public sealed class FrameDeclarationTests
{
    private static XsFile Parse(string text) => FrameParser.ParseFile("t.xs", text, []);

    [Test]
    public void EventsParseWithAndWithoutACapacity()
    {
        XsFile file = Parse("""
            event Hit { Entity target; float damage; }
            public event Ping[64] { uint at; }
            """);
        var hit = (EventItem)file.Items[0];
        Assert.That((hit.Name, hit.IsPublic, hit.Capacity), Is.EqualTo(("Hit", false, (string?)null)));
        Assert.That(hit.Body.Of(file.Text).Trim(), Is.EqualTo("Entity target; float damage;"));
        var ping = (EventItem)file.Items[1];
        Assert.That((ping.Name, ping.IsPublic, ping.Capacity), Is.EqualTo(("Ping", true, "64")));
    }

    [Test]
    public void IndexedAndLinkComponentsParse()
    {
        XsFile file = Parse("""
            indexed component Team { uint team; }
            public link component Owner { Entity target; }
            indexed component Depth { int depth = 3; }
            """);
        Assert.That(file.Items.Cast<ComponentItem>().Select(c => (c.Name, c.IsPublic, c.Index)), Is.EqualTo(new[]
        {
            ("Team", false, ComponentIndexKind.Value), ("Owner", true, ComponentIndexKind.Link), ("Depth", false, ComponentIndexKind.Value),
        }));
    }

    [TestCase("indexed component Team { uint team; float weight; }", "one uint, int or float field")]
    [TestCase("indexed component Team { Entity team; }", "one uint, int or float field")]
    [TestCase("link component Owner { uint target; }", "one Entity field")]
    [TestCase("event Spawned { uint at; }", "is the engine's")]
    [TestCase("event Deleted { uint at; }", "is the engine's")]
    [TestCase("event RelationAdded { uint at; }", "is the engine's")]
    public void ADeclarationThatCantBeIsRefused(string declaration, string problem) =>
        Assert.That(FrameCompiler.CompileFrontEnd([("t.xs", declaration)], []).Problems.Single().Problem, Does.Contain(problem));
}
