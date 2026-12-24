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
        void Frame() { Build(); Read(); }
        [Threads(4)] void Build(uint i)
        {
            Entity root = cmd.Spawn(Box(float2(1.0, 1.0)));
            Entity a = cmd.Spawn(Box(float2(2.0, 2.0)));
            cmd.AddChild(root, a);
            Entity b = cmd.Spawn(Box(float2(3.0, 3.0)));
            cmd.AddChild(root, b, 0);
            cmd.RemoveChild(root, a);
            cmd.AddChild(b, a);
        }
        void Read(Entity e, in Box box)
        {
            Entity up = parentOf(e);
            if (up == ENTITY_NONE) seen[0] = childCount(e);
            for (uint i = 0; i < childCount(e); i++)
                seen[1] += childAt(e, i).id + childIndex(childAt(e, i));
            seen[2] = treeChanges;
        }
        """;

    [Test]
    public void TreeStatementsRecordAndReadsCompile()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("tree.xs", Tree)]);
        Doll1Step build = plan.Doll1Steps.Single(step => step.Name.StartsWith("Build__"));
        Assert.That(build.Records, Is.True, "a tree change is a structural command: playback runs after the step");
        Assert.That(plan.Doll1Steps.Single(step => step.Name.StartsWith("Read__")).Records, Is.False);
        Assert.That(build.Shader.Spirv.Length, Is.GreaterThan(20));
    }
}
