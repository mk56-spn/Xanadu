using System;
using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A run of steps, in plan order, recorded as one dispatch: the plan's steps from <see cref="Start"/>, <see cref="Count"/>
/// of them. It also writes the args of the steps after it at <see cref="Ahead"/> (their places in the plan), whose own
/// args entries then never run (<see cref="SpineFusedCodegen.Ahead"/>).
/// </summary>
public sealed record SpineFusedRun(int Start, int Count, CompiledShader Shader, int[] Ahead);

/// <summary>
/// Fused runs: consecutive steps that each work one row a thread with nothing shared by a workgroup
/// (<see cref="SpineDispatch.Fusable"/>) run inside one dispatch, every step's rounds in turn with a device barrier
/// between them and playback after a step that records, as playback runs its own phases (SpinePlaybackCodegen). The CPU
/// records one dispatch and one barrier for the run instead of a dispatch (and an args entry, and a barrier) a step;
/// the GPU does the waiting. The run is one workgroup of <see cref="Threads"/> striding over each step's rows, so what
/// one step writes the next sees: across workgroups a barrier would not reach another multiprocessor's cache. That
/// suits a world of small steps (the engine world's UI); a world of wide ones (a million rows) keeps its dispatches.
/// </summary>
internal static class SpineFusedCodegen
{
    /// <summary>The bodies a fused run calls: each system's (SpineSlangCodegen.BodyOf), the batched args, playback.</summary>
    public sealed record Sources(IReadOnlyDictionary<string, string> Bodies, string ArgsAll, string Playback);

    /// <summary>The run's one workgroup: playback's, so it runs playback as it is.</summary>
    public const int Threads = SpinePlan.PlaybackThreads;

    /// <summary>Fewer steps than this in a row are not worth a run: a lone step's own dispatch is as cheap and wider.</summary>
    private const int Shortest = 2;

    public static string Entry(int run) => $"_spine_fused_{run}";

    /// <summary>
    /// For each run, the steps after it (their places in the plan, up to the next run) whose args it can work out at
    /// its end: one round, an args entry of their own, and nothing their args read written by a step between, nor
    /// anything recorded (playback would change the world a query counts). Each saves its args dispatch and the
    /// barrier before it; the next steps' are often a `when` the run's last steps decide.
    /// </summary>
    public static List<int[]> Ahead(IReadOnlyList<Doll1Step> steps, IReadOnlyList<(int Start, int Count)> runs)
    {
        List<int[]> ahead = [];
        for (int r = 0; r < runs.Count; r++)
        {
            int end = runs[r].Start + runs[r].Count;
            int stop = r + 1 < runs.Count ? runs[r + 1].Start : steps.Count;
            var written = new HashSet<int>();
            List<int> taken = [];
            for (int j = end; j < stop; j++)
            {
                Doll1Step step = steps[j];
                if (step.ArgsSync is { } args)
                {
                    if (step.Batched || step.Rounds != 1 || Array.Exists(args.Reads, written.Contains) || taken.Count == Threads / SpinePlan.ArgsAllThreads)
                        break;
                    taken.Add(j);
                }
                if (step.Records)
                    break;
                written.UnionWith(step.WritesSlots);
            }
            ahead.Add([.. taken]);
        }

        return ahead;
    }

    /// <summary>The runs of fusable steps in <paramref name="steps"/> (plan order), as (first, count).</summary>
    public static List<(int Start, int Count)> Runs(IReadOnlyList<Doll1Step> steps)
    {
        List<(int, int)> runs = [];
        for (int i = 0; i < steps.Count;)
        {
            int end = i;
            while (end < steps.Count && steps[end].Fusable)
                end++;
            if (end - i >= Shortest)
                runs.Add((i, end - i));
            i = end == i ? i + 1 : end;
        }

        return runs;
    }

    /// <summary>
    /// What every run calls, once: Slang compiles a stage's entries as one module. The bodies of every fused step,
    /// their own args, and playback (with the batched args it works out again) when a run records.
    /// </summary>
    public static string Prelude(IReadOnlyList<Doll1Step> steps, IReadOnlyList<(int Start, int Count)> runs, IReadOnlyList<int[]> ahead,
        IReadOnlyList<SpineDispatch> dispatches, Sources sources, bool batched)
    {
        var sb = new StringBuilder();
        bool records = false;
        foreach ((int start, int count) in runs)
            for (int k = start; k < start + count; k++)
            {
                records |= steps[k].Records;
                sb.AppendLine(sources.Bodies[steps[k].Name]);
                if (dispatches[steps[k].Index].ArgsOwn is { } own)
                    sb.AppendLine(own);
            }
        foreach (int[] later in ahead)
            foreach (int k in later)
                sb.AppendLine(dispatches[steps[k].Index].ArgsOwn);

        if (records)
        {
            if (batched)
                sb.AppendLine(sources.ArgsAll);
            sb.AppendLine(sources.Playback);
        }

        return sb.ToString();
    }

    /// <summary>The run's entry: the steps in turn, each round's work striding over the workgroup's threads.</summary>
    public static string Source(int run, IReadOnlyList<Doll1Step> steps, int start, int count, int[] ahead, IReadOnlyList<SpineDispatch> dispatches)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"[shader(\"compute\")] [numthreads({Threads}, 1, 1)]");
        sb.AppendLine($"void {Entry(run)}(uint3 _l : SV_GroupThreadID)");
        sb.AppendLine("{");
        sb.AppendLine(SpineAbi.Enter);
        sb.AppendLine("    if (_spineHeld()) return;");
        sb.AppendLine("    uint _t = _l.x;");
        for (int k = start; k < start + count; k++)
        {
            Doll1Step step = steps[k];
            SpineDispatch d = dispatches[step.Index];
            string body = SpineSlangCodegen.BodyOf(step.Name);
            sb.AppendLine($"    // {step.Name}");
            sb.AppendLine($"    _spineStep = {step.Index}u; _spineQueryAt = {step.Query}u;");
            sb.AppendLine($"    for (uint _r = 0u; _r < {step.Rounds}u; _r++)");
            sb.AppendLine("    {");
            sb.AppendLine($"        _spineRound = {step.FirstRound}u + _r;");
            if (d.Gated)
                sb.AppendLine($"        if (!{SpineDispatch.WhenOf(step.Name)}()) continue;");
            if (d.ArgsOwn is not null)
                sb.AppendLine($"        if (_t == 0u) {SpineDispatch.ArgsOwnOf(step.Name)}();\n        DeviceMemoryBarrierWithGroupSync();");
            string groups = d.ArgsSuffix is null && !d.Batched && !d.Prewritten ? $"{step.DirectX}u" : $"min(_spineArgs()[{step.Index}u].x, 65535u)";
            int gx = step.GroupSizeX;
            sb.AppendLine($"        uint _n = {groups} * {gx}u;");
            sb.AppendLine($"        for (uint _i = _t; _i < _n; _i += {Threads}u) {body}(uint3(_i, 0u, 0u), uint3(_i % {gx}u, 0u, 0u), uint3(_i / {gx}u, 0u, 0u));");
            sb.AppendLine("        DeviceMemoryBarrierWithGroupSync();");
            sb.AppendLine("    }");
            if (step.Records)
                sb.AppendLine("    _spinePlaybackRun(_t);\n    DeviceMemoryBarrierWithGroupSync();\n    if (_spineHeld()) return;");
        }

        if (ahead.Length > 0)
        {
            sb.AppendLine("    // the args of the steps after the run, a warp each");
            sb.AppendLine("    _spineRound = 0u;");
            for (int k = 0; k < ahead.Length; k++)
                sb.AppendLine($"    if (_t == {k * SpinePlan.ArgsAllThreads}u) {{ _spineStep = {steps[ahead[k]].Index}u; {SpineDispatch.ArgsOwnOf(steps[ahead[k]].Name)}(); }}");
        }

        sb.AppendLine("}");
        return sb.ToString();
    }
}
