using System.IO;
using System.Threading.Tasks;
using Xanadu.Core.Storage;
using Xanadu.Slang;

namespace Xanadu.Host;

/// <summary>The game folder and user://, the same for every host exe.</summary>
internal static class HostRoots
{
    private static Task? _libraryPrep;

    /// <summary>Points them where they are; for a command that runs without a window too.</summary>
    public static void Use() => GamePaths.UseRoots(FindGameFolder(), GamePaths.UserFolder("xanadu"));

    /// <summary>Keeps built pipelines in user://, the canvas stacks' and the Spine's, so a launch builds only what changed.</summary>
    public static void KeepPipelines()
    {
        Rendering.PipelineDiskCache.Root = GamePaths.Full("user://pipeline_cache");
        Spine.SpinePipelineCache.Root = GamePaths.Full("user://spine_pipelines");
    }

    /// <summary>
    /// Runs pure-CPU path/cache setup and starts loading shader library constants, chains, and the canvas stack
    /// on the thread pool so they overlap with SDL + Vulkan device creation.
    /// </summary>
    public static void BeginStartup()
    {
        Use();
        KeepPipelines();
        SlangShaders.LibraryPath = Xanadu.Slang.Spine.SpineBackend.LibraryPath = GamePaths.Full("Assets/Shaders/Library");
        SlangShaders.CacheFolder = GamePaths.Full("user://shader_cache_slang");
        _libraryPrep = Task.Run(() =>
        {
            ShaderConstants.Use(SlangShaders.LoadConstants());
            ShaderChains.Use(SlangShaders.LoadChains());
            Rendering.EffectLoader.PrewarmShipped("Assets/Shaders/Engine/canvas");
        });
    }

    /// <summary>Waits for shader library constants and chains started by <see cref="BeginStartup"/>.</summary>
    public static void WaitForLibrary() => _libraryPrep?.GetAwaiter().GetResult();

    /// <summary>The game folder: the one holding <see cref="GamePaths.RootMarker"/>, above the exe.</summary>
    private static string FindGameFolder()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (GamePaths.IsGameFolder(folder.FullName) && Directory.Exists(Path.Combine(folder.FullName, "Assets", "Shaders")))
                return folder.FullName;
        throw new InvalidOperationException($"Could not find the game folder ({GamePaths.RootMarker}) above " + AppContext.BaseDirectory);
    }
}
