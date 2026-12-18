using System.IO;
using Xanadu.Core.Storage;

namespace Xanadu.Host;

/// <summary>The game folder and user://, the same for every host exe.</summary>
internal static class HostRoots
{
    /// <summary>Points them where they are; for a command that runs without a window too.</summary>
    public static void Use() => GamePaths.UseRoots(FindGameFolder(), GamePaths.UserFolder("xanadu"));

    /// <summary>Keeps built pipelines in user://, the canvas stacks' and the Spine's, so a launch builds only what changed.</summary>
    public static void KeepPipelines()
    {
        Rendering.PipelineDiskCache.Root = GamePaths.Full("user://pipeline_cache");
        Spine.SpinePipelineCache.Root = GamePaths.Full("user://spine_pipelines");
    }

    /// <summary>The game folder: the one holding <see cref="GamePaths.RootMarker"/>, above the exe.</summary>
    private static string FindGameFolder()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (GamePaths.IsGameFolder(folder.FullName) && Directory.Exists(Path.Combine(folder.FullName, "Assets", "Shaders")))
                return folder.FullName;
        throw new InvalidOperationException($"Could not find the game folder ({GamePaths.RootMarker}) above " + AppContext.BaseDirectory);
    }
}
