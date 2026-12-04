using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Logic.Animator.Commands;
using Xanadu.Model.Animation;
using Xanadu.Model.Animator;

namespace Xanadu.Logic.Animator;

/// <summary>
/// Runs the clocks of each session's chains and cloths, which swing on the GPU. They hang from the bones as
/// the preview shows them, so dragging a bone, scrubbing or playing a clip all
/// set them swinging.
/// </summary>
public sealed class AnimatorChainSimulationSystem : QuerySystem<AnimatorDocument, AnimatorChains>
{
    protected override void OnUpdate()
    {
        float delta = Tick.deltaTime;
        foreach (Entity session in Query.Entities)
        {
            AnimatorDocument document = session.GetComponent<AnimatorDocument>();
            ref AnimatorChains chains = ref session.GetComponent<AnimatorChains>();

            // A loaded or new document starts its chains hanging, not mid-swing.
            if (!ReferenceEquals(chains.Package, document.Package))
            {
                chains.Package = document.Package;
                chains.Simulation.Reset();
            }

            ref AnimatorCloths cloths = ref session.GetComponent<AnimatorCloths>();
            if (!ReferenceEquals(cloths.Package, document.Package))
            {
                cloths.Package = document.Package;
                cloths.Simulation.Reset();
            }

            // Slowed with the bones, so hair and cloth keep up with them in slow motion.
            float step = delta * AnimatorFlowCommands.Speed(session);
            chains.Simulation.Update(document.Package, step);
            cloths.Simulation.Update(document.Package, step);
        }
    }
}
