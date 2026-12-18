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

    [Test]
    public void ChangeEventDomainsParse()
    {
        XsFile file = Parse("""
            component Health { float value; }
            tag Frozen;
            relation Buff by kind { uint kind; float left; }
            system a each event s of Spawned { }
            system b each event s of Despawned { }
            system c each event h of Added<Health> { }
            system d each event h of Removed<Health> { }
            system e each event t of TagAdded<Frozen> { }
            system f each event t of TagRemoved<Frozen> { }
            system g each event b of RelationAdded<Buff> { }
            system h each event b of RelationRemoved<Buff> { }
            """);
        Assert.That(((SystemItem)file.Items[3]).Domain, Is.EqualTo(new ChangeEventDomain("s", ChangeEventKind.Spawned)));
        Assert.That(((SystemItem)file.Items[4]).Domain, Is.EqualTo(new ChangeEventDomain("s", ChangeEventKind.Despawned)));
        Assert.That(((SystemItem)file.Items[5]).Domain, Is.EqualTo(new ChangeEventDomain("h", ChangeEventKind.Added, "Health")));
        Assert.That(((SystemItem)file.Items[6]).Domain, Is.EqualTo(new ChangeEventDomain("h", ChangeEventKind.Removed, "Health")));
        Assert.That(((SystemItem)file.Items[7]).Domain, Is.EqualTo(new ChangeEventDomain("t", ChangeEventKind.TagAdded, "Frozen")));
        Assert.That(((SystemItem)file.Items[8]).Domain, Is.EqualTo(new ChangeEventDomain("t", ChangeEventKind.TagRemoved, "Frozen")));
        Assert.That(((SystemItem)file.Items[9]).Domain, Is.EqualTo(new ChangeEventDomain("b", ChangeEventKind.RelationAdded, "Buff")));
        Assert.That(((SystemItem)file.Items[10]).Domain, Is.EqualTo(new ChangeEventDomain("b", ChangeEventKind.RelationRemoved, "Buff")));
    }

    [Test]
    public void ChangeEventSubjectsMustBeDeclaredOfTheRightKind()
    {
        const string decls = "component Health { float value; }\ntag Frozen;\nrelation Buff by kind { uint kind; }\n";
        Assert.That(() => Linted(decls + "system a each event h of Added<Frozen> { }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("TagAdded<Frozen>"));
        Assert.That(() => Linted(decls + "system a each event h of Removed<Nope> { }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("isn't a component"));
        Assert.That(() => Linted(decls + "system a each event t of TagAdded<Health> { }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("Added<Health>"));
        Assert.That(() => Linted(decls + "system a each event t of TagRemoved<Nope> { }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("isn't a tag"));
        Assert.That(() => Linted("system a each event h of Added { }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("Added<Name>"));
        Assert.That(() => Linted(decls + "system a each event b of RelationAdded<Buff> { }"), Throws.Nothing);
        Assert.That(() => Linted(decls + "system a each event b of RelationRemoved<Buff> { }"), Throws.Nothing);
        Assert.That(() => Linted(decls + "system a each event b of RelationAdded<Health> { }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("isn't a relation"));
        Assert.That(() => Linted(decls + "system a each event b of Added<Buff> { }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("RelationAdded<Buff>"));
        Assert.That(() => Linted(decls + "system a each event b of RelationRemoved<Buff> { }"), Throws.Nothing);
    }

    [Test]
    public void ChangeEventNamesAreReservedForEvents()
    {
        Assert.That(() => Linted("event Spawned { uint at; }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("built-in change event"));
        Assert.That(() => Linted("component Frozen { float x; } tag Items; event TagAdded { uint at; }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("built-in change event"));
        Assert.That(() => Linted("relation Buff by kind { uint kind; } event RelationAdded { uint at; }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("built-in change event"));
        Assert.That(() => Linted("relation Buff by kind { uint kind; } event RelationRemoved { uint at; }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("built-in change event"));
    }
    [Test]
    public void BuiltInChangeEventsCannotBeEmitted()
    {
        Assert.That(() => Linted("component Health { float value; }\nsystem a each event h of Added<Health> { emit Spawned(); }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("built-in change event"));
    }
}
