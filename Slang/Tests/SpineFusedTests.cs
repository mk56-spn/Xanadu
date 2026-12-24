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

        void Start() { SpawnOne(); }
        void SpawnOne() { cmd.Spawn(Heat(1.0)); }

        void Frame()
        {
            Warm();
            Tally();
            if (levels > 2) Gated();
            for (uint r = 0; r < 4; r++) Round(r);
            Shared();
            Last();
        }
        void Warm(ref Heat h) { h.value = h.value + 1.0; }
        [Threads(rows.count)] void Tally(uint i) { InterlockedAdd(seen[0], 1); }
        void Gated() { seen[1] = 7; }
        [Threads(8)] void Round(uint i, uint r) { if (r < levels) seen[2] = r; }
        [Groups(2, 64)] void Shared(uint group, uint thread) { groupshared uint tile[64]; tile[group] = 1; GroupMemoryBarrierWithGroupSync(); seen[0] = tile[0]; }
        void Last() { seen[1] = 1; }
        """;

    [Test]
    public void ConsecutiveRowStepsFuseAndWorkgroupStepsBreakTheRun()
    {
        SpinePlan plan = SpineBackend.CompileFrames([("fuse.xs", Source)], fuse: true);
        string[] names = [.. plan.Doll1Steps.Select(s => s.Name.Split("__")[0])];
        Assert.That(plan.Doll1Steps.Single(s => s.Name.StartsWith("Shared")).Fusable, Is.False);
        Assert.That(plan.Doll1Steps.Where(s => s.Name.Split("__")[0] is "Warm" or "Tally" or "Gated" or "Last").All(s => s.Fusable), Is.True);

        // One run from the first step through the rounds (records, args of its own, direct alike); "Last" stands alone.
        Assert.That(plan.Fused, Has.Count.EqualTo(1));
        SpineFusedRun run = plan.Fused[0];
        Assert.That(names[run.Start..(run.Start + run.Count)], Does.Contain("Warm").And.Contain("Tally").And.Contain("Round"));
        Assert.That(names[run.Start..(run.Start + run.Count)], Does.Not.Contain("Shared").And.Not.Contain("Last"));
        Assert.That(run.Shader.Spirv, Is.Not.Empty);
    }

    [Test]
    public void PlansCompiledWithoutFusingHaveNoRuns() =>
        Assert.That(SpineBackend.CompileFrames([("fuse.xs", Source)]).Fused, Is.Empty);
}
