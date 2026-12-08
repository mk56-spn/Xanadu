using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Rendering.Frame;
using Xanadu.Rendering.Gpu;
using Xanadu.Rendering.Spine;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// Drawing a job into its target: the opaque pre-pass first, then every step in order with the depth test on. An
/// effect's step runs its graph's exits (<see cref="ExitDraws"/>) at its place; a graph with mid-frame nodes ends the
/// pass for them and starts it again, and a screen read ends it to copy the target.
/// </summary>
internal sealed class DrawPass(CanvasFrame frame, FrameTargets targets, CanvasPipelines pipelines, CanvasStack canvas, PrimitivePool pool,
    Dictionary<ulong, Texture> textures, GraphRunner graphs)
{
    private const int Slots = CanvasStack.Slots;

    private readonly List<Step> _steps = frame.Steps;
    private readonly List<ulong> _stepTextures = frame.StepTextures;
    private readonly FrameTargets _targets = targets;
    private readonly CanvasPipelines _pipelines = pipelines;
    private readonly CanvasStack _canvas = canvas;
    private readonly PrimitivePool _pool = pool;
    private readonly GraphRunner _graphs = graphs;
    private readonly Dictionary<ulong, Texture> _textures = textures;

    /// <summary>Draw calls and screen copies since the counts were last cleared.</summary>
    public int BatchCount, CopyCount;

    /// <summary>A run of the canvas's placed primitives, its eight textures by slot and the glyph pages.</summary>
    private void DrawRun(CommandBuffer commands, RenderPass pass, SampleCount samples, Step step, float time)
    {
        Span<TextureSamplerBinding> samplers = stackalloc TextureSamplerBinding[Slots + 1];
        for (int i = 0; i < Slots; i++)
        {
            ulong id = _stepTextures[step.FirstTexture + i];
            samplers[i] = new TextureSamplerBinding(id != 0 ? _textures.GetValueOrDefault(id) ?? _targets.White : _targets.White, _targets.Sampler);
        }

        samplers[Slots] = new TextureSamplerBinding(_pool.Glyphs?.Layers ?? _targets.NoLayers, _targets.Sampler);
        if (_canvas.Run(commands, pass, samples, step.Start, step.Count, samplers, time))
            BatchCount++;
    }

    /// <summary>A step's timing group: what kind it is and whose effect it draws.</summary>
    private static string Named(string kind, Step step) =>
        GpuTimes.Enabled && step.Material?.Shader is { Length: > 0 } path ? $"{kind} {GpuTimes.ShortPath(path)}" : kind;

    /// <summary>Whether any effect the job draws samples the depth, in its shade or its deform.</summary>
    private bool ReadsDepth(Job job)
    {
        for (int s = job.FirstStep; s < job.FirstStep + job.StepCount; s++)
        {
            Step step = _steps[s];
            if (step.Kind == StepKind.Canvas)
                continue;
            CanvasEffect effect = _pipelines.Effect(step.Material);
            if (effect.Compiled.ReadsDepth || effect.Compiled.Vertex?.ReadsDepth == true || _graphs.ReadsDepth(effect))
                return true;
        }

        return false;
    }

    /// <summary>
    /// The job's opaque pre-pass again, depth only, into <see cref="FrameTargets.DepthRead"/>: the depth the
    /// main pass tests against, in a texture effects can sample (MSAA depth can't be resolved).
    /// </summary>
    private void FillDepth(CommandBuffer commands, Job job, float time)
    {
        using GpuScope scope = commands.Scope("depth for reads");
        RenderPass pass = _targets.BeginDepthReadPass(commands);
        _canvas.Prepass(commands, pass, SampleCount.One, job.OpaqueStart, job.OpaqueReserved, time, depthOnly: true);
        commands.EndRenderPass(pass);
    }

    public void Draw(CommandBuffer commands, Job job, float time, bool msaa)
    {
        SampleCount samples = msaa ? _targets.Samples : SampleCount.One;
        if (job.StepCount > 0 && ReadsDepth(job))
            FillDepth(commands, job, time);
        RenderPass pass = _targets.BeginPass(commands, job.Target, job.Clear, msaa, load: false);
        if (job.StepCount == 0)
        {
            commands.EndRenderPass(pass);
            return;
        }

        using (commands.Scope("pre-pass"))
            if (_canvas.Prepass(commands, pass, samples, job.OpaqueStart, job.OpaqueReserved, time))
                BatchCount++;

        var frame = FrameUniforms.Now(job.Target.Width, job.Target.Height, time);
        bool copied = false, clocked = false, ownClock = false;
        for (int s = job.FirstStep; s < job.FirstStep + job.StepCount; s++)
        {
            Step step = _steps[s];
            if (step.Kind == StepKind.Canvas)
            {
                using GpuScope run = commands.Scope("canvas run");
                DrawRun(commands, pass, samples, step, time);
                clocked = false;
                continue;
            }

            CanvasEffect effect = _pipelines.Effect(step.Material);
            GraphStepState graph = _graphs.StepState(step.Material, effect);
            // The first screen read copies the target and every later read in the pass shares that copy.
            if ((effect.Compiled.ReadsScreen || (graph.ReadsScreen && !graph.BreaksPass)) && !copied)
            {
                copied = true;
                commands.EndRenderPass(pass);
                _targets.CopyScreen(commands, job.Target);
                SpineRunner.BuildBackdropMipChain(commands, _targets.Screen);
                CopyCount++;
                pass = _targets.BeginPass(commands, job.Target, job.Clear, msaa, load: true);
                clocked = false;
            }

            // A material on its own clock pushes its own time, and the next effect pushes the frame's again.
            FrameUniforms clock = step.Material?.Clock is { } own ? frame with { Time = own.Time } : frame;
            if (step.Material?.Clock is not null || ownClock)
                clocked = false;
            ownClock = step.Material?.Clock is not null;
            if (graph.BreaksPass)
            {
                // Mid-frame nodes read the canvas so far: the pass ends, they run, and it starts again.
                commands.EndRenderPass(pass);
                if (graph.ReadsScreen)
                {
                    _targets.CopyScreen(commands, job.Target);
                    SpineRunner.BuildBackdropMipChain(commands, _targets.Screen);
                    CopyCount++;
                    copied = true;
                }

                _graphs.MidFrame(commands, step, s, effect);
                pass = _targets.BeginPass(commands, job.Target, job.Clear, msaa, load: true);
                clocked = false;
            }

            using GpuScope shaded = commands.Scope(Named("effect", step), whole: true);
            BatchCount += _graphs.DrawExits(commands, pass, step, s, effect, samples, clock, ref clocked);
        }

        commands.EndRenderPass(pass);
    }
}
