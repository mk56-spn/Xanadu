using System.Linq;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Which scene file a Spine stack owns: the first <c>scene Name = "path";</c> the stack declares, under
/// <c>Assets/Scenes/&lt;path&gt;.xscene</c>. A plan with no scene declaration (or no indexed <c>SceneId</c>,
/// <see cref="SpineSavedLayout.SceneId"/> null) has none; other declarations name prefabs and scenes the game loads.
/// </summary>
internal static class SceneStackFiles
{
    /// <summary>The stack's own scene file name (a path under <c>Assets/Scenes</c> without extension); null when the plan has none.</summary>
    public static string? NameOf(SpinePlan plan)
    {
        return plan.Saved.SceneId is null || Scenes.Store is null ? null : plan.SceneFiles.FirstOrDefault();
    }
}
