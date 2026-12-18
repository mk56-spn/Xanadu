using System.IO;
using System.Linq;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The shipped shader library (<c>Assets/Shaders/Library</c>), found from the
/// test's own folder, for the tests that run against the real thing rather
/// than a made-up snippet: compiling, and completion over the real modules.
/// </summary>
internal static class ShippedLibrary
{
    /// <summary>The folder <c>import xanadu.*</c> resolves in.</summary>
    public static string Path { get; } = Find();

    /// <summary>Every module's source.</summary>
    public static string[] Sources { get; } =
        Directory.EnumerateFiles(Path, "*.slang", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(File.ReadAllText).ToArray();

    /// <summary>
    /// The shader cache shared across test runs: keyed by compiler version, full library hash, flags and source
    /// (<see cref="SlangCache"/>), so unchanged stacks read back in milliseconds while any edit to a shader, wrapper
    /// or library module recompiles fresh. Set <c>XANADU_SLANG_NOCACHE=1</c> for a fresh per-run folder.
    /// </summary>
    public static string RunCache { get; } = MakeRunCache();

    private static string MakeRunCache()
    {
        if (Environment.GetEnvironmentVariable("XANADU_SLANG_NOCACHE") == "1")
        {
            string fresh = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xanadu-slang-tests-" + Guid.NewGuid().ToString("N"));
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                if (Directory.Exists(fresh))
                    Directory.Delete(fresh, recursive: true);
            };
            return fresh;
        }

        string cacheHome = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } xdg
            ? xdg
            : OperatingSystem.IsWindows()
                ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        return System.IO.Path.Combine(cacheHome, "xanadu", "slang-test-cache");
    }

    /// <summary>Points the compiler at the library and loads its constants and chains, as the host does at start.</summary>
    public static void UseForCompiling()
    {
        SlangShaders.LibraryPath = Path;
        SlangShaders.CacheFolder = RunCache;
        SlangShaders.CacheKeptVersions = int.MaxValue;
        SlangShaders.Optimisation = "-O0";
        Spine.SpineBackend.LibraryPath = Path;
        ShaderConstants.Use(SlangShaders.LoadConstants());
        ShaderChains.Use(SlangShaders.LoadChains());
    }

    private static string Find()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string library = System.IO.Path.Combine(folder.FullName, "Assets", "Shaders", "Library");
            if (File.Exists(System.IO.Path.Combine(folder.FullName, "Xanadu.sln")) && Directory.Exists(library))
                return library;
        }

        throw new DirectoryNotFoundException("No Assets/Shaders/Library above " + AppContext.BaseDirectory);
    }
}
