using System;
using Friflo.Engine.ECS;

namespace Xanadu.Core;

/// <summary>
/// The component budget (agents.md, "Components are combinatorial"): Friflo's archetype key holds 256 component types,
/// and past that a type's index wraps onto another's, so entities silently get the wrong component. Every host app
/// checks at start-up that the process holds no more than <see cref="MostComponents"/>.
/// </summary>
public static class EcsBudget
{
    /// <summary>The most component types one process may register; tags have a budget of their own.</summary>
    public const int MostComponents = 240;

    /// <summary>The component types this process registers.</summary>
    public static int Components()
    {
        int count = 0;
        foreach (ComponentType? type in EntityStore.GetEntitySchema().Components)
            if (type is not null)
                count++;
        return count;
    }

    /// <summary>Throws when the process registers more than <see cref="MostComponents"/> component types.</summary>
    public static void Check()
    {
        int count = Components();
        if (count > MostComponents)
            throw new InvalidOperationException(
                $"{count} ECS component types, over the budget of {MostComponents} (agents.md, \"Components are combinatorial\"). " +
                "Build the new data from the shared atoms, tags and links instead of a component of its own.");
    }
}
