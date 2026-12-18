using System.Linq;
using NUnit.Framework;
using XSlang;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Link and indexed components and their GPU index (Docs/xslang/spine.md §9.4h), on snippets written here.</summary>
[TestFixture]
public sealed class SpineIndexTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void LookupsBuildTheirIndexAtTheFramesStart()
    {
        const string src = """
            indexed component Team { uint team; }
            link component Owner { Entity target; }
            outbox uint seen[4];
            float indexOf(uint team, Entity owner)
            {
                return float(indexCount<Team>(team) + incomingCount<Owner>(owner));
            }
            system spawn_all once
            {
                Entity a = spawn;
                add Team(team: 2u) to a;
                Entity b = spawn;
                add Team(team: 2u) to b;
                add Owner(target: a) to b;
            }
            system count each i < 1
            {
                seen[0] = indexCount<Team>(2u);
                seen[1] = uint(indexValueCount<Team>());
                seen[2] = incomingCount<Owner>(indexEntity<Team>(2u, 0u));
                seen[3] = uint(incomingEntity<Owner>(indexEntity<Team>(2u, 0u), 0u).id);
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("team.xs", src)]);
        Assert.That(plan.Indexes.Select(i => i.Name), Is.EqualTo(new[] { "Team", "Owner" }));
        string teamBuild = SpineIndex.BuildStep("Team"), ownerBuild = SpineIndex.BuildStep("Owner");
        int cpu = plan.Doll1Steps.ToList().FindIndex(s => s.Name == SpineCpuComponents.Step);
        int teamAt = plan.Doll1Steps.ToList().FindIndex(s => s.Name == teamBuild);
        int ownerAt = plan.Doll1Steps.ToList().FindIndex(s => s.Name == ownerBuild);
        int countAt = plan.Doll1Steps.ToList().FindIndex(s => s.Name == "count");
        Assert.That(teamAt, Is.EqualTo(cpu + 1));
        Assert.That(ownerAt, Is.GreaterThan(teamAt));
        Assert.That(countAt, Is.GreaterThan(ownerAt));
        Assert.That(plan.Doll1Steps[teamAt].Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(plan.Doll1Steps[ownerAt].Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(plan.Doll1Steps[countAt].Shader.Spirv.Length, Is.GreaterThan(20));

        SpineIndexSlot team = plan.Indexes.Single(i => i.Name == "Team");
        Assert.That((team.Kind, team.ValueType, team.Capacity), Is.EqualTo((ComponentIndexKind.Value, "uint", SpineIndex.Capacity)));
        Assert.That(plan.Doll1Steps[teamAt].WritesSlots, Does.Contain(team.MetaBdaSlot));
        Assert.That(plan.Doll1Steps.Skip(teamAt).Take(ownerAt - teamAt).Any(s => s.WritesSlots.Contains(team.EntriesBdaSlot)), Is.True);
        Assert.That(plan.Doll1Steps.Skip(teamAt).Take(ownerAt - teamAt).Any(s => s.WritesSlots.Contains(team.SortBdaSlot)), Is.True);
        Assert.That(plan.Doll1Steps[countAt].ReadsSlots, Does.Contain(team.EntriesBdaSlot));
        Assert.That(plan.Uses["count"].Reads, Does.Contain("Team").And.Contain("Owner"));
    }

    [Test]
    public void AnIndexNothingReadsCostsNothing()
    {
        const string src = """
            indexed component Team { uint team; }
            link component Owner { Entity target; }
            component Item { float x; }
            system bump each entity e (inout Item i) { i.x += 1.0; }
            """;

        SpinePlan plan = SpineBackend.Compile([("team.xs", src)]);
        Assert.That(plan.Indexes, Is.Empty);
        Assert.That(plan.Doll1Steps.Select(s => s.Name), Does.Not.Contain(SpineIndex.BuildStep("Team")));
        Assert.That(plan.Components.Single(c => c.Name == "Team").Index, Is.EqualTo(ComponentIndexKind.Value));
        Assert.That(plan.Components.Single(c => c.Name == "Owner").Index, Is.EqualTo(ComponentIndexKind.Link));
    }

    [Test]
    public void AllValueTypesAndRangesCompile()
    {
        const string src = """
            indexed component Score { int score; }
            indexed component Weight { float weight; }
            indexed component Team { uint team; }
            link component Owner { Entity target; }
            system use_all each i < 1
            {
                float a = float(indexCount<Score>(-3));
                float b = float(indexRangeCount<Score>(-5, 5));
                float c = float(indexCount<Weight>(1.5));
                float d = float(indexRangeCount<Weight>(-1.0, 2.0));
                Entity e = indexRangeEntity<Weight>(-1.0, 2.0, 0u);
                Entity f = indexEntity<Score>(0, 0u);
                float g = float(indexValue<Score>(0u));
                float h = float(indexValue<Weight>(0u));
                uint t = indexValue<Team>(0u);
                float inc = float(incomingCount<Owner>(e));
                Entity j = indexValue<Owner>(0u);
                float k = float(incomingCount<Owner>(f) + incomingCount<Owner>(j));
                float l = a + b + c + d + g + h + float(t) + inc + k;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("types.xs", src)]);
        Assert.That(plan.Indexes.Select(i => i.Name), Is.EqualTo(new[] { "Score", "Weight", "Team", "Owner" }));
        Assert.That(plan.Doll1Steps.Single(s => s.Name == "use_all").Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void AFilteredQueryRunsOverTheIndexBucket()
    {
        const string src = """
            indexed component Team { uint team; }
            component Spot { float2 at; }
            tag Active;
            outbox uint seen[1];
            system read_team each entity e (in Team t, in Spot s) with Active where Team == 2u
            {
                seen[0] = t.team + uint(s.at.x);
            }
            system read_range each entity e (in Team t) where Team between 1u and 4u
            {
                seen[0] = t.team;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("team.xs", src)]);
        Doll1Step read = plan.Doll1Steps.Single(s => s.Name == "read_team");
        Assert.That(read.Args, Is.Not.Null);
        Assert.That(read.Shader.Spirv.Length, Is.GreaterThan(20));
        Assert.That(read.Args!.Spirv.Length, Is.GreaterThan(20));
        Assert.That(read.ReadsSlots, Does.Contain(plan.Indexes.Single().EntriesBdaSlot));
        string build = SpineIndex.BuildStep("Team");
        Assert.That(plan.Doll1Steps.ToList().FindIndex(s => s.Name == build), Is.LessThan(plan.Doll1Steps.ToList().FindIndex(s => s.Name == "read_team")));
        Assert.That(plan.Doll1Steps.Single(s => s.Name == "read_range").Args, Is.Not.Null);
    }

    [Test]
    public void WrongLookupsAreRefused()
    {
        const string decl = "indexed component Team { uint team; }\nlink component Owner { Entity target; }\ncomponent Plain { float x; }\n";
        var linkCount = Assert.Throws<XsError>(() => SpineBackend.Compile([("a.xs", decl + "system a each i < 1 { uint n = indexCount<Owner>(FinalFrame); }")]));
        Assert.That(linkCount!.Message, Does.Contain("is a link component").And.Contain("incomingCount"));
        var valueIncoming = Assert.Throws<XsError>(() => SpineBackend.Compile([("a.xs", decl + "system a each i < 1 { uint n = incomingCount<Team>(FinalFrame); }")]));
        Assert.That(valueIncoming!.Message, Does.Contain("is an indexed component"));
        var plain = Assert.Throws<XsError>(() => SpineBackend.Compile([("a.xs", decl + "system a each i < 1 { uint n = indexCount<Plain>(0u); }")]));
        Assert.That(plain!.Message, Does.Contain("isn't an indexed or link component"));
    }

    [Test]
    public void TheBuiltInLinksAreLinkComponents()
    {
        const string src = """
            system read_targets each i < 1
            {
                uint n = incomingCount<Target>(FinalFrame);
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("links.xs", src)]);
        foreach (string name in new[] { SpineLinks.Target, SpineLinks.Reads, SpineLinks.Material, SpineLinks.Theme })
        {
            SpineComponentSlot slot = plan.Components.Single(c => c.Name == name);
            Assert.That((slot.Index, slot.IndexField, slot.IndexValueType), Is.EqualTo((ComponentIndexKind.Link, "target", "Entity")));
            Assert.That((slot.Fields.ContainsKey("target"), slot.Stride), Is.EqualTo((true, 8)));
        }
        Assert.That(plan.Indexes.Select(i => i.Name), Is.EqualTo(new[] { SpineLinks.Target }));
        Assert.That(plan.Components.Single(c => c.Name == SpineLinks.Order).Index, Is.EqualTo(ComponentIndexKind.None));
    }
}
