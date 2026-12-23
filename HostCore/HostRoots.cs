using System.IO;
using System.Reflection;
using System.Runtime;
using System.Threading.Tasks;
using Xanadu.Core;
using Xanadu.Core.Storage;
using Xanadu.Slang;

namespace Xanadu.Host;

/// <summary>The game folder and user://, the same for every host exe.</summary>
internal static class HostRoots
{
    private static readonly TaskCompletionSource<MoonWorks.Graphics.GraphicsDevice> DeviceMade = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static Task? _libraryPrep;
    private static Task? _ecsBudget;

    /// <summary>Points them where they are; for a command that runs without a window too.</summary>
    public static void Use() => GamePaths.UseRoots(FindGameFolder(), GamePaths.UserFolder("xanadu"));

    /// <summary>Keeps built pipelines in user://, the canvas stacks' and the Spine's, so a launch builds only what changed.</summary>
    public static void KeepPipelines()
    {
        Rendering.PipelineDiskCache.Root = GamePaths.Full("user://pipeline_cache");
        Spine.SpinePipelineCache.Root = GamePaths.Full("user://spine_pipelines");
        Spine.SpineAhead.Listen();
    }

    /// <summary>
    /// Runs pure-CPU path/cache setup, starts Multicore JIT profiling, and kicks off the ECS schema check plus shader
    /// library constants, chains, and the canvas stack on the thread pool so they overlap with SDL + Vulkan init.
    /// </summary>
    /// <remarks>Again does nothing: an exe with work to start beside it calls it before its first host is made.</remarks>
    public static void BeginStartup()
    {
        if (_libraryPrep is not null)
            return;
        // Compiles wait on Slang and the driver's workers by the dozen, and the pool adds a thread only every half second.
        System.Threading.ThreadPool.SetMinThreads(64, 16);
        Use();
        StartJitProfile();
        HostBeforeDevice.Install(); // Before any thread starts: it sets the C environment, which the driver's workers get.
        KeepPipelines();
        UseCompiler();
        _ecsBudget = Task.Run(EcsBudget.Check);
        _ = Rendering.Text.FontTables.Made;
        _libraryPrep = Task.Run(() =>
        {
            ShaderConstants.Use(SlangShaders.LoadConstants());
            ShaderChains.Use(SlangShaders.LoadChains());
            Rendering.EffectLoader.PrewarmShipped("Assets/Shaders/Engine/canvas");
        });
    }

    /// <summary>Shows the shader compiler its library, its cache, and what the build compiled ahead.</summary>
    public static void UseCompiler()
    {
        SlangShaders.LibraryPath = Xanadu.Slang.Spine.SpineBackend.LibraryPath = GamePaths.Full("Assets/Shaders/Library");
        SlangShaders.CacheFolder = GamePaths.Full("user://shader_cache_slang");
        string baked = Path.Combine(AppContext.BaseDirectory, BakedFiles.Name);
        BakedFiles.Folder = Directory.Exists(baked) ? baked : null;
    }

    /// <summary>The graphics device, once there is one: what starts before it waits for it here.</summary>
    public static Task<MoonWorks.Graphics.GraphicsDevice> Device => DeviceMade.Task;

    public static void UseDevice(MoonWorks.Graphics.GraphicsDevice device)
    {
        Spine.Device.DeviceLayer.Announce();
        Spine.SpineAhead.Use(device);
        DeviceMade.TrySetResult(device);
    }

    /// <summary>Waits for the ECS schema budget check and shader library prep started by <see cref="BeginStartup"/>.</summary>
    public static void WaitForLibrary()
    {
        _ecsBudget?.GetAwaiter().GetResult();
        _libraryPrep?.GetAwaiter().GetResult();
    }

    private static void StartJitProfile()
    {
        string dir = GamePaths.Full("user://jit_profile");
        Directory.CreateDirectory(dir);
        ProfileOptimization.SetProfileRoot(dir);
        string app = Assembly.GetEntryAssembly()?.GetName().Name ?? "xanadu";
#if DEBUG
        const string cfg = "Debug";
#else
        const string cfg = "Release";
#endif
        ProfileOptimization.StartProfile($"{app}-{cfg}.profile");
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
