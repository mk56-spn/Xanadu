using System.Linq;
using NUnit.Framework;

namespace XSlang.Tests;

/// <summary>Indexed and link components and <c>where</c> value filters on queries.</summary>
public sealed class IndexTests
{
    private static XsFile Parse(string text) => Parser.ParseFile("t.xs", text);

    private static XsFile Linted(string text) => Parser.Parse([("t.xs", text)]).Files[0];

    [Test]
    public void IndexedAndLinkComponentsParse()
    {
        XsFile file = Parse("""
            indexed component Team { uint team; }
            public link component Owner { Entity target; }
            indexed component Depth { int depth = 3; }
            """);
        var team = (ComponentItem)file.Items[0];
        Assert.That((team.Name, team.IsPublic, team.Index), Is.EqualTo(("Team", false, ComponentIndexKind.Value)));
        Assert.That(team.Body.Of(file.Text).Trim(), Is.EqualTo("uint team;"));
        var owner = (ComponentItem)file.Items[1];
        Assert.That((owner.Name, owner.IsPublic, owner.Index), Is.EqualTo(("Owner", true, ComponentIndexKind.Link)));
        Assert.That(((ComponentItem)file.Items[2]).Index, Is.EqualTo(ComponentIndexKind.Value));
    }

    [Test]
    public void IndexedAndLinkComponentsNeedOneRightField()
    {
        Assert.That(() => Linted("indexed component Team { uint team; float weight; }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("one uint, int or float field"));
        Assert.That(() => Linted("indexed component Team { Entity team; }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("uint, int or float"));
        Assert.That(() => Linted("link component Owner { uint target; }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("one Entity field"));
        Assert.That(() => Linted("indexed component Team { uint team; }"), Throws.Nothing);
        Assert.That(() => Linted("public link component Owner { Entity target; }"), Throws.Nothing);
    }

    [Test]
    public void WhereFiltersParse()
    {
        XsFile file = Parse("""
            indexed component Team { uint team; }
            link component Owner { Entity target; }
            system exact each entity e (in Team t) where Team == 2u { uint x = t.team; }
            system ranged each entity e (in Team t) where Team between 1u and 4u { uint x = t.team; }
            system linked each entity e (in Owner o) with Active where Owner == FinalFrame { }
            """);
        var exact = (EntityDomain)((SystemItem)file.Items[2]).Domain;
        Assert.That(exact.Where, Is.EqualTo(new ValueFilter("Team", "2u")));
        var ranged = (EntityDomain)((SystemItem)file.Items[3]).Domain;
        Assert.That(ranged.Where, Is.EqualTo(new ValueFilter("Team", null, "1u", "4u")));
        Assert.That(ranged.Where!.IsRange, Is.True);
        var linked = (EntityDomain)((SystemItem)file.Items[4]).Domain;
        Assert.That((linked.With, linked.Where), Is.EqualTo((new[] { "Active" }, new ValueFilter("Owner", "FinalFrame"))));
    }

    [Test]
    public void WhereMustNameAnIndexedComponentAndOneKey()
    {
        const string decl = "indexed component Team { uint team; }\nlink component Owner { Entity target; }\ntag Active;\n";
        Assert.That(() => Linted(decl + "system a each entity e with Active where Nope == 2u { }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("isn't an indexed or link component"));
        Assert.That(() => Linted(decl + "system a each entity e (in Team t) where Team between 1u and 4u and t.team == 2u { }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("takes no entity or column name"));
        Assert.That(() => Linted(decl + "system a each entity e (in Owner o) where Owner between 1u and 4u { }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("between filter"));
        Assert.That(() => Linted(decl + "system a each entity e (in Team t) where Team == t.team { }"),
            Throws.InstanceOf<XsError>().With.Message.Contains("takes no entity or column name"));
        Assert.That(() => Linted(decl + "system a each entity e (in Team t) where Team == 2u { }"), Throws.Nothing);
    }
}
