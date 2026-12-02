using System.Numerics;
using Xanadu.Rendering.Kept;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;
using Entity = Friflo.Engine.ECS.Entity;

namespace Xanadu.Rendering.Passes;

/// <summary>A material's graph plan: its schedule lowered with its values, kept on its entity (<see cref="LoweredGraph"/>).</summary>
internal static class MaterialPlans
{
    /// <summary>The plan the material last lowered, or its effect's own when it has none yet.</summary>
    public static GraphPlan Of(MaterialStore materials, CanvasMaterial? material, CanvasEffect effect)
    {
        if (effect.Compiled.Build is null || material is null)
            return effect.Plan;
        Entity entity = materials.Find(material);
        return !entity.IsNull && entity.TryGetComponent(out LoweredGraph lowered) ? lowered.Plan : effect.Plan;
    }

    /// <summary>The material's plan for this frame: lowered again when its values may change it.</summary>
    public static GraphPlan Lower(MaterialStore materials, CanvasMaterial material, CanvasEffect effect)
    {
        if (effect.Compiled.Build is null)
            return effect.Plan;
        Entity entity = materials.For(material);
        bool had = entity.TryGetComponent(out LoweredGraph lowered) && lowered.Effect == effect;
        if (had && !lowered.Plan.ReadsValues && lowered.Plan.Problem is null)
            return lowered.Plan;
        if (!had)
            entity.AddComponent(lowered = new LoweredGraph(effect, new GraphPlan()));
        CompiledShader compiled = effect.Compiled;
        // Values that make the schedule impossible (a loop that won't end) leave it empty, its Problem saying why
        // (CanvasRenderer.GraphProblem): nothing of it runs.
        lowered.Plan.Lower(compiled, name => compiled.ScheduleValue(name, material.Values.TryGetValue(name, out Vector4 set) ? set : null));
        return lowered.Plan;
    }
}
