using System.Linq;
using NUnit.Framework;

namespace XSlang.Tests;

/// <summary>Typed events: their declarations, <c>each event h of Event</c> and the <c>emit</c> statement.</summary>
public sealed class EventTests
{
    private static XsFile Parse(string text) => Parser.ParseFile("t.xs", text);

    private static XsFile Linted(string text) => Parser.Parse([("t.xs", text)]).Files[0];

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
    public void EachEventAndEmitStatementsParse()
    {
        XsFile file = Parse("""
            event Hit { Entity target; float damage; }
            system take_hits each event h of Hit { float d = h.damage; }
            system fire each i < 4 { emit Hit(target: Entity{ 1u, 1u }, damage: 2.0); }
            """);
        var take = (SystemItem)file.Items[1];
        Assert.That(take.Domain, Is.EqualTo(new EventDomain("h", "Hit")));
        var fire = (SystemItem)file.Items[2];
        Statement emit = fire.Statements.Single();
        Assert.That(emit.Kind, Is.EqualTo(StatementKind.Emit));
        Assert.That(emit.At.Of(file.Text), Does.StartWith("emit Hit("));
    }

    [Test]
    public void EmitInAFragmentGeometryOrCornerSystemIsAnError()
    {
        const string hit = "event Hit { float damage; }\ncomponent T { float x; }\n";
        var fragment = Assert.Throws<XsError>(() => Linted(hit + "system look each fragment px of entity e (in T t) { emit Hit(damage: 1.0); merge float4(1.0, 1.0, 1.0, 1.0) into e.target; }"));
        Assert.That(fragment!.Message, Does.Contain("Doll 1").And.Contain("emit"));
        var geometry = Assert.Throws<XsError>(() => Linted(hit + "system geo each meshlet m (3 corners, 1 triangle) of entity e (in T t) { emit Hit(damage: 1.0); raster m; }"));
        Assert.That(geometry!.Message, Does.Contain("Doll 1").And.Contain("emit"));
        var corner = Assert.Throws<XsError>(() => Linted(hit + "system corners each corner c < 6 of T p of entity e { emit Hit(damage: 1.0); }"));
        Assert.That(corner!.Message, Does.Contain("Doll 1").And.Contain("emit"));
    }

    [Test]
    public void UnknownEventsAreRefused()
    {
        Assert.That(() => Linted("system take each event h of Nope { }"), Throws.InstanceOf<XsError>().With.Message.Contains("isn't an event"));
        Assert.That(() => Linted("system fire each i < 4 { emit Nope(); }"), Throws.InstanceOf<XsError>().With.Message.Contains("isn't an event"));
    }

    [Test]
    public void ALocalNamedEmitIsNotAnEmitStatement()
    {
        XsFile file = Parse("""
            system run once
            {
                uint emit = 0u;
                emit = emit + 1u;
                if (emit > 2u) emit = 0u;
            }
            """);
        Assert.That(((SystemItem)file.Items.Single()).Statements, Is.Empty);
    }
}
