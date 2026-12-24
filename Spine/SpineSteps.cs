using System;
using System.Collections.Generic;
using System.Linq;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// A frame's Doll 1 steps in plan order (<see cref="SpineRunner"/>): fused runs as one dispatch each, the others a dispatch
/// a round from their args, each recording step played back before the next reads. A frame cut short by a full pool
/// (Docs/xslang/spine.md §10.6) is finished from the step after the one whose playback overflowed.
/// </summary>
internal sealed class SpineSteps(SpinePlan plan, SpinePipelines pipelines, Func<SpineComputePass> passes, SpineSync sync)
{
    /// <summary>Each fused run's GPU scope: its first and last step.</summary>
    private readonly string[] _fusedNames = [.. plan.Fused.Select(run => $"{plan.Doll1Steps[run.Start].Label} … {plan.Doll1Steps[run.Start + run.Count - 1].Label}")];

    /// <summary>Where a <c>FixedStep</c>'s steps stand in the plan, and where they end; both past the last step without one.</summary>
    private readonly (int First, int End) _inStep = InStep(plan.Doll1Steps);

    private static (int First, int End) InStep(IReadOnlyList<Doll1Step> steps)
    {
        int count = steps.Count(s => s.InStep), first = count == 0 ? steps.Count + 1 : steps.TakeWhile(s => !s.InStep).Count();
        return steps.Skip(first).Take(count).All(s => s.InStep) ? (first, first + count)
            : throw new InvalidOperationException($"The plan has other steps among its FixedStep's: {string.Join(", ", steps.Skip(first).Where(s => !s.InStep).Take(3).Select(s => s.Name))}");
    }

    /// <summary>
    /// Records the steps from place <paramref name="from"/> on (0: the whole frame), up to the cut's step when there is
    /// one. A fused run that starts before <paramref name="from"/> runs its remaining steps one by one, and a step whose
    /// args such a run would have written ahead works them out itself. The WORLD tree's listing (<see cref="SpineWorldList"/>)
    /// is recorded only when the host asked for it this frame, as the edit step runs the rows sent.
    /// The steps of a <c>FixedStep</c> are gone round <see cref="SpineKeptFrame.Steps"/> times, from the round <c>frameUniform.Phase</c> says on.
    /// A frame list's beginning runs what <see cref="SpineKeptFrame.Begins"/> says. In a frame the host sent a watch
    /// (<see cref="SpineWatch"/>) every step runs alone, the watched value sampled before the first and after each.
    /// </summary>
    public void Run(CommandBuffer cmd, SpineKeptFrame frame, int from)
    {
        ref SpineFrameUniform frameUniform = ref frame.Uniform;
        (int rounds, DebugStepCut? cut, SpineBegins begins, int edits) = (frame.Steps, frame.Cut, frame.Begins, EditRows(frame.Inboxes));
        (bool listed, bool watched) = (Sent(frame.Inboxes, SpineWorldList.Request), Sent(frame.Inboxes, SpineWatch.Inbox));
        IReadOnlyList<Doll1Step> steps = plan.Doll1Steps;
        int fused = 0;
        while (fused < plan.Fused.Count && plan.Fused[fused].Start < from)
            fused++;
        (int first, int end) = _inStep;
        uint phase = frameUniform.Phase;
        bool alone = cut is not null || watched;
        Doll1Step? watch = watched ? steps.FirstOrDefault(s => SpineWatch.IsStep(s.Name)) : null;
        if (watch is not null)
            Sample(cmd, watch, from, ref frameUniform);
        for (int at = from; ; at++)
        {
            if (at == end && phase > 0u && phase < rounds)
                (at, phase) = (first, phase + 1u);
            else if (at == first && phase == 0u && rounds > 0)
                phase = 1u;
            else if (at == first && phase == 0u || at == end && phase <= rounds)
                (at, phase) = (end, SpineStepCode.AfterSteps);
            frameUniform.Phase = phase;
            if (at >= steps.Count)
                break;
            Doll1Step step = steps[at];
            // Past a cut only what reads the world out for the IDE runs: it shows the world as it stood there.
            if (cut is { } c && at > c.StopAtStep && !(step.InStep && phase < rounds) && !SpineKindRows.IsStep(step.Name) && !SpineWorldList.IsStep(step.Name) && !SpineTimeline.IsStep(step.Name))
                continue;
            // A fused run's steps, their playback and args in one dispatch; never while the IDE steps one at a time.
            if (!alone && fused < plan.Fused.Count && plan.Fused[fused].Start == at)
            {
                using (cmd.Scope(_fusedNames[fused]))
                {
                    sync.BeforeAll(cmd);
                    frameUniform.Step = 0u;
                    frameUniform.Round = 0u;
                    passes().Dispatch(cmd, pipelines.Fused[fused], in frameUniform, 1u, 1u);
                }

                at += plan.Fused[fused].Count - 1;
                fused++;
                continue;
            }

            if (SpineWatch.IsStep(step.Name) || !listed && SpineWorldList.IsStep(step.Name) || step.Start is { } start && !begins.Runs(start))
                continue;
            (frameUniform.Step, frameUniform.Query) = ((uint)step.Index, (uint)step.Query);
            if (step.Name == SpineEdits.Step)
            {
                using (cmd.Scope(step.Label))
                    Edits(cmd, step, edits, ref frameUniform);
                if (watch is not null)
                    Sample(cmd, watch, at + 1, ref frameUniform);
                continue;
            }
            Dispatch(cmd, step, ref frameUniform, argsReady: !alone && AheadRan(at, from));

            // A step owns its CommandBuffer: what it recorded plays back before the next step reads.
            if (step.Records)
            {
                using var _ = cmd.Scope("playback");
                sync.BeforeAll(cmd);
                passes().PlayBack(cmd, in frameUniform);
            }

            if (watch is not null && !(cut is { } past && at > past.StopAtStep))
                Sample(cmd, watch, at + 1, ref frameUniform);
        }
    }

    /// <summary>A step's rounds, their args worked out first when nothing has yet.</summary>
    private void Dispatch(CommandBuffer cmd, Doll1Step step, ref SpineFrameUniform frameUniform, bool argsReady)
    {
        using var _ = cmd.Scope(step.Label);
        for (int r = 0; r < step.Rounds; r++)
        {
            frameUniform.Round = step.FirstRound + (uint)r;
            if (step.ArgsSync is { } argsSync && !argsReady)
            {
                sync.Before(cmd, argsSync);
                passes().Dispatch(cmd, pipelines.GetArgs(step.Name), in frameUniform, 1u, 1u);
            }

            bool indirect = step.Args is not null || step.Batched || step.Prewritten;
            sync.Before(cmd, step.Sync, indirect);
            if (indirect)
                passes().DispatchIndirect(cmd, pipelines.GetCompute(step.Name), in frameUniform, (uint)(step.Index * SpinePlan.ArgsStride));
            else
                passes().Dispatch(cmd, pipelines.GetCompute(step.Name), in frameUniform, step.DirectX, step.DirectY);
        }
    }

    /// <summary>
    /// Builds <paramref name="indexes"/> again, whose buffers were replaced while a frame was held at step <paramref name="from"/>: each by its
    /// last build before that step, of what it read then, for only a build stands between a change and the next reader.
    /// </summary>
    public void Rebuild(CommandBuffer cmd, SpineKeptFrame frame, int from, IReadOnlyList<string> indexes)
    {
        foreach (string index in indexes)
        {
            Doll1Step[] built = [.. plan.Doll1Steps.Take(from).Where(s => SpineIndex.SiteOf(s.Name, index) is not null)];
            foreach (Doll1Step step in built.Where(s => SpineIndex.SiteOf(s.Name, index) == SpineIndex.SiteOf(built[^1].Name, index)))
            {
                (frame.Uniform.Step, frame.Uniform.Query) = ((uint)step.Index, (uint)step.Query);
                Dispatch(cmd, step, ref frame.Uniform, argsReady: false);
            }
        }
    }

    /// <summary>Samples the watched value (<see cref="SpineWatch"/>) with the plan's first <paramref name="ran"/> steps run.</summary>
    private void Sample(CommandBuffer cmd, Doll1Step watch, int ran, ref SpineFrameUniform frameUniform)
    {
        using var _ = cmd.Scope("watch");
        sync.BeforeAll(cmd);
        (frameUniform.Step, frameUniform.Round) = ((uint)watch.Index, (uint)ran);
        passes().Dispatch(cmd, pipelines.GetCompute(watch.Name), in frameUniform, 1u, 1u);
        frameUniform.Round = 0u;
    }

    /// <summary>
    /// The place after the step numbered <paramref name="index"/> (<see cref="Doll1Step.Index"/>): where a frame cut short at
    /// its playback goes on. The playback that carried a world in is no step's: every step is still to run.
    /// </summary>
    public int After(uint index)
    {
        if (index == SpineChangeEvents.SuppressedStep)
            return 0;
        IReadOnlyList<Doll1Step> steps = plan.Doll1Steps;
        for (int at = 0; at < steps.Count; at++)
            if (steps[at].Index == index)
                return at + 1;
        return steps.Count;
    }

    /// <summary>The edit rows the CPU sent this frame (<see cref="SpineEdits"/>): 0 for a plan that takes none.</summary>
    private static int EditRows(IReadOnlyList<StagedInbox> inboxes)
    {
        foreach (StagedInbox inbox in inboxes)
            if (inbox.Name == SpineEdits.Inbox)
                return inbox.Count / SpineEdits.RowWords;
        return 0;
    }

    /// <summary>Whether the CPU sent the inbox named <paramref name="request"/> this frame: the world's listing or a watch asked for.</summary>
    private static bool Sent(IReadOnlyList<StagedInbox> inboxes, string request)
    {
        foreach (StagedInbox inbox in inboxes)
            if (inbox.Name == request)
                return inbox.Count > 0;
        return false;
    }

    /// <summary>Whether a fused run recorded from <paramref name="from"/> on writes step <paramref name="at"/>'s args ahead.</summary>
    private bool AheadRan(int at, int from)
    {
        foreach (SpineFusedRun run in plan.Fused)
            if (run.Start >= from && Array.IndexOf(run.Ahead, at) >= 0)
                return true;
        return false;
    }

    /// <summary>
    /// The edit step (<see cref="SpineEdits"/>): a round an edit row, each played back before the next reads the world, so
    /// an edit sees the ones before it as made; with none, one round that only reports the journal.
    /// </summary>
    private void Edits(CommandBuffer cmd, Doll1Step step, int rows, ref SpineFrameUniform frameUniform)
    {
        if (rows == 0 && !pipelines.Ready(step.Name)) // Only says how the journal stands, which is empty until a first edit.
            return;
        for (int r = 0; r < Math.Max(rows, 1); r++)
        {
            frameUniform.Round = (uint)r;
            sync.Before(cmd, step.Sync);
            passes().Dispatch(cmd, pipelines.GetCompute(step.Name), in frameUniform, step.DirectX, step.DirectY);
            if (rows == 0)
                break;
            sync.BeforeAll(cmd);
            passes().PlayBack(cmd, in frameUniform);
        }
        frameUniform.Round = 0u;
    }
}
