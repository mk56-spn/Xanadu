using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>
/// <c>[System]</c>s lower to passes: components as parameters read their columns, <c>out</c> ones write theirs, tags
/// filter rows, and a system running down the tree loops its call over the levels; lines stay where they were.
/// </summary>
[TestFixture]
public sealed class BuildSystemsTests
{
    private const string Rows = """
        typealias Position = float2;
        typealias Speed = float2;
        typealias Moving = uint;
        typealias Depth = uint;
        typealias Size = float2;
        typealias Ignored = uint;
        List<Size> sizes;
        List<Ignored> ignored;
        List<Position> positions;
        List<Speed> speeds;
        List<Moving> moving;
        List<Depth> depths;
        uniform uint count;
        uniform uint levels;
        struct Row { uint index; };
        [Rows(over: count, levels: levels, parent: parentOf, depth: depthOf, children: firstChild, next: nextSibling)]
        bool rowAt(uint index, out Row row) { row.index = index; return true; }
        uint parentOf(Row row) { return 0xFFFFFFFF; }
        uint depthOf(Row row) { return depths[row.index]; }
        Row firstChild(Row parent) { Row none; none.index = 0xFFFFFFFF; return none; }
        Row nextSibling(Row child) { Row none; none.index = 0xFFFFFFFF; return none; }

        """;

    [Test]
    public void ASystemReadsItsComponentsAndWritesItsOutputs()
    {
        string lowered = BuildSystems.Lower(Rows + """
            [System] [With(Moving)]
            void move(Speed speed, inout Position at) { at += speed; }
            """);

        Assert.That(lowered, Does.Contain("void moveSystem(Speed speed, inout Position at)"));
        Assert.That(lowered, Does.Contain("[Pass(over: count)]\nvoid move(uint index)"));
        Assert.That(lowered, Does.Contain("if (moving[index] == 0) return;"));
        Assert.That(lowered, Does.Contain("Position at = positions[index];"));
        Assert.That(lowered, Does.Contain("moveSystem(speeds[index], at);"));
        Assert.That(lowered, Does.Contain("positions[index] = at;"));
    }

    [Test]
    public void LinesStayWhereTheyWere()
    {
        string source = Rows + "[System]\nvoid move(Speed speed, inout Position at) { at += speed; }\nint after;\n";
        string lowered = BuildSystems.Lower(source);

        int line(string text, string find) => text[..text.IndexOf(find, System.StringComparison.Ordinal)].Split('\n').Length;
        Assert.That(line(lowered, "int after;"), Is.EqualTo(line(source, "int after;")));
    }

    [Test]
    public void ASystemRunningDownTheTreeLoopsTheLevelsInOneDispatch()
    {
        string lowered = BuildSystems.Lower(Rows + """
            [System(downwards)]
            void follow([Parent] Position above, out Position at) { at = above; }
            void graph() { follow(); }
            """);

        Assert.That(lowered, Does.Contain("[Pass(64, groups: 1)]"));
        Assert.That(lowered, Does.Contain("followRow(index, step);"));
        Assert.That(lowered, Does.Contain("AllMemoryBarrierWithGroupSync();"));
        Assert.That(lowered, Does.Contain("if (depthOf(row) != level) return;"));
        Assert.That(lowered, Does.Contain("(above == 0xFFFFFFFFu ? Position() : positions[above])"));
        Assert.That(lowered, Does.Not.Contain("[Parent]"));
    }

    [Test]
    public void ASystemRunningUpTheTreeStartsFromTheDeepestLevel()
    {
        string lowered = BuildSystems.Lower(Rows + """
            [System(upwards)]
            void fit(Children children, out Size size) { size = 0; }
            void graph() { fit(); }
            """);

        Assert.That(lowered, Does.Contain("fitRow(index, levels - 1 - step);"));
        Assert.That(lowered, Does.Contain("void fitSystem(Row children, out Size size)"));
        Assert.That(lowered, Does.Contain("fitSystem(row, size);"));
    }

    [Test]
    public void ChildrenReadLikeACollectionAndRowsLikeEntities()
    {
        string lowered = BuildSystems.Lower(Rows + """
            [System(upwards)]
            void fit(Children children, out Size size)
            {
                size = 0;
                foreach (Row child in children)
                {
                    if (child.Has<Ignored>()) continue;
                    size += child.Get<Size>();
                    child.Set<Position>(float2(size.x, 0));
                }
            }
            """);

        Assert.That(lowered, Does.Contain("for (Row child = firstChild(children); child.index != 0xFFFFFFFFu; child = nextSibling(child))"));
        Assert.That(lowered, Does.Contain("if ((ignored[child.index] != 0)) continue;"));
        Assert.That(lowered, Does.Contain("size += sizes[child.index];"));
        Assert.That(lowered, Does.Contain("positions[child.index] = (float2(size.x, 0));"));
    }

    [Test]
    public void AComponentWithNoColumnIsRefused()
    {
        var problem = Assert.Throws<BuildProblem>(() => BuildSystems.Lower(Rows + "[System]\nvoid spin(Turn turn) { }\n"))!;

        Assert.That(problem.Message, Does.Contain("Turn has no column"));
    }

    [Test]
    public void ReadingAParentNeedsTheSystemToRunDown()
    {
        var problem = Assert.Throws<BuildProblem>(() => BuildSystems.Lower(Rows + "[System]\nvoid follow([Parent] Position above, out Position at) { at = above; }\n"))!;

        Assert.That(problem.Message, Does.Contain("[System(downwards)]"));
    }
}
