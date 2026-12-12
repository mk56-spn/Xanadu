using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Fused runs: consecutive steps that work one row a thread with nothing shared by a workgroup compile into one entry;
/// a step that shares a workgroup's memory, or works pixels, breaks the run and keeps its own dispatch.
/// </summary>
[TestFixture]
public class SpineFusedTests
{
    private const string Source = """
        component Heat { float value; }
        inbox float rows;
        outbox uint seen[4];
        uniform uint levels;

        system spawnOne once { if (seen[3] == 0u) { let e = spawn; add Heat(value: 1.0) to e; seen[3] = 1u; } }
        system warm after spawnOne each entity e (inout Heat h) { h.value = h.value + 1.0; }
        system count after warm each i < rows.count { InterlockedAdd(seen[0], 1u); }
        system gated after count when levels > 2 once { seen[1] = 7u; }
        system rounds after gated repeat r < levels max 4 each i < 8 { seen[2] = r; }
        system shared after rounds groups 2 of 64 { groupshared uint tile[64]; tile[_gid.x] = 1u; GroupMemoryBarrierWithGroupSync(); seen[0] = tile[0]; }
        system last after shared once { seen[1] = 1u; }
        """;

    [Test]
    public void ConsecutiveRowStepsFuseAndWorkgroupStepsBreakTheRun()
    {
        SpinePlan plan = SpineBackend.Compile([("fuse.xs", Source)], fuse: true);
        string[] names = [.. plan.Doll1Steps.Select(s => s.Name)];
        Assert.That(plan.Doll1Steps.Single(s => s.Name == "shared").Fusable, Is.False);
        Assert.That(plan.Doll1Steps.Where(s => s.Name != "shared").All(s => s.Fusable), Is.True);

        // One run from the first step through rounds (records, args of its own, batched, direct alike); "last" stands alone.
        Assert.That(plan.Fused, Has.Count.EqualTo(1));
        SpineFusedRun run = plan.Fused[0];
        Assert.That(names[run.Start..(run.Start + run.Count)], Does.Contain("spawnOne").And.Contain("warm").And.Contain("rounds"));
        Assert.That(names[run.Start..(run.Start + run.Count)], Does.Not.Contain("shared").And.Not.Contain("last"));
        Assert.That(run.Shader.Spirv, Is.Not.Empty);
    }

    [Test]
    public void PlansCompiledWithoutFusingHaveNoRuns() =>
        Assert.That(SpineBackend.Compile([("fuse.xs", Source)]).Fused, Is.Empty);
}
