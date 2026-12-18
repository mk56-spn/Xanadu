using System.Linq;
using NUnit.Framework;
using XSlang;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>The entity tree on the Spine (Docs/xslang/spine.md §9.4e), on snippets written here.</summary>
[TestFixture]
public sealed class SpineTreeTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Tree = """
        component Box { float2 size; }
        outbox uint seen[4];
        system build each i < 4
        {
            let root = spawn;
            add Box(size: float2(1.0, 1.0)) to root;
            let a = spawn;
            add Box(size: float2(2.0, 2.0)) to a;
            add child a to root;
            let b = spawn;
            add child b to root at 0u;
            remove child a from root;
            add child a to b.id;
        }
        system read each entity e (in Box box)
        {
            Entity up = parentOf(e);
            if (up is none) seen[0] = childCount(e);
            for (uint i = 0u; i < childCount(e); i++)
                seen[1] += childAt(e, i).id + childIndex(childAt(e, i));
            seen[2] = treeChanges;
        }
        """;

    [Test]
    public void TreeStatementsRecordAndReadsCompile()
    {
        SpinePlan plan = SpineBackend.Compile([("tree.xs", Tree)]);
        Doll1Step build = plan.Doll1Steps.Single(step => step.Name == "build");
        Assert.That(build.Records, Is.True, "a tree change is a structural command: playback runs after the step");
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "read").Records, Is.False);
        Assert.That(build.Shader.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void EveryFormTakesEntitiesOrIdsAndAnyIndexExpression()
    {
        const string src = """
            component Box { float2 size; }
            system move each entity e (in Box box)
            {
                list uint ids[8];
                uint slot = e.id % 3u;
                add child e to ids[slot] at slot + 1u;
                add child e.id to parentOf(e);
                remove child e from ids[0];
                Entity at = childAt(e, 0u);
                if (!(at is none)) add child at to e at childCount(e) - 1u;
            }
            """;

        SpinePlan plan = SpineBackend.Compile([("move.xs", src)]);
        Assert.That(plan.Doll1Steps.Single(step => step.Name == "move").Records, Is.True);
    }

    [Test]
    public void AChildStatementWithoutItsParentIsAnError()
    {
        const string src = """
            component Box { float2 size; }
            system bad each entity e (in Box box) { add child e; }
            """;
        var error = Assert.Throws<XsError>(() => SpineBackend.Compile([("bad.xs", src)]));
        Assert.That(error!.Message, Does.Contain("add child c to p"));
    }

    [Test]
    public void ThePlaybackCarriesTheTreesPhasesAndTheWorldItsRows()
    {
        SpinePlan plan = SpineBackend.Compile([("tree.xs", Tree)]);
        SpineWorldLayout w = plan.World;
        Assert.That(w.TreeRows, Is.LessThan(w.QueryState), "the tree's rows are kept when a world is copied whole");
        Assert.That(w.TreeEntries, Is.GreaterThanOrEqualTo(2 * w.Commands));
        Assert.That(w.TreeEntries & (w.TreeEntries - 1), Is.Zero, "the entries sort is bitonic: a power of two");
        Assert.That(w.Bytes, Is.GreaterThan(w.Pool));
    }
}
