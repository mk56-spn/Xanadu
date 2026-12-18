using System.Linq;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Which scene file a Spine stack owns: <c>Assets/Scenes/&lt;module path&gt;.xscene</c>, named from the stack's own
/// module (the first module that has a scene file, else its last module: the entry, which is the stack). A plan
/// without a scene (<see cref="SpineSavedLayout.SceneId"/> null) has none.
/// </summary>
internal static class SceneStackFiles
{
    /// <summary>The stack's scene file name (a path under <c>Assets/Scenes</c> without extension); null when the plan has no scene or, with <paramref name="existingOnly"/>, none exists yet.</summary>
    public static string? NameOf(SpinePlan plan, bool existingOnly)
    {
        if (plan.Saved.SceneId is null || Scenes.Store is not { } store)
            return null;
        foreach (string module in plan.Modules)
        {
            string name = module.Replace('.', '/');
            if (store.Exists(name))
                return name;
        }
        if (existingOnly)
            return null;
        return plan.Modules.Count > 0 ? plan.Modules[^1].Replace('.', '/') : null;
    }
}
