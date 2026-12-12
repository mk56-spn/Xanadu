using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>A run of steps, in plan order, recorded as one dispatch: the plan's steps from <see cref="Start"/>, <see cref="Count"/> of them.</summary>
public sealed record SpineFusedRun(int Start, int Count, CompiledShader Shader);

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
    public static string Prelude(IReadOnlyList<Doll1Step> steps, IReadOnlyList<(int Start, int Count)> runs,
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

        if (records)
        {
            if (batched)
                sb.AppendLine(sources.ArgsAll);
            sb.AppendLine(sources.Playback);
        }

        return sb.ToString();
    }

    /// <summary>The run's entry: the steps in turn, each round's work striding over the workgroup's threads.</summary>
    public static string Source(int run, IReadOnlyList<Doll1Step> steps, int start, int count, IReadOnlyList<SpineDispatch> dispatches)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"[shader(\"compute\")] [numthreads({Threads}, 1, 1)]");
        sb.AppendLine($"void {Entry(run)}(uint3 _l : SV_GroupThreadID)");
        sb.AppendLine("{");
        sb.AppendLine(SpineAbi.Enter);
        sb.AppendLine("    uint _t = _l.x;");
        for (int k = start; k < start + count; k++)
        {
            Doll1Step step = steps[k];
            SpineDispatch d = dispatches[step.Index];
            string body = SpineSlangCodegen.BodyOf(step.Name);
            sb.AppendLine($"    // {step.Name}");
            sb.AppendLine($"    _spineStep = {step.Index}u;");
            sb.AppendLine($"    for (uint _r = 0u; _r < {step.Rounds}u; _r++)");
            sb.AppendLine("    {");
            sb.AppendLine("        _spineRound = _r;");
            if (d.ArgsOwn is not null)
                sb.AppendLine($"        if (_t == 0u) {SpineDispatch.ArgsOwnOf(step.Name)}();\n        DeviceMemoryBarrierWithGroupSync();");
            string groups = d.ArgsSuffix is null && !d.Batched ? $"{step.DirectX}u" : $"min(_spineArgs()[{step.Index}u].x, 65535u)";
            int gx = step.GroupSizeX;
            sb.AppendLine($"        uint _n = {groups} * {gx}u;");
            sb.AppendLine($"        for (uint _i = _t; _i < _n; _i += {Threads}u) {body}(uint3(_i, 0u, 0u), uint3(_i % {gx}u, 0u, 0u), uint3(_i / {gx}u, 0u, 0u));");
            sb.AppendLine("        DeviceMemoryBarrierWithGroupSync();");
            sb.AppendLine("    }");
            if (step.Records)
                sb.AppendLine("    _spinePlaybackRun(_t);\n    DeviceMemoryBarrierWithGroupSync();");
        }

        sb.AppendLine("}");
        return sb.ToString();
    }
}
